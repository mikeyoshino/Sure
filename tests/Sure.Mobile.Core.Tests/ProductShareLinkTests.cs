using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class ProductShareLinkTests
    {
        [Fact]
        public void TryCreate_PreservesExactOpaqueShareUrlForNativeCopyAndShare()
        {
            string url = "https://localhost:7285/deals/opaque_abc-123";

            bool valid = ProductShareLink.TryCreate(url, out ProductShareLink? link);

            Assert.True(valid);
            Assert.Equal(url, link?.Url);
        }

        [Theory]
        [InlineData("http://localhost:7285/deals/token")]
        [InlineData("https://localhost:7285/orders/token")]
        [InlineData("https://localhost:7285/deals/../orders/123")]
        [InlineData("https://localhost:7285/deals/token?buyer=pii")]
        [InlineData("https://localhost:7285@evil.example/deals/token")]
        public void TryCreate_RefusesNonDealOrUnsafeLink(string url)
        {
            Assert.False(ProductShareLink.TryCreate(url, out ProductShareLink? link));
            Assert.Null(link);
        }
    }
}
