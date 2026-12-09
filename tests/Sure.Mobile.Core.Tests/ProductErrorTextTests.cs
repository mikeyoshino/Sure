using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class ProductErrorTextTests
    {
        [Theory]
        [InlineData(3004, "ชื่อ")]
        [InlineData(3009, "คำอธิบายตำหนิ")]
        [InlineData(3011, "รูปสินค้า")]
        [InlineData(3016, "รูปตำหนิ")]
        public void Get_WhenPublishValidationFails_GuidesSellerToMissingData(int code, string requiredHint)
        {
            string text = ProductErrorText.Get(code)!;

            Assert.Contains(requiredHint, text);
            Assert.DoesNotContain("ตรวจสอบข้อมูล/สถานะ", text);
        }

        [Fact]
        public void Get_WhenCodeIsUnrelated_DoesNotConcealNumericError()
        {
            Assert.Null(ProductErrorText.Get(9000));
        }
    }
}
