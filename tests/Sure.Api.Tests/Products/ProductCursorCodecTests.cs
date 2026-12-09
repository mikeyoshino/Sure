using System.Text;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class ProductCursorCodecTests
    {
        [Fact]
        public void CursorCodec_BindsPaginationToProductType()
        {
            ProductCursorCodec codec = new ProductCursorCodec(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('s', 32))));
            Guid ownerId = Guid.NewGuid();
            string cursor = codec.Encode(ownerId, null, DateTimeOffset.UtcNow,
                Guid.NewGuid(), "physical");

            Assert.Equal("physical", codec.Decode(cursor, ownerId, null, "physical").ProductType);
            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                codec.Decode(cursor, ownerId, null, "digital");
            });
            Assert.Equal(ApiErrorCode.RequestValidationFailed, exception.Code);
        }

        [Fact]
        public void Decode_WhenFilterOrOwnerChanges_RejectsCursor()
        {
            ProductCursorCodec codec = new ProductCursorCodec(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('s', 32))));
            Guid ownerId = Guid.NewGuid();
            string cursor = codec.Encode(ownerId, "draft", DateTimeOffset.UtcNow, Guid.NewGuid());

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                codec.Decode(cursor, ownerId, "active");
            });

            Assert.Equal(ApiErrorCode.RequestValidationFailed, exception.Code);
        }

        [Fact]
        public void Decode_WhenValid_PreservesStablePosition()
        {
            ProductCursorCodec codec = new ProductCursorCodec(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('s', 32))));
            Guid ownerId = Guid.NewGuid();
            Guid productId = Guid.NewGuid();
            DateTimeOffset createdAt = DateTimeOffset.UtcNow;

            ProductCursor cursor = codec.Decode(
                codec.Encode(ownerId, "draft", createdAt, productId), ownerId, "draft");

            Assert.Equal(createdAt, cursor.CreatedAt);
            Assert.Equal(productId, cursor.Id);
        }
    }
}
