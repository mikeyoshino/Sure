using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class CheckoutSubmissionTests
    {
        [Fact]
        public void SignedQuoteWithPhoneClockAfterExpiration_IsStillSentForServerDecision()
        {
            DealResponse deal = CheckoutDeal();
            deal.Quote!.ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1);

            Assert.True(CheckoutSubmission.CanAttempt(deal));
        }

        [Theory]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        public void MissingServerEligibilityQuoteOrMethod_IsNotSubmittable(
            bool canCheckout, bool hasQuote, bool hasMethod)
        {
            DealResponse deal = CheckoutDeal();
            deal.CanCheckout = canCheckout;
            if (!hasQuote)
            {
                deal.Quote = null;
            }
            else if (!hasMethod)
            {
                deal.Quote!.AvailablePaymentMethods = [];
            }

            Assert.False(CheckoutSubmission.CanAttempt(deal));
        }

        private static DealResponse CheckoutDeal()
        {
            return new DealResponse
            {
                ProductId = Guid.NewGuid(),
                Revision = 1,
                Status = "active",
                Product = new ProductSnapshotResponse(),
                Amounts = new AmountResponse { Currency = "THB" },
                CanCheckout = true,
                Quote = new QuoteResponse
                {
                    Token = "signed",
                    AvailablePaymentMethods = ["card"]
                }
            };
        }
    }
}
