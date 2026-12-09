using Sure.Api.Persistence;

namespace Sure.Api.Features.Settlement
{
    // An authoritative snapshot must cover every attempt, out-of-band refund and provider hold.
    // A DB status alone cannot prove that the entire amount remains available for payout.
    public sealed record SettlementMoneySnapshot(
        bool IsAuthoritative,
        bool HasHoldOrUnknownOutcome,
        bool HasOpenPaymentSession,
        Guid? AppliedPaymentId,
        long ReceivedMinor,
        long RefundedMinor,
        string Currency,
        bool FullRefundConfirmed);

    public static class PayoutEligibility
    {
        public static bool CanPrepare(
            Order order, OrderAgreement agreement, User seller,
            SellerBankAccount bank, IReadOnlyCollection<Payment> payments,
            OrderIssue? issue, IReadOnlyCollection<Payout> payouts,
            SettlementMoneySnapshot money, DateTimeOffset now, OrderShipment? shipment,
            DigitalFulfillment? fulfillment = null, bool digitalEnabled = false)
        {
            DateTimeOffset? deliveredAt = shipment?.DeliveredAt;
            if (fulfillment != null)
            {
                if (!digitalEnabled || shipment != null ||
                    fulfillment.OrderId != order.Id || fulfillment.ReadyAt == null ||
                    fulfillment.FirstRevealedAt == null ||
                    fulfillment.FirstRevealedAt < fulfillment.ReadyAt ||
                    fulfillment.RetentionExpiresAt <= now)
                {
                    return false;
                }
                deliveredAt = fulfillment.FirstRevealedAt;
            }
            if (order.Status != "completed" ||
                order.ReleaseEligibleAt == null || order.ReleaseEligibleAt > now ||
                agreement.OrderId != order.Id || agreement.Currency.Trim() != "THB" ||
                agreement.InspectionHours <= 0 ||
                (shipment == null && fulfillment == null) ||
                (shipment != null && (shipment.OrderId != order.Id ||
                    shipment.ShippedAt == null || shipment.DeliveredAt < shipment.ShippedAt)) ||
                deliveredAt == null || deliveredAt.Value.Offset != TimeSpan.Zero ||
                deliveredAt > now)
            {
                return false;
            }

            if (order.BuyerConfirmedAt != null)
            {
                if (order.BuyerConfirmedAt < deliveredAt ||
                    order.ReleaseEligibleAt < order.BuyerConfirmedAt)
                {
                    return false;
                }
            }
            else if (issue?.Resolution == "release_seller" &&
                issue.ResolvedAt != null)
            {
                if (issue.ResolvedAt < deliveredAt ||
                    order.ReleaseEligibleAt < issue.ResolvedAt)
                {
                    return false;
                }
            }
            else if (order.ReleaseEligibleAt <
                deliveredAt.Value.AddHours(agreement.InspectionHours))
            {
                return false;
            }

            if (issue != null && (issue.ResolvedAt == null || issue.Resolution != "release_seller"))
            {
                return false;
            }

            if (seller.AccountStatus != "active" || seller.SellerStatus != "verified" ||
                bank.UserId != seller.Id || !bank.IsActive ||
                bank.VerificationStatus != "verified" || bank.VerifiedAt == null)
            {
                return false;
            }

            foreach (Payout payout in payouts)
            {
                if (payout.Status != "failed")
                {
                    return false;
                }
            }

            Payment? receipt = null;
            foreach (Payment payment in payments)
            {
                if (payment.AppliedAt != null)
                {
                    if (receipt != null)
                    {
                        return false;
                    }

                    receipt = payment;
                }
                else if (payment.PaidAt != null ||
                    payment.Status != "failed" && payment.Status != "cancelled")
                {
                    return false;
                }
            }

            if (receipt == null)
            {
                return false;
            }

            decimal expectedBuyer = (decimal)agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor + agreement.BuyerFeeMinor;
            decimal expectedSeller = (decimal)agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor - agreement.SellerFeeMinor;
            if (expectedBuyer < 1 || expectedBuyer > long.MaxValue ||
                expectedSeller < 1 || expectedSeller > long.MaxValue ||
                receipt.OrderId != order.Id || receipt.PaidAt == null ||
                receipt.Status != "succeeded" || receipt.RefundedAt != null ||
                receipt.Currency.Trim() != "THB" || receipt.AmountMinor != expectedBuyer)
            {
                return false;
            }

            if (!money.IsAuthoritative || money.HasHoldOrUnknownOutcome ||
                money.HasOpenPaymentSession || money.FullRefundConfirmed ||
                money.AppliedPaymentId != receipt.Id ||
                money.Currency != "THB" || money.ReceivedMinor != expectedBuyer ||
                money.RefundedMinor != 0)
            {
                return false;
            }

            return true;
        }
    }
}
