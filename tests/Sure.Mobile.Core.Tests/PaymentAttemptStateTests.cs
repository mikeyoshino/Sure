using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class PaymentAttemptStateTests
    {
        [Theory]
        [InlineData("failed")]
        [InlineData("cancelled")]
        public void FreshOrder_WithTerminalPaymentAndPayAction_AllowsNewKey(string status)
        {
            PaymentAttemptState attempt = new PaymentAttemptState();
            Guid priorKey = attempt.BeginNew("card");

            attempt.ObserveFreshOrder(MakeOrder(status, ["pay"]));
            Guid nextKey = attempt.BeginNew("card");

            Assert.NotEqual(priorKey, nextKey);
            Assert.Equal(nextKey, attempt.Key);
        }

        [Theory]
        [InlineData("pending")]
        [InlineData("processing")]
        [InlineData(null)]
        public void FreshOrder_WhenPaymentOutcomeIsNotTerminal_RetainsExistingKey(string? status)
        {
            PaymentAttemptState attempt = new PaymentAttemptState();
            Guid priorKey = attempt.BeginNew("card");

            attempt.ObserveFreshOrder(MakeOrder(status, ["pay"]));

            Assert.Equal(priorKey, attempt.Key);
            Assert.Equal("card", attempt.Method);
            Assert.Throws<InvalidOperationException>(() =>
            {
                attempt.BeginNew("card");
            });
        }

        [Fact]
        public void TerminalPaymentWithoutNewPayPermission_DoesNotDiscardKey()
        {
            PaymentAttemptState attempt = new PaymentAttemptState();
            Guid priorKey = attempt.BeginNew("promptpay");

            attempt.ObserveFreshOrder(MakeOrder("failed", []));

            Assert.Equal(priorKey, attempt.Key);
        }

        private static OrderResponse MakeOrder(string? paymentStatus, string[] actions)
        {
            return new OrderResponse
            {
                Id = Guid.NewGuid(),
                ViewerRole = "buyer",
                AllowedActions = actions,
                Agreement = new OrderAgreementResponse
                {
                    Product = new ProductSnapshotResponse(),
                    Amounts = new AmountResponse()
                },
                Shipment = new OrderShipmentResponse(),
                Payment = paymentStatus == null ? null : new PaymentSummaryResponse
                {
                    Id = Guid.NewGuid(),
                    Status = paymentStatus
                }
            };
        }
    }
}
