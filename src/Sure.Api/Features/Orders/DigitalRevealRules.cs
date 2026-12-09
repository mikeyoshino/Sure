using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Features.Payments;
using Sure.Api.Features.Products;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Orders
{
    public static class DigitalRevealRules
    {
        public static void Validate(
            Order order, Guid memberId, Guid sellerId, OrderAgreement agreement,
            DigitalFulfillment fulfillment, IReadOnlyCollection<Payment> payments,
            OrderIssue? issue, SettlementMoneySnapshot money, DateTimeOffset now,
            bool recentAuthentication)
        {
            if (order.BuyerId != memberId)
            {
                if (sellerId == memberId)
                {
                    throw new BusinessException(ApiErrorCode.AccessDenied);
                }
                throw new BusinessException(ApiErrorCode.OrderNotFound);
            }
            if (!recentAuthentication)
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryReauthenticationRequired);
            }
            if (fulfillment.OrderId != order.Id || agreement.OrderId != order.Id ||
                agreement.InspectionHours <= 0)
            {
                throw new InvalidOperationException("Digital order evidence is incomplete.");
            }
            if (fulfillment.ReadyAt == null)
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryNotReady);
            }
            if (fulfillment.RetentionExpiresAt <= now)
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryRetentionExpired);
            }

            if (fulfillment.FirstRevealedAt == null)
            {
                if (order.Status != "awaiting_shipment" || issue != null)
                {
                    throw new BusinessException(ApiErrorCode.OrderStateConflict);
                }

            }
            else if (order.Status != "inspection" && order.Status != "issue_open" &&
                order.Status != "completed")
            {
                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }
            if (issue?.Resolution == "refund_buyer")
            {
                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }

            Payment[] applied = payments.Where(item => item.AppliedAt != null).ToArray();
            if (applied.Length != 1 || payments.Any(item => item.AppliedAt == null &&
                (item.PaidAt != null || item.Status != "failed" && item.Status != "cancelled")))
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryNotReady);
            }
            Payment payment = applied[0];
            long total = PaymentRules.BuyerTotal(agreement);
            if (payment.Status != "succeeded" || payment.PaidAt == null ||
                payment.RefundedAt != null || payment.Currency.Trim() != "THB" ||
                payment.AmountMinor != total || !money.IsAuthoritative ||
                money.HasHoldOrUnknownOutcome || money.HasOpenPaymentSession ||
                money.FullRefundConfirmed || money.AppliedPaymentId != payment.Id ||
                money.Currency != "THB" || money.ReceivedMinor != total ||
                money.RefundedMinor != 0)
            {
                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }
        }
    }

    public static class DigitalReleaseSafety
    {
        public static async Task<bool> IsSafeAsync(
            SureDbContext db, Order order, DigitalFulfillment fulfillment,
            DigitalTradingGate? gate, ISettlementMoneyInspector? inspector,
            DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (gate?.IsEnabled != true || inspector == null)
            {
                return false;
            }

            DigitalDeliveryPayload? payload = await db.DigitalDeliveryPayloads.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == fulfillment.PayloadId &&
                    item.OrderId == order.Id && item.ProductId == order.ProductId,
                    cancellationToken);
            if (payload?.Ciphertext == null || payload.PurgedAt != null)
            {
                return false;
            }
            OrderAgreement agreement = await db.OrderAgreements.AsNoTracking()
                .SingleAsync(item => item.OrderId == order.Id, cancellationToken);
            Payment[] payments = await db.Payments.AsNoTracking()
                .Where(item => item.OrderId == order.Id).ToArrayAsync(cancellationToken);
            OrderIssue? issue = await db.OrderIssues.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == order.Id, cancellationToken);
            SettlementMoneySnapshot money = await inspector.InspectAsync(
                order.Id, cancellationToken);
            try
            {
                DigitalRevealRules.Validate(order, order.BuyerId, Guid.Empty, agreement,
                    fulfillment, payments, issue, money, now, true);
                return true;
            }
            catch (BusinessException)
            {
                return false;
            }
        }
    }
}
