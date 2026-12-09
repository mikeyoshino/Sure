using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class HomeSalesPresentationTests
    {
        [Fact]
        public void ForProducts_WhenNoActiveProducts_ShowsOnlyEmptySellerState()
        {
            ProductListResponse products = new ProductListResponse
            {
                Items = [],
                NextCursor = null
            };

            HomeSalesState state = HomeSalesPresentation.ForProducts(true, products);

            Assert.Equal(HomeSalesState.Empty, state);
        }

        [Fact]
        public void ForProducts_WhenActiveProductExists_KeepsSellerPreview()
        {
            ProductListResponse products = new ProductListResponse
            {
                Items = [new ProductListItemResponse { Id = Guid.NewGuid(), Status = "active" }],
                NextCursor = null
            };

            HomeSalesState state = HomeSalesPresentation.ForProducts(true, products);

            Assert.Equal(HomeSalesState.Active, state);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void ForProducts_WhenRequestFailsOrDataMissing_DoesNotClaimSellerIsEmpty(
            bool success, bool hasData)
        {
            ProductListResponse? products = hasData
                ? new ProductListResponse { Items = [], NextCursor = null }
                : null;

            HomeSalesState state = HomeSalesPresentation.ForProducts(success, products);

            Assert.Equal(HomeSalesState.Unavailable, state);
        }
    }
}
