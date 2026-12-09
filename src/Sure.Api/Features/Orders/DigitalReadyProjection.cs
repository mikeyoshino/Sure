using Microsoft.EntityFrameworkCore;
using Sure.Api.Features.Products;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Orders
{
    public sealed class DigitalReadyProjection
    {
        private readonly SureDbContext _db;
        private readonly DigitalTradingGate _gate;
        private readonly ISettlementMoneyInspector? _money;
        private readonly TimeProvider _clock;

        public DigitalReadyProjection(SureDbContext db, DigitalTradingGate gate,
            TimeProvider clock, ISettlementMoneyInspector? money = null)
        {
            _db = db;
            _gate = gate;
            _money = money;
            _clock = clock;
        }

        public async Task<Guid[]> GetReadyOrderIdsAsync(
            Guid buyerId, CancellationToken cancellationToken)
        {
            if (!_gate.IsEnabled || _money == null)
            {
                return Array.Empty<Guid>();
            }

            DateTimeOffset now = _clock.GetUtcNow();
            var candidates = await (
                from order in _db.Orders.AsNoTracking()
                join fulfillment in _db.DigitalFulfillments.AsNoTracking()
                    on order.Id equals fulfillment.OrderId
                join payload in _db.DigitalDeliveryPayloads.AsNoTracking()
                    on fulfillment.PayloadId equals payload.Id
                join agreement in _db.OrderAgreements.AsNoTracking()
                    on order.Id equals agreement.OrderId
                join payment in _db.Payments.AsNoTracking()
                    on order.Id equals payment.OrderId
                where order.BuyerId == buyerId && order.Status == "awaiting_shipment" &&
                    fulfillment.ReadyAt != null && fulfillment.FirstRevealedAt == null &&
                    payload.PurgedAt == null && payload.Ciphertext != null &&
                    (fulfillment.RetentionExpiresAt == null ||
                        fulfillment.RetentionExpiresAt > now) &&
                    payment.Status == "succeeded" && payment.PaidAt != null &&
                    payment.AppliedAt != null && payment.RefundedAt == null &&
                    payment.Currency == "THB" && agreement.Currency == "THB" &&
                    payment.AmountMinor == agreement.ItemPriceMinor +
                        agreement.ShippingFeeMinor + agreement.BuyerFeeMinor &&
                    !_db.OrderIssues.Any(issue => issue.OrderId == order.Id) &&
                    !_db.Payments.Any(attempt => attempt.OrderId == order.Id &&
                        attempt.Id != payment.Id && (attempt.PaidAt != null ||
                            attempt.Status != "failed" && attempt.Status != "cancelled"))
                select new { order.Id, PaymentId = payment.Id, payment.AmountMinor })
                .ToListAsync(cancellationToken);
            List<Guid> ids = new List<Guid>();
            foreach (var candidate in candidates)
            {
                SettlementMoneySnapshot money = await _money.InspectAsync(
                    candidate.Id, cancellationToken);
                if (money.IsAuthoritative && !money.HasHoldOrUnknownOutcome &&
                    !money.HasOpenPaymentSession && !money.FullRefundConfirmed &&
                    money.AppliedPaymentId == candidate.PaymentId &&
                    money.ReceivedMinor == candidate.AmountMinor &&
                    money.RefundedMinor == 0 && money.Currency == "THB")
                {
                    ids.Add(candidate.Id);
                }
            }
            return ids.ToArray();
        }
    }
}
