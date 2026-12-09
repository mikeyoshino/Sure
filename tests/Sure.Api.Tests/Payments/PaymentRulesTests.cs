using Sure.Api.Contracts;
using Sure.Api.Features.Payments;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Payments
{
    public sealed class PaymentRulesTests
    {
        [Theory]
        [InlineData(long.MaxValue, 1, 0)]
        [InlineData(0, 0, 0)]
        [InlineData(-1, 1, 1)]
        public void BuyerTotal_WhenOutsideSupportedRange_Rejects(long price, long shipping, long fee)
        {
            OrderAgreement agreement = new OrderAgreement
            {
                ItemPriceMinor = price,
                ShippingFeeMinor = shipping,
                BuyerFeeMinor = fee,
                Currency = "THB"
            };

            BusinessException exception = Assert.Throws<BusinessException>(
                () => PaymentRules.BuyerTotal(agreement));

            Assert.Equal(ApiErrorCode.PaymentAmountUnsupported, exception.Code);
        }

        [Fact]
        public void Apply_WhenVerifiedAmountMismatch_DoesNotFulfill()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "pending"
            };
            Order order = new Order { Id = orderId, Status = "awaiting_payment" };
            Product product = new Product { Status = "reserved" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId,
                "card", 99, "THB", "paid", "complete", "https://checkout.stripe.com/test",
                DateTimeOffset.UtcNow.AddMinutes(40), true, 99, 0);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.NotNull(payment.PaidAt);
            Assert.Null(payment.AppliedAt);
            Assert.Equal(99, payment.AmountMinor);
            Assert.Equal("awaiting_payment", order.Status);
            Assert.Equal("reserved", product.Status);
        }

        [Fact]
        public void Apply_WhenOrderAlreadyCancelled_RecordsUnappliedReceipt()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "pending"
            };
            Order order = new Order { Id = orderId, Status = "cancelled" };
            Product product = new Product { Status = "active" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "card", 100, "THB",
                "paid", "complete", null, DateTimeOffset.UtcNow, true, 100, 0);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.NotNull(payment.PaidAt);
            Assert.Null(payment.AppliedAt);
            Assert.Equal("active", product.Status);
        }

        [Fact]
        public void Apply_WhenReceiptIsDuplicated_KeepsOriginalAppliedTime()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            DateTimeOffset firstReceipt = DateTimeOffset.UtcNow.AddHours(-2);
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "succeeded",
                PaidAt = firstReceipt,
                AppliedAt = firstReceipt
            };
            Order order = new Order { Id = orderId, Status = "awaiting_shipment" };
            Product product = new Product { Status = "sold" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "card", 100, "THB",
                "paid", "complete", null, DateTimeOffset.UtcNow, true, 100, 0);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.Equal(firstReceipt, payment.PaidAt);
            Assert.Equal(firstReceipt, payment.AppliedAt);
        }

        [Fact]
        public void Apply_WhenPartialRefundDetected_HoldsAppliedPayment()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "succeeded",
                PaidAt = DateTimeOffset.UtcNow,
                AppliedAt = DateTimeOffset.UtcNow
            };
            Order order = new Order { Id = orderId, Status = "awaiting_shipment" };
            Product product = new Product { Status = "sold" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "card", 100, "THB",
                "paid", "complete", null, DateTimeOffset.UtcNow, true, 100, 30);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.Equal("pending", payment.Status);
            Assert.Null(payment.RefundedAt);
        }

        [Fact]
        public void Apply_WhenHeldReceiptAppearsWithoutRefundInCurrentSnapshot_DoesNotReleaseHold()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            DateTimeOffset paidAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "pending",
                PaidAt = paidAt,
                AppliedAt = paidAt
            };
            Order order = new Order { Id = orderId, Status = "awaiting_shipment" };
            Product product = new Product { Status = "sold" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "card", 100, "THB",
                "paid", "complete", null, DateTimeOffset.UtcNow, true, 100, 0);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.Equal("pending", payment.Status);
            Assert.Equal(paidAt, payment.AppliedAt);
        }

        [Fact]
        public void Apply_WhenFullRefundAlreadyRecorded_DoesNotReverseRefund()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            DateTimeOffset paidAt = DateTimeOffset.UtcNow.AddHours(-1);
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "refunded",
                PaidAt = paidAt,
                AppliedAt = paidAt,
                RefundedAt = paidAt.AddMinutes(30)
            };
            Order order = new Order { Id = orderId, Status = "awaiting_shipment" };
            Product product = new Product { Status = "sold" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "card", 100, "THB",
                "paid", "complete", null, DateTimeOffset.UtcNow, true, 100, 0);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.Equal("refunded", payment.Status);
            Assert.NotNull(payment.RefundedAt);
        }

        [Fact]
        public void CheckoutExpiration_WhenRequestRetried_UsesOriginalReservationNotRetryTime()
        {
            DateTimeOffset reservation = DateTimeOffset.UtcNow.AddHours(2);
            Order order = new Order { ReservationExpiresAt = reservation };
            DateTimeOffset paymentCreatedAt = reservation.AddHours(-2);

            DateTimeOffset first = PaymentRules.CheckoutExpiration(
                order, paymentCreatedAt, paymentCreatedAt);
            DateTimeOffset second = PaymentRules.CheckoutExpiration(
                order, paymentCreatedAt, paymentCreatedAt.AddMinutes(1));

            Assert.Equal(reservation.AddMinutes(-1), first);
            Assert.Equal(first, second);
        }

        [Fact]
        public void CheckoutExpiration_WhenReservationIs24Hours_UsesPersistedPaymentCreationCap()
        {
            DateTimeOffset paymentCreatedAt = DateTimeOffset.UtcNow;
            Order order = new Order { ReservationExpiresAt = paymentCreatedAt.AddHours(24) };

            DateTimeOffset first = PaymentRules.CheckoutExpiration(
                order, paymentCreatedAt, paymentCreatedAt);
            DateTimeOffset retried = PaymentRules.CheckoutExpiration(
                order, paymentCreatedAt, paymentCreatedAt.AddMinutes(3));

            Assert.Equal(paymentCreatedAt.AddHours(23), first);
            Assert.Equal(first, retried);
        }

        [Fact]
        public void Apply_WhenProviderConfirmsAsyncFailure_ClosesAttemptWithoutFulfilling()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "promptpay",
                ProviderPaymentId = "cs_1",
                AmountMinor = 1000,
                Currency = "THB",
                Status = "pending"
            };
            Order order = new Order { Id = orderId, Status = "awaiting_payment" };
            Product product = new Product { Status = "reserved" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "promptpay",
                1000, "THB", "unpaid", "complete", null, DateTimeOffset.UtcNow,
                false, 0, 0, confirmedFailure: true);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.Equal("failed", payment.Status);
            Assert.Null(payment.PaidAt);
            Assert.Equal("awaiting_payment", order.Status);
        }

        [Theory]
        [InlineData("promptpay", 999L)]
        [InlineData("promptpay", 100000000L)]
        [InlineData("card", 999L)]
        public void ValidateMethodAmount_WhenPromptPayOutsideStripeLimits_Rejects(
            string method, long amountMinor)
        {
            BusinessException error = Assert.Throws<BusinessException>(
                () => PaymentRules.ValidateMethodAmount(method, amountMinor));

            Assert.Equal(ApiErrorCode.PaymentAmountUnsupported, error.Code);
        }

        [Fact]
        public void Apply_WhenChargeShowsRefundWithoutConfirmedRefund_HoldsButDoesNotMarkRefunded()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            DateTimeOffset paidAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "succeeded",
                PaidAt = paidAt,
                AppliedAt = paidAt
            };
            Order order = new Order { Id = orderId, Status = "awaiting_shipment" };
            Product product = new Product { Status = "sold" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "card", 100, "THB",
                "paid", "complete", null, DateTimeOffset.UtcNow, true, 100, 100);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.Equal("pending", payment.Status);
            Assert.Null(payment.RefundedAt);
        }

        [Fact]
        public void Apply_WhenFullRefundConfirmedByProvider_MarksRefunded()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            DateTimeOffset paidAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            Payment payment = new Payment
            {
                Id = paymentId,
                OrderId = orderId,
                Method = "card",
                ProviderPaymentId = "cs_1",
                AmountMinor = 100,
                Currency = "THB",
                Status = "pending",
                PaidAt = paidAt,
                AppliedAt = paidAt
            };
            Order order = new Order { Id = orderId, Status = "awaiting_shipment" };
            Product product = new Product { Status = "sold" };
            StripeSession session = new StripeSession("cs_1", paymentId, orderId, "card", 100, "THB",
                "paid", "complete", null, DateTimeOffset.UtcNow, true, 100, 100,
                verifiedFullRefund: true);

            PaymentRules.ApplyVerifiedSession(payment, order, product, session, DateTimeOffset.UtcNow);

            Assert.Equal("refunded", payment.Status);
            Assert.NotNull(payment.RefundedAt);
        }
    }
}
