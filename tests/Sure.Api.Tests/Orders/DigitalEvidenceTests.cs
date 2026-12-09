using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Orders
{
    public sealed class DigitalEvidenceTests
    {
        [Fact]
        public void Capture_DigitalSnapshot_ContainsTypedMetadataButNoSecretOrPhotos()
        {
            Product product = new Product
            {
                ProductType = "digital", Title = "Digital game", Description = "An account",
                HasDefects = false, DigitalCategory = "game_account", GameId = Guid.NewGuid()
            };
            User seller = new User { DisplayName = "seller", SellerStatus = "verified" };
            string snapshot = OrderEvidenceCodec.Capture(
                product, seller, Array.Empty<ProductPhoto>(), "Example game");
            Assert.DoesNotContain("ciphertext", snapshot, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("wrappedDek", snapshot, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("digital", OrderEvidenceCodec.Read(snapshot,
                new UnavailableProductPhotoReader()).ProductType);
            Assert.Contains("Example game", snapshot);
        }
    }
}
