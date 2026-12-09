using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Members;
using Sure.Api.Features.Products;
using Sure.Api.Features.Payments;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Orders
{
    public sealed class OrderService : IOrderService
    {
        private const long ClientSafeInteger = 9007199254740991;
        private readonly SureDbContext _db;
        private readonly IConfiguration _configuration;
        private readonly TimeProvider _clock;
        private readonly SellerReadinessEvaluator _readiness;
        private readonly IProductPhotoReader _photos;
        private readonly IQuoteValidationService _quoteValidator;
        private readonly DigitalTradingGate _digitalGate;
        private readonly DigitalPayloadProtector _digitalPayloads;
        private readonly DigitalReadyProjection? _digitalReady;
        private readonly ISettlementMoneyInspector? _money;

        public OrderService(
            SureDbContext db, IConfiguration configuration, TimeProvider clock,
            SellerReadinessEvaluator readiness, IProductPhotoReader photos,
            IQuoteValidationService quoteValidator,
            DigitalTradingGate? digitalGate = null,
            DigitalPayloadProtector? digitalPayloads = null,
            DigitalReadyProjection? digitalReady = null,
            ISettlementMoneyInspector? money = null)
        {
            _db = db;
            _configuration = configuration;
            _clock = clock;
            _readiness = readiness;
            _photos = photos;
            _quoteValidator = quoteValidator;
            _digitalGate = digitalGate ?? new DigitalTradingGate(
                configuration, new UnavailableDigitalKeyWrapper());
            _digitalPayloads = digitalPayloads ?? new DigitalPayloadProtector(
                new UnavailableDigitalKeyWrapper());
            _digitalReady = digitalReady;
            _money = money;
        }

        public async Task<CreateOrderResult> CreateAsync(
            Guid memberId, CreateOrderRequest request, CancellationToken cancellationToken)
        {
            if (request == null || request.QuoteToken == null ||
                request.AgreementAccepted == null)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            if (string.IsNullOrWhiteSpace(request.QuoteToken))
            {
                throw new BusinessException(ApiErrorCode.QuoteInvalid);
            }

            if (!request.AgreementAccepted.Value)
            {
                throw new BusinessException(ApiErrorCode.AgreementAcceptanceRequired);
            }

            RecipientResponse? recipientCandidate = null;
            if (request.Recipient != null)
            {
                if (request.Recipient.Name == null || request.Recipient.PhoneNumber == null ||
                    request.Recipient.Address == null)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }
                recipientCandidate = NormalizeRecipient(request.Recipient);
            }
            QuoteTokenPayload quote = _quoteValidator.VerifyForCheckout(request.QuoteToken);
            Guid orderId = Guid.NewGuid();
            DigitalDeliveryPayload? preparedPayload = null;
            Guid? preparedDraftId = null;
            Product? candidate = await _db.Products.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == quote.ProductId, cancellationToken);
            if (candidate?.ProductType == "digital" && candidate.Status == "active" &&
                candidate.Revision == quote.Revision && candidate.DigitalPayloadId != null &&
                quote.ExpiresAt > _clock.GetUtcNow())
            {
                _digitalGate.EnsureEnabled();
                User? candidateBuyer = await _db.Users.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == memberId, cancellationToken);
                if (candidateBuyer?.AccountStatus != "active" || candidate.SellerId == memberId)
                {
                    throw new BusinessException(ApiErrorCode.AccessDenied);
                }
                DigitalDeliveryPayload? draft = await _db.DigitalDeliveryPayloads.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == candidate.DigitalPayloadId &&
                        item.ProductId == candidate.Id && item.OrderId == null, cancellationToken);
                if (draft?.Ciphertext != null && draft.PurgedAt == null)
                {
                    string plaintext = await _digitalPayloads.DecryptAsync(draft, cancellationToken);
                    preparedPayload = await _digitalPayloads.EncryptAsync(Guid.NewGuid(),
                        candidate.Id, orderId, draft.PayloadVersion, plaintext, cancellationToken);
                    preparedDraftId = draft.Id;
                }
            }

            IDbContextTransaction? ownedTransaction = null;
            if (_db.Database.CurrentTransaction == null)
            {
                ownedTransaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            }

            await using IDbContextTransaction? transaction = ownedTransaction;
            Product product = await _db.Products.FromSqlInterpolated(
                $"SELECT * FROM products WHERE id = {quote.ProductId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new BusinessException(ApiErrorCode.ProductNotFound);
            RecipientResponse? recipient = recipientCandidate;
            if (product.ProductType == "digital")
            {
                _digitalGate.EnsureEnabled();
                if (request.Recipient != null)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }
            }
            else
            {
                if (recipient == null)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }
            }
            List<Guid> memberIds = new List<Guid> { memberId };
            if (product.SellerId != memberId)
            {
                memberIds.Add(product.SellerId);
            }

            List<User> lockedMembers = await _db.Users.FromSqlInterpolated(
                $"SELECT * FROM users WHERE id = ANY({memberIds.ToArray()}) ORDER BY id FOR UPDATE")
                .AsNoTracking().ToListAsync(cancellationToken);
            User? buyer = lockedMembers.SingleOrDefault(user => user.Id == memberId);
            if (buyer == null)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            if (buyer.AccountStatus != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            if (buyer.Id == product.SellerId)
            {
                throw new BusinessException(ApiErrorCode.CannotBuyOwnProduct);
            }

            Order? existing = await _db.Orders.AsNoTracking().SingleOrDefaultAsync(
                item => item.ProductId == product.Id && item.Status != "cancelled",
                cancellationToken);
            if (existing != null)
            {
                if (existing.BuyerId != buyer.Id)
                {
                    throw new BusinessException(ApiErrorCode.ProductUnavailable);
                }

                OrderAgreement agreement = await _db.OrderAgreements.AsNoTracking()
                    .SingleAsync(item => item.OrderId == existing.Id, cancellationToken);
                OrderShipment? shipment = await _db.OrderShipments.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.OrderId == existing.Id, cancellationToken);
                if (!AgreesWithQuote(agreement, quote) ||
                    (product.ProductType == "digital" && shipment != null) ||
                    (product.ProductType == "physical" &&
                        (shipment?.RecipientName != recipient!.Name ||
                         shipment.RecipientPhoneE164 != recipient.PhoneE164 ||
                         shipment.RecipientAddress != recipient.Address)))
                {
                    throw new BusinessException(ApiErrorCode.ExistingOrderConflict);
                }

                OrderResponse previous = await GetByIdAsync(
                    buyer.Id, existing.Id, cancellationToken);
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return new CreateOrderResult(previous, false);
            }

            if (product.Status != "active")
            {
                throw new BusinessException(ApiErrorCode.ProductUnavailable);
            }

            User seller = lockedMembers.Single(user => user.Id == product.SellerId);
            SellerBankAccount? bank = await _db.SellerBankAccounts.FromSqlInterpolated(
                $"SELECT * FROM seller_bank_accounts WHERE user_id = {seller.Id} AND is_active = TRUE FOR UPDATE")
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            SellerReadiness readiness = _readiness.Evaluate(seller, bank);
            if (!readiness.CanAcceptPayment)
            {
                throw new BusinessException((ApiErrorCode)readiness.BlockingCodes[0]);
            }

            DateTimeOffset now = _clock.GetUtcNow();
            if (quote.ExpiresAt <= now)
            {
                throw new BusinessException(ApiErrorCode.QuoteExpired);
            }

            if (product.Revision != quote.Revision)
            {
                throw new BusinessException(ApiErrorCode.ProductRevisionConflict);
            }
            DigitalDeliveryPayload? draftPayload = null;
            string? gameName = null;
            if (product.ProductType == "digital")
            {
                ProductRules.ValidatePublish(product, Array.Empty<ProductPhoto>());
                if (product.GameId.HasValue)
                {
                    Game? game = await _db.Games.AsNoTracking().SingleOrDefaultAsync(
                        item => item.Id == product.GameId, cancellationToken);
                    if (game?.Status != "active")
                    {
                        throw new BusinessException(ApiErrorCode.GameUnavailable);
                    }
                    gameName = game.Name;
                }
                draftPayload = await _db.DigitalDeliveryPayloads.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == product.DigitalPayloadId &&
                        item.ProductId == product.Id && item.OrderId == null, cancellationToken);
                if (draftPayload?.Ciphertext == null || draftPayload.PurgedAt != null)
                {
                    throw new BusinessException(ApiErrorCode.DigitalDeliveryUnavailable);
                }
                if (preparedPayload == null || preparedDraftId != draftPayload.Id ||
                    preparedPayload.PayloadVersion != draftPayload.PayloadVersion)
                {
                    throw new BusinessException(ApiErrorCode.ProductRevisionConflict);
                }
            }

            if (product.Currency.Trim() != quote.Currency ||
                product.ItemPriceMinor != quote.ItemPriceMinor ||
                product.ShippingFeeMinor != quote.ShippingFeeMinor ||
                product.InspectionHours != quote.InspectionHours)
            {
                throw new BusinessException(ApiErrorCode.ProductRevisionConflict);
            }

            string termsVersion = DealTermsConfiguration.GetRequired(_configuration).Version;
            if (quote.TermsVersion != termsVersion)
            {
                throw new BusinessException(ApiErrorCode.PolicyVersionChanged);
            }

            int? reservationMinutes = _configuration.GetValue<int?>("Sure:ReservationMinutes");
            if (reservationMinutes is null or < 1 or > 1440)
            {
                throw new InvalidOperationException(
                    "Configure a reservation window consistent with the hosted payment session.");
            }

            List<ProductPhoto> photos = await _db.ProductPhotos.AsNoTracking()
                .Where(photo => photo.ProductId == product.Id)
                .OrderBy(photo => photo.SortOrder).ToListAsync(cancellationToken);
            string snapshot = OrderEvidenceCodec.Capture(product, seller, photos, gameName);
            // Reject checkout when the configured immutable-photo reader cannot serve its evidence.
            OrderEvidenceCodec.Read(snapshot, _photos);
            Order order = new Order
            {
                Id = orderId,
                OrderNumber = "SUR-" + orderId.ToString("N").ToUpperInvariant(),
                ProductId = product.Id,
                BuyerId = buyer.Id,
                Status = "awaiting_payment",
                ReservationExpiresAt = now.AddMinutes(reservationMinutes.Value),
                CreatedAt = now,
                UpdatedAt = now
            };
            OrderAgreement newAgreement = new OrderAgreement
            {
                OrderId = orderId,
                ProductRevision = quote.Revision,
                ProductSnapshot = snapshot,
                Currency = quote.Currency,
                ItemPriceMinor = quote.ItemPriceMinor,
                ShippingFeeMinor = quote.ShippingFeeMinor,
                BuyerFeeMinor = quote.BuyerFeeMinor,
                SellerFeeMinor = quote.SellerFeeMinor,
                InspectionHours = quote.InspectionHours,
                TermsVersion = quote.TermsVersion,
                AgreedAt = now
            };
            DigitalDeliveryPayload? orderPayload = preparedPayload;
            if (orderPayload != null)
            {
                orderPayload.CreatedAt = now;
            }
            product.Status = "reserved";
            product.UpdatedAt = now;
            _db.Orders.Add(order);
            _db.OrderAgreements.Add(newAgreement);
            if (recipient != null)
            {
                _db.OrderShipments.Add(new OrderShipment
                {
                    OrderId = orderId, RecipientName = recipient.Name,
                    RecipientPhoneE164 = recipient.PhoneE164, RecipientAddress = recipient.Address,
                    CreatedAt = now, UpdatedAt = now
                });
            }
            await _db.SaveChangesAsync(cancellationToken);
            if (orderPayload != null)
            {
                _db.DigitalDeliveryPayloads.Add(orderPayload);
                await _db.SaveChangesAsync(cancellationToken);
                _db.DigitalFulfillments.Add(new DigitalFulfillment
                {
                    OrderId = orderId, PayloadId = orderPayload.Id
                });
                await _db.SaveChangesAsync(cancellationToken);
            }
            OrderResponse result = await GetByIdAsync(buyer.Id, orderId, cancellationToken);
            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return new CreateOrderResult(result, true);
        }

        public async Task<OrderListResponse> ListAsync(
            Guid memberId, string role, string? status, int? limit,
            string? cursor, CancellationToken cancellationToken)
        {
            return await ListFilteredAsync(memberId, role, status, null, null,
                limit, cursor, cancellationToken);
        }

        public async Task<OrderListResponse> ListFilteredAsync(
            Guid memberId, string role, string? status, string? productType,
            string? deliveryStatus, int? limit, string? cursor,
            CancellationToken cancellationToken)
        {
            await GetActiveMemberAsync(memberId, cancellationToken);
            if (role != "buyer" && role != "seller")
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            if (status != null &&
                status != "awaiting_payment" && status != "awaiting_shipment" &&
                status != "shipped" && status != "inspection" &&
                status != "issue_open" && status != "completed" &&
                status != "cancelled")
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
            if (productType != null && productType != "physical" && productType != "digital" ||
                deliveryStatus != null && (deliveryStatus != "ready" ||
                    role != "buyer" || productType != "digital"))
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            int pageSize = limit ?? 20;
            if (pageSize is < 1 or > 50)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            OrderCursorCodec codec = GetCursorCodec();
            OrderCursor? position = null;
            if (cursor != null)
            {
                position = codec.Decode(cursor, memberId, role, status, productType, deliveryStatus);
            }

            IQueryable<Order> query;
            if (role == "buyer")
            {
                query = _db.Orders.AsNoTracking()
                    .Where(order => order.BuyerId == memberId);
            }
            else
            {
                query =
                    from order in _db.Orders.AsNoTracking()
                    join product in _db.Products.AsNoTracking()
                        on order.ProductId equals product.Id
                    where product.SellerId == memberId
                    select order;
            }
            if (status != null)
            {
                query = query.Where(order => order.Status == status);
            }
            if (productType != null)
            {
                IQueryable<Guid> typedIds = _db.OrderAgreements.FromSqlInterpolated(
                    $"SELECT * FROM order_agreements WHERE COALESCE(product_snapshot->>'productType', 'physical') = {productType}")
                    .AsNoTracking().Select(agreement => agreement.OrderId);
                query = query.Where(order => typedIds.Contains(order.Id));
            }
            if (deliveryStatus == "ready")
            {
                Guid[] readyIds = _digitalReady == null ? Array.Empty<Guid>() :
                    await _digitalReady.GetReadyOrderIdsAsync(memberId, cancellationToken);
                query = query.Where(order => readyIds.Contains(order.Id));
            }

            if (position != null)
            {
                query = query.Where(order =>
                    order.CreatedAt < position.CreatedAt ||
                    (order.CreatedAt == position.CreatedAt &&
                        order.Id.CompareTo(position.Id) < 0));
            }

            List<Order> orders = await query.OrderByDescending(order => order.CreatedAt)
                .ThenByDescending(order => order.Id)
                .Take(pageSize + 1).ToListAsync(cancellationToken);
            bool hasMore = orders.Count > pageSize;
            if (hasMore)
            {
                orders.RemoveAt(pageSize);
            }

            Guid[] ids = orders.Select(order => order.Id).ToArray();
            List<OrderAgreement> agreements = await _db.OrderAgreements.AsNoTracking()
                .Where(agreement => ids.Contains(agreement.OrderId))
                .ToListAsync(cancellationToken);
            List<Payout> payouts = await _db.Payouts.AsNoTracking()
                .Where(payout => ids.Contains(payout.OrderId))
                .ToListAsync(cancellationToken);
            List<DigitalFulfillment> fulfillments = await _db.DigitalFulfillments.AsNoTracking()
                .Where(item => ids.Contains(item.OrderId)).ToListAsync(cancellationToken);
            List<Payment> listPayments = await _db.Payments.AsNoTracking()
                .Where(item => ids.Contains(item.OrderId))
                .ToListAsync(cancellationToken);
            List<OrderIssue> issues = await _db.OrderIssues.AsNoTracking()
                .Where(item => ids.Contains(item.OrderId)).ToListAsync(cancellationToken);
            List<OrderListItemResponse> items = new List<OrderListItemResponse>();
            foreach (Order order in orders)
            {
                OrderAgreement agreement = agreements.Single(item => item.OrderId == order.Id);
                ProductSnapshotResponse evidence = OrderEvidenceCodec.Read(
                    agreement.ProductSnapshot, _photos);
                QuoteAmounts amounts = GetAmounts(agreement);
                string? payoutStatus = ResolvePayout(payouts.Where(item => item.OrderId == order.Id))
                    ?.Status;
                items.Add(new OrderListItemResponse
                {
                    Id = order.Id,
                    OrderNumber = order.OrderNumber,
                    ViewerRole = role,
                    Status = order.Status,
                    Title = evidence.Title,
                    ProductType = evidence.ProductType,
                    DigitalDetails = evidence.DigitalDetails,
                    DigitalDelivery = await MapDigitalDeliveryAsync(
                        fulfillments.SingleOrDefault(item => item.OrderId == order.Id),
                        order, agreement, role == "buyer",
                        listPayments.Where(item => item.OrderId == order.Id).ToArray(),
                        issues.SingleOrDefault(item => item.OrderId == order.Id),
                        cancellationToken),
                    CoverPhotoUrl = evidence.Photos.FirstOrDefault()?.Url,
                    ItemPriceMinor = amounts.ItemPriceMinor,
                    BuyerTotalMinor = amounts.BuyerTotalMinor,
                    SellerTotalMinor = amounts.SellerTotalMinor,
                    Currency = agreement.Currency.Trim(),
                    PayoutStatus = payoutStatus,
                    CreatedAt = order.CreatedAt
                });
            }

            string? nextCursor = null;
            if (hasMore)
            {
                Order last = orders[^1];
                nextCursor = codec.Encode(memberId, role, status, last.CreatedAt, last.Id,
                    productType, deliveryStatus);
            }

            return new OrderListResponse { Items = items.ToArray(), NextCursor = nextCursor };
        }

        public async Task<OrderResponse> GetByIdAsync(
            Guid memberId, Guid orderId, CancellationToken cancellationToken)
        {
            await GetActiveMemberAsync(memberId, cancellationToken);
            var accessible = await (
                from order in _db.Orders.AsNoTracking()
                join product in _db.Products.AsNoTracking()
                    on order.ProductId equals product.Id
                where order.Id == orderId &&
                    (order.BuyerId == memberId || product.SellerId == memberId)
                select new { Order = order, SellerId = product.SellerId })
                .SingleOrDefaultAsync(cancellationToken);
            if (accessible == null)
            {
                throw new BusinessException(ApiErrorCode.OrderNotFound);
            }

            Order orderResult = accessible.Order;
            bool isBuyer = orderResult.BuyerId == memberId;
            OrderAgreement agreementResult = await _db.OrderAgreements.AsNoTracking()
                .SingleAsync(item => item.OrderId == orderId, cancellationToken);
            OrderShipment? shipmentResult = await _db.OrderShipments.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
            DigitalFulfillment? digitalFulfillment = await _db.DigitalFulfillments.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
            if ((shipmentResult == null) == (digitalFulfillment == null))
            {
                throw new InvalidOperationException("Order requires exactly one fulfillment type.");
            }
            List<Payment> paymentAttempts = await _db.Payments.AsNoTracking()
                .Where(item => item.OrderId == orderId).ToListAsync(cancellationToken);
            List<Payout> payoutAttempts = await _db.Payouts.AsNoTracking()
                .Where(item => item.OrderId == orderId).ToListAsync(cancellationToken);
            OrderIssue? issue = await _db.OrderIssues.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);

            Payment? applied = paymentAttempts.SingleOrDefault(item => item.AppliedAt != null);
            Payment? payment = applied;
            if (payment == null)
            {
                payment = paymentAttempts.OrderByDescending(item => item.CreatedAt)
                    .ThenByDescending(item => item.Id).FirstOrDefault();
            }

            Payout? payout = ResolvePayout(payoutAttempts);
            RecipientResponse? recipient = null;
            bool needsShipping = orderResult.Status is
                "awaiting_shipment" or "shipped" or "inspection";
            bool hasOpenIssue = issue != null && issue.ResolvedAt == null;
            bool needsDisputeEvidence = hasOpenIssue &&
                shipmentResult != null &&
                shipmentResult.ShippedAt != null;
            bool sellerNeedsRecipient = needsShipping || needsDisputeEvidence;
            if (orderResult.Status == "cancelled" && shipmentResult?.ShippedAt == null)
            {
                sellerNeedsRecipient = false;
            }

            bool canSeeRecipient = shipmentResult != null && (isBuyer ||
                (applied?.Status == "succeeded" && sellerNeedsRecipient));
            if (shipmentResult != null && canSeeRecipient)
            {
                recipient = new RecipientResponse
                {
                    Name = shipmentResult.RecipientName,
                    PhoneE164 = shipmentResult.RecipientPhoneE164,
                    Address = shipmentResult.RecipientAddress
                };
            }

            DateTimeOffset? deadline = null;
            if (shipmentResult?.DeliveredAt.HasValue == true)
            {
                deadline = shipmentResult.DeliveredAt.Value.AddHours(agreementResult.InspectionHours);
            }
            if (digitalFulfillment?.FirstRevealedAt != null)
            {
                deadline = digitalFulfillment.FirstRevealedAt.Value
                    .AddHours(agreementResult.InspectionHours);
            }

            string termsUrl = GetTermsUrl(agreementResult.TermsVersion);
            bool refunded = applied?.Status == "refunded" && applied.RefundedAt != null;
            bool refundPending = issue?.Resolution == "refund_buyer" && !refunded;
            string viewerRole = "seller";
            if (isBuyer)
            {
                viewerRole = "buyer";
            }

            PaymentSummaryResponse? paymentSummary = null;
            if (payment != null)
            {
                paymentSummary = new PaymentSummaryResponse
                {
                    Id = payment.Id,
                    Method = payment.Method,
                    Status = payment.Status,
                    AmountMinor = payment.AmountMinor,
                    Currency = payment.Currency.Trim(),
                    PaidAt = payment.PaidAt,
                    AppliedAt = payment.AppliedAt,
                    RefundedAt = payment.RefundedAt
                };
            }

            IssueResponse? issueSummary = null;
            if (issue != null)
            {
                issueSummary = new IssueResponse
                {
                    Description = issue.Description,
                    OpenedAt = issue.OpenedAt,
                    Resolution = issue.Resolution,
                    ResolvedAt = issue.ResolvedAt
                };
            }

            PayoutSummaryResponse? payoutSummary = null;
            if (payout != null)
            {
                payoutSummary = new PayoutSummaryResponse
                {
                    Status = payout.Status,
                    AmountMinor = payout.AmountMinor,
                    Currency = payout.Currency.Trim(),
                    PaidAt = payout.PaidAt
                };
            }

            return new OrderResponse
            {
                Id = orderResult.Id,
                OrderNumber = orderResult.OrderNumber,
                ProductId = orderResult.ProductId,
                ViewerRole = viewerRole,
                Status = orderResult.Status,
                CreatedAt = orderResult.CreatedAt,
                UpdatedAt = orderResult.UpdatedAt,
                ReservationExpiresAt = orderResult.ReservationExpiresAt,
                BuyerConfirmedAt = orderResult.BuyerConfirmedAt,
                ReleaseEligibleAt = orderResult.ReleaseEligibleAt,
                Agreement = new OrderAgreementResponse
                {
                    ProductRevision = agreementResult.ProductRevision,
                    Product = OrderEvidenceCodec.Read(agreementResult.ProductSnapshot, _photos),
                    Amounts = GetAmounts(agreementResult),
                    InspectionHours = agreementResult.InspectionHours,
                    TermsVersion = agreementResult.TermsVersion,
                    TermsUrl = termsUrl,
                    AgreedAt = agreementResult.AgreedAt
                },
                Shipment = shipmentResult == null ? null : new OrderShipmentResponse
                {
                    Recipient = recipient, Carrier = shipmentResult.Carrier,
                    TrackingNumber = shipmentResult.TrackingNumber,
                    ShippedAt = shipmentResult.ShippedAt,
                    DeliveredAt = shipmentResult.DeliveredAt
                },
                DigitalDelivery = await MapDigitalDeliveryAsync(
                    digitalFulfillment, orderResult, agreementResult, isBuyer,
                    paymentAttempts, issue, cancellationToken),
                InspectionDeadlineAt = deadline,
                Payment = paymentSummary,
                Issue = issueSummary,
                RefundPending = refundPending,
                Payout = payoutSummary,
                AllowedActions = shipmentResult == null
                    ? AllowedActions(orderResult, isBuyer, applied, payment, issue, deadline,
                        _clock.GetUtcNow()).Where(action => action != "submit_shipment").ToArray()
                    : AllowedActions(orderResult, isBuyer, applied, payment, issue, deadline,
                        _clock.GetUtcNow())
            };
        }

        public async Task<OrderResponse> GetByIdWithAuthenticationAsync(
            Guid memberId, Guid orderId, DateTimeOffset? authenticatedAt,
            CancellationToken cancellationToken)
        {
            OrderResponse result = await GetByIdAsync(memberId, orderId, cancellationToken);
            DigitalDeliveryResponse? delivery = result.DigitalDelivery;
            if (delivery == null || result.ViewerRole != "buyer" ||
                (delivery.Status != "ready" && delivery.Status != "revealed"))
            {
                return result;
            }
            int minutes = _configuration.GetValue<int?>("Sure:Digital:ReauthenticationMinutes") ?? 15;
            if (minutes is < 1 or > 30)
            {
                throw new InvalidOperationException("Digital reauthentication window is invalid.");
            }
            DateTimeOffset now = _clock.GetUtcNow();
            if (authenticatedAt == null || authenticatedAt > now ||
                authenticatedAt <= now.AddMinutes(-minutes))
            {
                return result;
            }
            delivery.ReauthenticationRequired = false;
            delivery.CanReveal = true;
            return result;
        }

        private async Task<DigitalDeliveryResponse?> MapDigitalDeliveryAsync(
            DigitalFulfillment? fulfillment, Order order, OrderAgreement agreement, bool isBuyer,
            IReadOnlyCollection<Payment> payments, OrderIssue? issue,
            CancellationToken cancellationToken)
        {
            if (fulfillment == null)
            {
                return null;
            }
            string status = "locked";
            if (!_digitalGate.IsEnabled || _money == null ||
                issue?.Resolution == "refund_buyer")
            {
                status = "unavailable";
            }
            else
            {
                DigitalDeliveryPayload? payload = await _db.DigitalDeliveryPayloads.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == fulfillment.PayloadId &&
                        item.OrderId == order.Id && item.ProductId == order.ProductId,
                        cancellationToken);
                if (payload?.Ciphertext == null || payload.PurgedAt != null)
                {
                    status = "unavailable";
                }
                else if (fulfillment.ReadyAt != null)
                {
                    SettlementMoneySnapshot money = await _money.InspectAsync(
                        order.Id, cancellationToken);
                    try
                    {
                        DigitalRevealRules.Validate(order, order.BuyerId, Guid.Empty,
                            agreement, fulfillment, payments, issue, money,
                            _clock.GetUtcNow(), true);
                        if (fulfillment.FirstRevealedAt == null)
                        {
                            status = "ready";
                        }
                        else
                        {
                            status = "revealed";
                        }
                    }
                    catch (BusinessException)
                    {
                        status = "unavailable";
                    }
                }
            }
            return new DigitalDeliveryResponse
            {
                Status = status, ReadyAt = fulfillment.ReadyAt,
                FirstRevealedAt = fulfillment.FirstRevealedAt,
                CanReveal = false, ReauthenticationRequired = isBuyer &&
                    (status == "ready" || status == "revealed")
            };
        }

        private static RecipientResponse NormalizeRecipient(RecipientRequest request)
        {
            string name = request.Name!.Trim();
            if (name.Length is < 1 or > 120)
            {
                throw new BusinessException(ApiErrorCode.RecipientNameInvalid);
            }

            string phone = request.PhoneNumber!.Trim();
            if (Regex.IsMatch(phone, @"^0[689]\d{8}$", RegexOptions.CultureInvariant))
            {
                phone = "+66" + phone[1..];
            }

            if (!Regex.IsMatch(phone, @"^\+66[689]\d{8}$", RegexOptions.CultureInvariant))
            {
                throw new BusinessException(ApiErrorCode.RecipientPhoneInvalid);
            }

            string address = request.Address!.Trim();
            if (address.Length is < 10 or > 700)
            {
                throw new BusinessException(ApiErrorCode.RecipientAddressInvalid);
            }

            return new RecipientResponse { Name = name, PhoneE164 = phone, Address = address };
        }

        private static bool AgreesWithQuote(OrderAgreement agreement, QuoteTokenPayload quote)
        {
            return agreement.ProductRevision == quote.Revision &&
                agreement.ItemPriceMinor == quote.ItemPriceMinor &&
                agreement.ShippingFeeMinor == quote.ShippingFeeMinor &&
                agreement.BuyerFeeMinor == quote.BuyerFeeMinor &&
                agreement.SellerFeeMinor == quote.SellerFeeMinor &&
                agreement.Currency.Trim() == quote.Currency &&
                agreement.InspectionHours == quote.InspectionHours &&
                agreement.TermsVersion == quote.TermsVersion &&
                agreement.AgreedAt < quote.ExpiresAt;
        }

        private static QuoteAmounts GetAmounts(OrderAgreement agreement)
        {
            long buyer = checked(checked(agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor) + agreement.BuyerFeeMinor);
            long seller = checked(checked(agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor) - agreement.SellerFeeMinor);
            if (buyer > ClientSafeInteger || seller <= 0 || seller > ClientSafeInteger)
            {
                throw new InvalidOperationException("Agreement amounts are outside the client-safe range.");
            }

            return new QuoteAmounts(
                agreement.ItemPriceMinor, agreement.ShippingFeeMinor,
                agreement.BuyerFeeMinor, agreement.SellerFeeMinor, buyer, seller);
        }

        private static Payout? ResolvePayout(IEnumerable<Payout> attempts)
        {
            Payout[] ordered = attempts.OrderByDescending(item => item.CreatedAt)
                .ThenByDescending(item => item.Id).ToArray();
            if (ordered.Count(item => item.Status == "succeeded") > 1)
            {
                throw new InvalidOperationException("Multiple successful payouts require reconciliation.");
            }

            Payout? succeeded = ordered.FirstOrDefault(item => item.Status == "succeeded");
            if (succeeded != null)
            {
                return succeeded;
            }

            Payout? active = ordered.FirstOrDefault(item =>
                item.Status == "pending" || item.Status == "processing");
            if (active != null)
            {
                return active;
            }

            return ordered.FirstOrDefault();
        }

        private static string[] AllowedActions(
            Order order, bool isBuyer, Payment? applied, Payment? payment,
            OrderIssue? issue, DateTimeOffset? deadline, DateTimeOffset now)
        {
            List<string> actions = new List<string>();
            if (isBuyer)
            {
                if (order.Status == "awaiting_payment" &&
                    order.ReservationExpiresAt > now && applied == null)
                {
                    if (payment == null || payment.Status is "failed" or "cancelled")
                    {
                        actions.Add("pay");
                    }
                    else if (payment.Status == "pending")
                    {
                        actions.Add("resume_payment");
                    }
                }

                if (order.Status == "inspection" && deadline > now &&
                    applied?.Status == "succeeded" && issue == null)
                {
                    actions.Add("confirm_receipt");
                    actions.Add("report_issue");
                }
            }
            else if (order.Status == "awaiting_shipment" && applied?.Status == "succeeded")
            {
                actions.Add("submit_shipment");
            }

            return actions.ToArray();
        }

        private string GetTermsUrl(string version)
        {
            PolicyDocument active = DealTermsConfiguration.GetRequired(_configuration);
            string? historicalUrl = _configuration[$"Sure:DealTermsUrls:{version}"];
            string? nestedHistoricalUrl =
                _configuration[$"Sure:Policies:DealTerms:Versions:{version}:Url"];
            if (historicalUrl != null && nestedHistoricalUrl != null &&
                !string.Equals(historicalUrl, nestedHistoricalUrl, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Conflicting historical deal terms URLs are not allowed.");
            }

            if (historicalUrl == null)
            {
                historicalUrl = nestedHistoricalUrl;
            }

            string? url = historicalUrl;
            if (version == active.Version)
            {
                url = active.Url;
                if (historicalUrl != null &&
                    !string.Equals(historicalUrl, url, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Conflicting deal terms URL for the active version.");
                }
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ||
                address.Scheme != Uri.UriSchemeHttps || address.UserInfo.Length != 0)
            {
                throw new InvalidOperationException(
                    "Versioned HTTPS terms must remain available for existing agreements.");
            }

            return address.AbsoluteUri;
        }

        private OrderCursorCodec GetCursorCodec()
        {
            string key = _configuration["Sure:QuoteSigningKey"]
                ?? throw new InvalidOperationException("The pagination signing key is not configured.");
            return new OrderCursorCodec(key);
        }

        private async Task<User> GetActiveMemberAsync(
            Guid memberId, CancellationToken cancellationToken)
        {
            User? member = await _db.Users.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == memberId, cancellationToken);
            if (member == null)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            if (member.AccountStatus != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            return member;
        }
    }

    public static class OrderServiceRegistration
    {
        public static IServiceCollection AddOrderFeature(this IServiceCollection services)
        {
            services.AddScoped<IOrderService, OrderService>();
            return services;
        }
    }
}
