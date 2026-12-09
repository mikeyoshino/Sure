using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class DealSelectionStateTests
    {
        [Fact]
        public void ValidDealThenInvalidInput_ClearsCheckoutAndStaleSelection()
        {
            DealSelectionState selection = new DealSelectionState();
            long firstRequest = selection.Invalidate();
            Assert.True(selection.TrySelect(firstRequest, "token-A", CheckoutDeal()));
            Assert.True(selection.CanCheckout);

            selection.Invalidate();

            Assert.False(selection.CanCheckout);
            Assert.Null(selection.ShareToken);
            Assert.Null(selection.Deal);
            Assert.False(selection.TrySelect(firstRequest, "token-A", CheckoutDeal()));
            Assert.False(selection.CanCheckout);
        }

        [Fact]
        public void NewValidInputAfterInvalid_ReturnsOnlyCurrentToken()
        {
            DealSelectionState selection = new DealSelectionState();
            long staleRequest = selection.Invalidate();
            long currentRequest = selection.Invalidate();

            Assert.False(selection.TrySelect(staleRequest, "token-A", CheckoutDeal()));
            Assert.True(selection.TrySelect(currentRequest, "token-B", CheckoutDeal()));
            Assert.Equal("token-B", selection.ShareToken);
        }

        [Fact]
        public void DealWithoutQuote_DoesNotEnableCheckout()
        {
            DealSelectionState selection = new DealSelectionState();
            long request = selection.Invalidate();
            DealResponse deal = CheckoutDeal();
            deal.Quote = null;
            deal.CanCheckout = false;

            Assert.True(selection.TrySelect(request, "token-A", deal));

            Assert.False(selection.CanCheckout);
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
                Quote = new QuoteResponse { Token = "signed", AvailablePaymentMethods = ["card"] }
            };
        }
    }
}
