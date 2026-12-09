using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Resolution
{
    public sealed class IssueResolutionService : IIssueResolutionService
    {
        private const long ClientSafeInteger = 9007199254740991;
        private readonly SureDbContext _database;
        private readonly IIssueResolutionAudit _audit;
        private readonly TimeProvider _clock;
        private readonly IConfiguration _configuration;
        private readonly IProductPhotoReader _photos;
        private readonly DigitalTradingGate? _digitalGate;
        private readonly ISettlementMoneyInspector? _money;

        public IssueResolutionService(
            SureDbContext database, IIssueResolutionAudit audit, TimeProvider clock,
            IConfiguration configuration, IProductPhotoReader photos,
            DigitalTradingGate? digitalGate = null, ISettlementMoneyInspector? money = null)
        {
            _database = database;
            _audit = audit;
            _clock = clock;
            _configuration = configuration;
            _photos = photos;
            _digitalGate = digitalGate;
            _money = money;
        }

        public async Task<OrderResponse> ResolveAsync(
            Guid orderId, string resolution, string actorId, Guid correlationId,
            CancellationToken cancellationToken)
        {
            if (resolution != "release_seller" && resolution != "refund_buyer")
            {
                throw new BusinessException(ApiErrorCode.OrderIssueResolutionInvalid);
            }

            if (string.IsNullOrEmpty(actorId) ||
                !Regex.IsMatch(actorId, @"\A[A-Za-z0-9._:@-]{1,128}\z",
                    RegexOptions.CultureInvariant) ||
                correlationId == Guid.Empty)
            {
                throw new BusinessException(ApiErrorCode.AccessDenied);
            }

            await using IDbContextTransaction transaction =
                await _database.Database.BeginTransactionAsync(cancellationToken);
            Order order = await _database.Orders.FromSqlInterpolated(
                $"SELECT * FROM orders WHERE id = {orderId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new BusinessException(ApiErrorCode.OrderNotFound);
            await _database.Entry(order).ReloadAsync(cancellationToken);

            OrderIssue issue = await _database.OrderIssues.FromSqlInterpolated(
                $"SELECT * FROM order_issues WHERE order_id = {orderId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new BusinessException(ApiErrorCode.OrderIssueNotFound);
            await _database.Entry(issue).ReloadAsync(cancellationToken);

            if (issue.Resolution != null && issue.Resolution != resolution)
            {
                throw new BusinessException(ApiErrorCode.OrderIssueAlreadyResolved);
            }

            if (issue.Resolution == null)
            {
                if (order.Status != "issue_open" || issue.ResolvedAt != null)
                {
                    throw new BusinessException(ApiErrorCode.OrderStateConflict);
                }

                List<Payout> payouts = await _database.Payouts.AsNoTracking()
                    .Where(item => item.OrderId == orderId).ToListAsync(cancellationToken);
                if (payouts.Any(item => item.Status == "succeeded"))
                {
                    throw new BusinessException(ApiErrorCode.PayoutAlreadySucceeded);
                }

                if (payouts.Any(item => item.Status == "processing"))
                {
                    throw new BusinessException(ApiErrorCode.PayoutOutcomeUnconfirmed);
                }

                if (payouts.Any(item => item.Status == "pending"))
                {
                    throw new BusinessException(ApiErrorCode.PayoutAttemptInProgress);
                }

                Payment? applied = await _database.Payments.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.OrderId == orderId &&
                        item.AppliedAt != null, cancellationToken);
                if (applied == null || applied.Status != "succeeded" ||
                    applied.PaidAt == null || applied.RefundedAt != null)
                {
                    if (resolution == "refund_buyer")
                    {
                        throw new BusinessException(ApiErrorCode.PaymentRefundNotAllowed);
                    }

                    throw new BusinessException(ApiErrorCode.OrderStateConflict);
                }

                OrderAgreement agreement = await _database.OrderAgreements.AsNoTracking()
                    .SingleAsync(item => item.OrderId == orderId, cancellationToken);
                long buyerTotal = checked(checked(agreement.ItemPriceMinor +
                    agreement.ShippingFeeMinor) + agreement.BuyerFeeMinor);
                if (applied.Currency.Trim() != agreement.Currency.Trim() ||
                    applied.AmountMinor != buyerTotal)
                {
                    if (resolution == "refund_buyer")
                    {
                        throw new BusinessException(ApiErrorCode.PaymentRefundNotAllowed);
                    }

                    throw new BusinessException(ApiErrorCode.PaymentAmountMismatch);
                }

                DateTimeOffset now = _clock.GetUtcNow();
                if (resolution == "release_seller")
                {
                    DigitalFulfillment? digital = await _database.DigitalFulfillments.AsNoTracking()
                        .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
                    if (digital != null && !await DigitalReleaseSafety.IsSafeAsync(
                        _database, order, digital, _digitalGate, _money, now, cancellationToken))
                    {
                        throw new BusinessException(ApiErrorCode.OrderStateConflict);
                    }
                }
                issue.Resolution = resolution;
                issue.ResolvedAt = now;
                if (resolution == "release_seller")
                {
                    order.Status = "completed";
                    order.ReleaseEligibleAt = now;
                    order.UpdatedAt = now;
                }

                // refund_buyer is only a decision: leave payment and product untouched
                // until a verified provider refund is processed by a separate worker.
                await _database.SaveChangesAsync(cancellationToken);
                await _database.Entry(order).ReloadAsync(cancellationToken);
                await _database.Entry(issue).ReloadAsync(cancellationToken);
            }

            await _audit.RecordAsync(
                _database.Database.GetDbConnection(), transaction.GetDbTransaction(),
                orderId, resolution, actorId, correlationId, _clock.GetUtcNow(),
                cancellationToken);
            OrderResponse result = await ReadStaffOrderAsync(order, issue, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }

        private async Task<OrderResponse> ReadStaffOrderAsync(
            Order order, OrderIssue issue, CancellationToken cancellationToken)
        {
            OrderAgreement agreement = await _database.OrderAgreements.AsNoTracking()
                .SingleAsync(item => item.OrderId == order.Id, cancellationToken);
            OrderShipment? shipment = await _database.OrderShipments.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == order.Id, cancellationToken);
            DigitalFulfillment? fulfillment = await _database.DigitalFulfillments.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == order.Id, cancellationToken);
            List<Payment> payments = await _database.Payments.AsNoTracking()
                .Where(item => item.OrderId == order.Id).ToListAsync(cancellationToken);
            List<Payout> payouts = await _database.Payouts.AsNoTracking()
                .Where(item => item.OrderId == order.Id).ToListAsync(cancellationToken);
            Payment? applied = payments.SingleOrDefault(item => item.AppliedAt != null);
            Payment? payment = applied;
            if (payment == null)
            {
                payment = payments.OrderByDescending(item => item.CreatedAt)
                    .ThenByDescending(item => item.Id).FirstOrDefault();
            }

            Payout? payout = payouts.FirstOrDefault(item => item.Status == "succeeded");
            if (payout == null)
            {
                payout = payouts.FirstOrDefault(item =>
                    item.Status == "pending" || item.Status == "processing");
            }
            if (payout == null)
            {
                payout = payouts.OrderByDescending(item => item.CreatedAt)
                    .ThenByDescending(item => item.Id).FirstOrDefault();
            }

            long buyer = checked(checked(agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor) + agreement.BuyerFeeMinor);
            long seller = checked(checked(agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor) - agreement.SellerFeeMinor);
            if (buyer > ClientSafeInteger || seller <= 0 || seller > ClientSafeInteger)
            {
                throw new InvalidOperationException("Agreement amounts are outside the client-safe range.");
            }

            PolicyDocument activeTerms = DealTermsConfiguration.GetRequired(_configuration);
            string? historicalUrl =
                _configuration[$"Sure:DealTermsUrls:{agreement.TermsVersion}"];
            string? nestedHistoricalUrl =
                _configuration[$"Sure:Policies:DealTerms:Versions:{agreement.TermsVersion}:Url"];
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

            string? termsUrl = historicalUrl;
            if (agreement.TermsVersion == activeTerms.Version)
            {
                termsUrl = activeTerms.Url;
                if (historicalUrl != null &&
                    !string.Equals(historicalUrl, termsUrl, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Conflicting deal terms URL for the active version.");
                }
            }

            if (!Uri.TryCreate(termsUrl, UriKind.Absolute, out Uri? address) ||
                address.Scheme != Uri.UriSchemeHttps || address.UserInfo.Length != 0)
            {
                throw new InvalidOperationException(
                    "Versioned HTTPS terms must remain available for existing agreements.");
            }

            DateTimeOffset? deadline = null;
            if (shipment?.DeliveredAt.HasValue == true)
            {
                deadline = shipment.DeliveredAt.Value.AddHours(agreement.InspectionHours);
            }
            if (fulfillment?.FirstRevealedAt != null)
            {
                deadline = fulfillment.FirstRevealedAt.Value.AddHours(agreement.InspectionHours);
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

            bool refunded = applied?.Status == "refunded" && applied.RefundedAt != null;
            return new OrderResponse
            {
                Id = order.Id,
                OrderNumber = order.OrderNumber,
                ProductId = order.ProductId,
                ViewerRole = "staff",
                Status = order.Status,
                CreatedAt = order.CreatedAt,
                UpdatedAt = order.UpdatedAt,
                ReservationExpiresAt = order.ReservationExpiresAt,
                BuyerConfirmedAt = order.BuyerConfirmedAt,
                ReleaseEligibleAt = order.ReleaseEligibleAt,
                Agreement = new OrderAgreementResponse
                {
                    ProductRevision = agreement.ProductRevision,
                    Product = OrderEvidenceCodec.Read(agreement.ProductSnapshot, _photos),
                    Amounts = new QuoteAmounts(
                        agreement.ItemPriceMinor, agreement.ShippingFeeMinor,
                        agreement.BuyerFeeMinor, agreement.SellerFeeMinor, buyer, seller),
                    InspectionHours = agreement.InspectionHours,
                    TermsVersion = agreement.TermsVersion,
                    TermsUrl = address.AbsoluteUri,
                    AgreedAt = agreement.AgreedAt
                },
                Shipment = shipment == null ? null : new OrderShipmentResponse
                {
                    Recipient = new RecipientResponse
                    {
                        Name = shipment.RecipientName,
                        PhoneE164 = shipment.RecipientPhoneE164,
                        Address = shipment.RecipientAddress
                    },
                    Carrier = shipment.Carrier,
                    TrackingNumber = shipment.TrackingNumber,
                    ShippedAt = shipment.ShippedAt,
                    DeliveredAt = shipment.DeliveredAt
                },
                DigitalDelivery = fulfillment == null ? null : new DigitalDeliveryResponse
                {
                    Status = fulfillment.FirstRevealedAt == null ? "locked" : "revealed",
                    ReadyAt = fulfillment.ReadyAt,
                    FirstRevealedAt = fulfillment.FirstRevealedAt,
                    CanReveal = false, ReauthenticationRequired = false
                },
                InspectionDeadlineAt = deadline,
                Payment = paymentSummary,
                Issue = new IssueResponse
                {
                    Description = issue.Description,
                    OpenedAt = issue.OpenedAt,
                    Resolution = issue.Resolution,
                    ResolvedAt = issue.ResolvedAt
                },
                RefundPending = issue.Resolution == "refund_buyer" && !refunded,
                Payout = payoutSummary,
                AllowedActions = Array.Empty<string>()
            };
        }
    }
}
