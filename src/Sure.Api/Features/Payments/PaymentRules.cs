using Sure.Api.Contracts;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Payments
{
    public static class PaymentRules
    {
        public static long BuyerTotal(OrderAgreement agreement)
        {
            decimal amount = (decimal)agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor + agreement.BuyerFeeMinor;
            if (agreement.Currency != "THB" || agreement.ItemPriceMinor < 1 ||
                agreement.ShippingFeeMinor < 0 || agreement.BuyerFeeMinor < 0 ||
                amount < 1 || amount > long.MaxValue)
            {
                throw new BusinessException(ApiErrorCode.PaymentAmountUnsupported);
            }

            return (long)amount;
        }

        public static DateTimeOffset CheckoutExpiration(
            Order order, DateTimeOffset paymentCreatedAt, DateTimeOffset now)
        {
            if (order.ReservationExpiresAt == null || order.ReservationExpiresAt <= now.AddMinutes(32))
            {
                throw new BusinessException(ApiErrorCode.OrderReservationExpired);
            }

            DateTimeOffset expiresAt = order.ReservationExpiresAt.Value.AddMinutes(-1);
            DateTimeOffset providerLimit = paymentCreatedAt.AddHours(23);
            if (expiresAt > providerLimit)
            {
                expiresAt = providerLimit;
            }

            if (expiresAt <= now.AddMinutes(32))
            {
                throw new BusinessException(ApiErrorCode.OrderReservationExpired);
            }

            return expiresAt;
        }

        public static void ValidateMethodAmount(string method, long amountMinor)
        {
            if (amountMinor < 1000 || amountMinor > 99999999)
            {
                throw new BusinessException(ApiErrorCode.PaymentAmountUnsupported);
            }
        }

        public static void ApplyVerifiedSession(Payment payment, Order order, Product product,
            StripeSession session, DateTimeOffset now)
        {
            if (session.PaymentId != payment.Id || session.OrderId != order.Id ||
                session.Method != payment.Method || session.Id != payment.ProviderPaymentId)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            if (session.PaymentStatus == "paid")
            {
                if (!session.VerifiedReceipt)
                {
                    throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
                }

                if (session.Currency != "THB")
                {
                    // This schema cannot store a non-THB receipt. Do not ACK this event.
                    throw new InvalidOperationException("Stripe receipt currency needs durable quarantine.");
                }

                bool alreadyPaid = payment.PaidAt != null;
                payment.PaidAt ??= now;
                if (payment.RefundedAt != null)
                {
                    return;
                }

                if (payment.Status != "pending" || !alreadyPaid)
                {
                    payment.Status = "succeeded";
                }
                if (session.AmountReceived <= 0)
                {
                    throw new InvalidOperationException("Stripe paid receipt has no positive amount.");
                }

                long expectedAmount = payment.AmountMinor;
                if (session.AmountReceived != expectedAmount ||
                    session.AmountMinor != expectedAmount || payment.Currency != session.Currency)
                {
                    // The agreement retains the expected amount; the payment records actual THB received.
                    payment.AmountMinor = session.AmountReceived;
                    if (payment.AppliedAt != null)
                    {
                        payment.Status = "pending";
                    }

                    return;
                }

                if (session.RefundedMinor != 0)
                {
                    // The payout path requires status=succeeded; retain the receipt and hold it.
                    payment.Status = "pending";
                    if (session.VerifiedFullRefund &&
                        session.RefundedMinor == session.AmountReceived)
                    {
                        payment.Status = "refunded";
                        payment.RefundedAt ??= now;
                    }

                    return;
                }

                if (payment.AppliedAt != null || alreadyPaid)
                {
                    return;
                }

                if (order.Status == "awaiting_payment" && product.Status == "reserved" &&
                    order.ReservationExpiresAt > now)
                {
                    payment.AppliedAt = now;
                    order.Status = "awaiting_shipment";
                    order.UpdatedAt = now;
                    product.Status = "sold";
                    product.UpdatedAt = now;
                }

                return;
            }

            if (payment.PaidAt != null || payment.AppliedAt != null)
            {
                return;
            }

            if (session.Status == "expired" && session.PaymentStatus == "unpaid")
            {
                payment.Status = "cancelled";
            }
            else if (session.Status == "complete" && session.PaymentStatus == "unpaid" &&
                session.ConfirmedFailure)
            {
                payment.Status = "failed";
            }
        }
    }
}
