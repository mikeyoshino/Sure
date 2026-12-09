using Sure.Api.Contracts;
using Sure.Api.Features.Orders;

namespace Sure.Api.Tests.Orders
{
    public sealed class DigitalOrderCursorTests
    {
        [Fact]
        public void Decode_WhenChangingProductTypeOrDeliveryFilter_RejectsCursor()
        {
            OrderCursorCodec codec = new OrderCursorCodec(
                Convert.ToBase64String(new byte[32]));
            Guid memberId = Guid.NewGuid();
            string cursor = codec.Encode(memberId, "buyer", null,
                DateTimeOffset.UtcNow, Guid.NewGuid(), "digital", "ready");
            Assert.Equal(ApiErrorCode.RequestValidationFailed,
                Assert.Throws<BusinessException>(() =>
                    codec.Decode(cursor, memberId, "buyer", null, "physical", null)).Code);
            Assert.Equal(ApiErrorCode.RequestValidationFailed,
                Assert.Throws<BusinessException>(() =>
                    codec.Decode(cursor, memberId, "buyer", null, "digital", null)).Code);
            Assert.Equal("ready", codec.Decode(
                cursor, memberId, "buyer", null, "digital", "ready").DeliveryStatus);
        }
    }
}
