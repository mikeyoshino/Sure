using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Orders
{
    public interface IDigitalDeliveryService
    {
        Task<DigitalDeliveryRevealResponse> RevealAsync(
            Guid memberId, Guid orderId, Guid revealKey, DateTimeOffset? authenticatedAt,
            CancellationToken cancellationToken);
    }

    public sealed class DigitalDeliveryService : IDigitalDeliveryService
    {
        private readonly SureDbContext _db;
        private readonly DigitalTradingGate _gate;
        private readonly DigitalPayloadProtector _protector;
        private readonly ISettlementMoneyInspector? _money;
        private readonly IConfiguration _configuration;
        private readonly TimeProvider _clock;

        public DigitalDeliveryService(SureDbContext db, DigitalTradingGate gate,
            DigitalPayloadProtector protector, IConfiguration configuration, TimeProvider clock,
            ISettlementMoneyInspector? money = null)
        {
            _db = db;
            _gate = gate;
            _protector = protector;
            _money = money;
            _configuration = configuration;
            _clock = clock;
        }

        public async Task<DigitalDeliveryRevealResponse> RevealAsync(
            Guid memberId, Guid orderId, Guid revealKey, DateTimeOffset? authenticatedAt,
            CancellationToken cancellationToken)
        {
            if (revealKey == Guid.Empty)
            {
                throw new BusinessException(ApiErrorCode.IdempotencyKeyRequired);
            }
            string? account = await _db.Users.AsNoTracking().Where(item => item.Id == memberId)
                .Select(item => item.AccountStatus).SingleOrDefaultAsync(cancellationToken);
            if (account == null)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }
            if (account != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            Order order = await _db.Orders.AsNoTracking().SingleOrDefaultAsync(
                item => item.Id == orderId, cancellationToken)
                ?? throw new BusinessException(ApiErrorCode.OrderNotFound);
            Product product = await _db.Products.AsNoTracking().SingleAsync(
                item => item.Id == order.ProductId, cancellationToken);
            EnsureBuyer(order, product, memberId);
            if (product.ProductType != "digital")
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryNotApplicable);
            }
            _gate.EnsureEnabled();
            bool recent = IsRecentAuthentication(authenticatedAt);
            if (!recent)
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryReauthenticationRequired);
            }
            DigitalFulfillment fulfillment = await _db.DigitalFulfillments.AsNoTracking()
                .SingleAsync(item => item.OrderId == order.Id, cancellationToken);
            DigitalDeliveryPayload payload = await _db.DigitalDeliveryPayloads.AsNoTracking()
                .SingleAsync(item => item.Id == fulfillment.PayloadId &&
                    item.OrderId == order.Id && item.ProductId == product.Id, cancellationToken);
            if (payload.PurgedAt != null)
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryRetentionExpired);
            }
            if (_money == null || !_money.SupportsDurablePayoutHold)
            {
                throw new BusinessException(ApiErrorCode.DigitalTradingNotEnabled);
            }
            SettlementMoneySnapshot money = await _money.InspectAsync(order.Id, cancellationToken);
            OrderAgreement agreement = await _db.OrderAgreements.AsNoTracking().SingleAsync(
                item => item.OrderId == order.Id, cancellationToken);
            Payment[] payments = await _db.Payments.AsNoTracking().Where(
                item => item.OrderId == order.Id).ToArrayAsync(cancellationToken);
            OrderIssue? issue = await _db.OrderIssues.AsNoTracking().SingleOrDefaultAsync(
                item => item.OrderId == order.Id, cancellationToken);
            DigitalRevealRules.Validate(order, memberId, product.SellerId, agreement,
                fulfillment, payments, issue, money, _clock.GetUtcNow(), recent);
            string content = await _protector.DecryptAsync(payload, cancellationToken);

            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            Order lockedOrder = await _db.Orders.FromSqlInterpolated(
                $"SELECT * FROM orders WHERE id = {orderId} FOR UPDATE")
                .SingleAsync(cancellationToken);
            await _db.Entry(lockedOrder).ReloadAsync(cancellationToken);
            Product lockedProduct = await _db.Products.AsNoTracking().SingleAsync(
                item => item.Id == lockedOrder.ProductId, cancellationToken);
            EnsureBuyer(lockedOrder, lockedProduct, memberId);
            _gate.EnsureEnabled();
            if (lockedProduct.ProductType != "digital")
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryNotApplicable);
            }
            DigitalFulfillment current = await _db.DigitalFulfillments.SingleAsync(
                item => item.OrderId == orderId, cancellationToken);
            await _db.Entry(current).ReloadAsync(cancellationToken);
            DigitalDeliveryPayload currentPayload = await _db.DigitalDeliveryPayloads.AsNoTracking()
                .SingleAsync(item => item.Id == current.PayloadId, cancellationToken);
            if (current.PayloadId != payload.Id || currentPayload.PurgedAt != null ||
                currentPayload.ProductId != product.Id || currentPayload.OrderId != orderId ||
                currentPayload.PayloadVersion != payload.PayloadVersion)
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryUnavailable);
            }
            Payment[] currentPayments = await _db.Payments.AsNoTracking().Where(
                item => item.OrderId == orderId).ToArrayAsync(cancellationToken);
            OrderIssue? currentIssue = await _db.OrderIssues.AsNoTracking().SingleOrDefaultAsync(
                item => item.OrderId == orderId, cancellationToken);
            DigitalRevealRules.Validate(lockedOrder, memberId, lockedProduct.SellerId,
                agreement, current, currentPayments, currentIssue, money,
                _clock.GetUtcNow(), IsRecentAuthentication(authenticatedAt));
            if (current.FirstRevealedAt == null)
            {
                DateTimeOffset now = _clock.GetUtcNow();
                now = new DateTimeOffset(now.Ticks - now.Ticks % 10, TimeSpan.Zero);
                current.FirstRevealedAt = now;
                current.FirstRevealKey = revealKey;
                lockedOrder.Status = "inspection";
                lockedOrder.UpdatedAt = now;
                await _db.SaveChangesAsync(cancellationToken);
            }
            DateTimeOffset first = current.FirstRevealedAt.Value;
            await transaction.CommitAsync(cancellationToken);
            return new DigitalDeliveryRevealResponse
            {
                OrderId = orderId, Content = content, FirstRevealedAt = first,
                InspectionDeadlineAt = first.AddHours(agreement.InspectionHours)
            };
        }

        private bool IsRecentAuthentication(DateTimeOffset? authenticatedAt)
        {
            int minutes = _configuration.GetValue<int?>("Sure:Digital:ReauthenticationMinutes") ?? 15;
            if (minutes is < 1 or > 30)
            {
                throw new InvalidOperationException("Digital reauthentication window is invalid.");
            }
            DateTimeOffset now = _clock.GetUtcNow();
            return authenticatedAt.HasValue && authenticatedAt.Value <= now &&
                authenticatedAt.Value > now.AddMinutes(-minutes);
        }

        private static void EnsureBuyer(Order order, Product product, Guid memberId)
        {
            if (order.BuyerId == memberId)
            {
                return;
            }
            if (product.SellerId == memberId)
            {
                throw new BusinessException(ApiErrorCode.AccessDenied);
            }
            throw new BusinessException(ApiErrorCode.OrderNotFound);
        }
    }
}
