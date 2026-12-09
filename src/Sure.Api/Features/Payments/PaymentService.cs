using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sure.Api.Contracts;
using Sure.Api.Features.Members;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Payments
{
    public sealed class PaymentService : IPaymentService
    {
        private readonly SureDbContext _database;
        private readonly IStripeGateway _gateway;
        private readonly SellerReadinessEvaluator _readiness;
        private readonly TimeProvider _clock;
        private readonly DigitalTradingGate? _digitalGate;

        public PaymentService(SureDbContext database, IStripeGateway gateway,
            SellerReadinessEvaluator readiness, TimeProvider clock,
            DigitalTradingGate? digitalGate = null)
        {
            _database = database;
            _gateway = gateway;
            _readiness = readiness;
            _clock = clock;
            _digitalGate = digitalGate;
        }

        public async Task<PaymentCreateResult> CreateAsync(
            Guid orderId, Guid memberId, Guid idempotencyKey, string? method,
            CancellationToken cancellationToken)
        {
            if (method != "card" && method != "promptpay")
            {
                throw new BusinessException(ApiErrorCode.PaymentMethodUnavailable);
            }

            Payment payment;
            DateTimeOffset expiresAt = default;
            bool existing = false;
            await using (var transaction = await _database.Database.BeginTransactionAsync(cancellationToken))
            {
                Order order = await LockOrderAsync(orderId, memberId, cancellationToken);
                Product currentProduct = await _database.Products.AsNoTracking()
                    .SingleAsync(item => item.Id == order.ProductId, cancellationToken);
                if (currentProduct.ProductType == "digital")
                {
                    if (_digitalGate?.IsEnabled != true)
                    {
                        throw new BusinessException(ApiErrorCode.DigitalTradingNotEnabled);
                    }
                    if (currentProduct.GameId.HasValue &&
                        !await _database.Games.AsNoTracking().AnyAsync(
                            item => item.Id == currentProduct.GameId &&
                                item.Status == "active", cancellationToken))
                    {
                        throw new BusinessException(ApiErrorCode.GameUnavailable);
                    }
                }
                Payment? sameKey = await _database.Payments
                    .SingleOrDefaultAsync(candidate => candidate.IdempotencyKey ==
                        idempotencyKey.ToString("D"), cancellationToken);
                if (sameKey != null)
                {
                    if (sameKey.OrderId != orderId || sameKey.Method != method)
                    {
                        throw new BusinessException(ApiErrorCode.PaymentIdempotencyConflict);
                    }

                    payment = sameKey;
                    existing = true;
                }
                else
                {
                    if (await _database.Payments.AnyAsync(candidate =>
                            candidate.OrderId == orderId && candidate.AppliedAt != null,
                            cancellationToken))
                    {
                        throw new BusinessException(ApiErrorCode.PaymentAlreadyApplied);
                    }

                    if (await _database.Payments.AnyAsync(candidate =>
                            candidate.OrderId == orderId && candidate.PaidAt != null &&
                            candidate.AppliedAt == null, cancellationToken))
                    {
                        throw new BusinessException(ApiErrorCode.PaymentOutcomeUnconfirmed);
                    }

                    if (order.Status != "awaiting_payment")
                    {
                        throw new BusinessException(ApiErrorCode.OrderStateConflict);
                    }

                    DateTimeOffset now = _clock.GetUtcNow();
                    expiresAt = PaymentRules.CheckoutExpiration(order, now, now);

                    if (await _database.Payments.AnyAsync(candidate =>
                            candidate.OrderId == orderId && candidate.Status == "pending",
                            cancellationToken))
                    {
                        throw new BusinessException(ApiErrorCode.PaymentAttemptInProgress);
                    }

                    Product product = await _database.Products
                        .SingleAsync(candidate => candidate.Id == order.ProductId, cancellationToken);
                    User seller = await _database.Users
                        .SingleAsync(candidate => candidate.Id == product.SellerId, cancellationToken);
                    SellerBankAccount? account = await _database.SellerBankAccounts
                        .SingleOrDefaultAsync(candidate => candidate.UserId == seller.Id &&
                            candidate.IsActive, cancellationToken);
                    SellerReadiness readiness = _readiness.Evaluate(seller, account);
                    if (!readiness.CanAcceptPayment)
                    {
                        throw new BusinessException((ApiErrorCode)readiness.BlockingCodes[0]);
                    }
                    OrderAgreement agreement = await _database.OrderAgreements
                        .SingleAsync(candidate => candidate.OrderId == orderId, cancellationToken);
                    long total = PaymentRules.BuyerTotal(agreement);
                    PaymentRules.ValidateMethodAmount(method, total);

                    payment = new Payment
                    {
                        Id = Guid.NewGuid(),
                        OrderId = orderId,
                        Provider = "stripe",
                        IdempotencyKey = idempotencyKey.ToString("D"),
                        Method = method,
                        AmountMinor = total,
                        Currency = agreement.Currency,
                        Status = "pending",
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _database.Payments.Add(payment);
                    try
                    {
                        await _database.SaveChangesAsync(cancellationToken);
                    }
                    catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                    {
                        SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName:
                            "ux_payments_idempotency_key" or "ux_payments_provider_payment_id"
                    })
                    {
                        throw new BusinessException(ApiErrorCode.PaymentIdempotencyConflict);
                    }
                }

                await transaction.CommitAsync(cancellationToken);
            }

            if (payment.ProviderPaymentId == null)
            {
                DateTimeOffset now = _clock.GetUtcNow();
                if (existing)
                {
                    if (payment.CreatedAt.AddHours(23) <= now.AddMinutes(32))
                    {
                        // Stripe's retention of idempotency keys is finite; never replay with a new key.
                        return new PaymentCreateResult(ToAction(payment, null, now), 200);
                    }

                    Order order = await _database.Orders.AsNoTracking()
                        .SingleAsync(candidate => candidate.Id == orderId, cancellationToken);
                    if (order.Status != "awaiting_payment" ||
                        order.ReservationExpiresAt <= now.AddMinutes(32))
                    {
                        return new PaymentCreateResult(ToAction(payment, null, now), 200);
                    }

                    expiresAt = PaymentRules.CheckoutExpiration(order, payment.CreatedAt, now);
                }

                StripeSession created = await _gateway.CreateSessionAsync(payment, expiresAt, cancellationToken);
                ValidateSession(payment, created);
                await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
                Order locked = await LockOrderAsync(orderId, memberId, cancellationToken);
                Payment current = await _database.Payments.SingleAsync(
                    candidate => candidate.Id == payment.Id, cancellationToken);
                await _database.Entry(current).ReloadAsync(cancellationToken);
                if (current.ProviderPaymentId != null && current.ProviderPaymentId != created.Id)
                {
                    throw new InvalidOperationException("Stripe payment reference changed.");
                }

                current.ProviderPaymentId = created.Id;
                current.UpdatedAt = _clock.GetUtcNow();
                await _database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                payment = current;
                if (locked.Status != "awaiting_payment" ||
                    locked.ReservationExpiresAt <= _clock.GetUtcNow())
                {
                    if (existing)
                    {
                        return new PaymentCreateResult(ToAction(payment, null, _clock.GetUtcNow()), 200);
                    }

                    return new PaymentCreateResult(ToAction(payment, null, _clock.GetUtcNow()), 202);
                }

                PaymentActionResponse action = ToAction(payment, created, _clock.GetUtcNow());
                if (existing)
                {
                    return new PaymentCreateResult(action, 200);
                }

                if (action.NextAction == null)
                {
                    return new PaymentCreateResult(action, 202);
                }

                return new PaymentCreateResult(action, 201);
            }

            if (payment.PaidAt != null || payment.Status != "pending")
            {
                return new PaymentCreateResult(ToAction(payment, null, _clock.GetUtcNow()), 200);
            }

            StripeSession session = await _gateway.GetSessionAsync(
                payment.ProviderPaymentId, cancellationToken);
            ValidateSession(payment, session);
            Order currentOrder = await _database.Orders.AsNoTracking().SingleAsync(
                candidate => candidate.Id == orderId, cancellationToken);
            if (currentOrder.Status != "awaiting_payment" ||
                currentOrder.ReservationExpiresAt <= _clock.GetUtcNow())
            {
                return new PaymentCreateResult(ToAction(payment, null, _clock.GetUtcNow()), 200);
            }

            return new PaymentCreateResult(ToAction(payment, session, _clock.GetUtcNow()), 200);
        }

        public async Task<PaymentActionResponse> GetAsync(
            Guid orderId, Guid paymentId, Guid memberId, CancellationToken cancellationToken)
        {
            Order order = await FindOrderAsync(orderId, memberId, cancellationToken);
            Payment? payment = await _database.Payments.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == paymentId &&
                    candidate.OrderId == orderId, cancellationToken);
            if (payment == null)
            {
                throw new BusinessException(ApiErrorCode.PaymentNotFound);
            }

            StripeSession? session = null;
            if (payment.ProviderPaymentId != null && payment.Status == "pending" &&
                payment.PaidAt == null &&
                order.Status == "awaiting_payment" &&
                order.ReservationExpiresAt > _clock.GetUtcNow())
            {
                session = await _gateway.GetSessionAsync(
                    payment.ProviderPaymentId, cancellationToken);
                ValidateSession(payment, session);
            }

            return ToAction(payment, session, _clock.GetUtcNow());
        }

        private async Task<Order> LockOrderAsync(
            Guid orderId, Guid memberId, CancellationToken cancellationToken)
        {
            Guid lockedId = await _database.Database
                .SqlQueryRaw<Guid>("SELECT id AS \"Value\" FROM orders WHERE id = {0} FOR UPDATE", orderId)
                .SingleOrDefaultAsync(cancellationToken);
            if (lockedId == Guid.Empty)
            {
                throw new BusinessException(ApiErrorCode.OrderNotFound);
            }

            Order order = await FindOrderAsync(orderId, memberId, cancellationToken);
            await _database.Entry(order).ReloadAsync(cancellationToken);
            return order;
        }

        private async Task<Order> FindOrderAsync(
            Guid orderId, Guid memberId, CancellationToken cancellationToken)
        {
            Order? order = await _database.Orders
                .SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken);
            if (order == null)
            {
                throw new BusinessException(ApiErrorCode.OrderNotFound);
            }

            if (order.BuyerId != memberId)
            {
                bool isSeller = await _database.Products.AnyAsync(
                    product => product.Id == order.ProductId && product.SellerId == memberId,
                    cancellationToken);
                if (isSeller)
                {
                    throw new BusinessException(ApiErrorCode.AccessDenied);
                }

                throw new BusinessException(ApiErrorCode.OrderNotFound);
            }

            return order;
        }

        internal static void ValidateSession(Payment payment, StripeSession session)
        {
            if (session.PaymentId != payment.Id || session.OrderId != payment.OrderId ||
                session.Method != payment.Method || session.AmountMinor != payment.AmountMinor ||
                session.Currency != payment.Currency ||
                (payment.ProviderPaymentId != null && payment.ProviderPaymentId != session.Id))
            {
                throw new InvalidOperationException("Stripe checkout session does not match pending payment.");
            }
        }

        private static PaymentActionResponse ToAction(
            Payment payment, StripeSession? session, DateTimeOffset now)
        {
            PaymentNextActionResponse? nextAction = null;
            int? retry = null;
            if (payment.Status == "pending")
            {
                retry = 5;
                if (session != null && session.Status == "open" &&
                    session.PaymentStatus == "unpaid" && session.ExpiresAt > now &&
                    session.Url != null && StripeGateway.IsStripeCheckoutUrl(session.Url))
                {
                    nextAction = new PaymentNextActionResponse(session.Url, session.ExpiresAt);
                    retry = null;
                }
            }

            return new PaymentActionResponse(new PaymentSummaryResponse(
                payment.Id, payment.Method, payment.Status, payment.AmountMinor, payment.Currency,
                payment.PaidAt, payment.AppliedAt, payment.RefundedAt), nextAction, retry);
        }
    }
}
