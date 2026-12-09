using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Products
{
    public sealed class DigitalProductRulesTests
    {
        [Fact]
        public void ValidatePublish_DigitalWithoutPayload_Rejects()
        {
            Product product = DigitalProduct();
            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidatePublish(product, Array.Empty<ProductPhoto>());
            });
            Assert.Equal(ApiErrorCode.DigitalDeliveryContentRequired, exception.Code);
        }

        [Fact]
        public void ValidatePublish_DigitalWithPayload_DoesNotRequirePhotos()
        {
            Product product = DigitalProduct();
            product.DigitalPayloadId = Guid.NewGuid();
            ProductRules.ValidatePublish(product, Array.Empty<ProductPhoto>());
        }

        [Fact]
        public void ValidateUpdate_DigitalRejectsPhysicalCondition()
        {
            Product product = DigitalProduct();
            ProductUpdateRequest request = new ProductUpdateRequest
            {
                ExpectedRevision = 1, ProductType = "digital",
                DigitalDetails = new DigitalDetailsRequest { DigitalCategory = "digital_code" },
                Title = "Digital item", Description = "A description",
                Condition = "good", HasDefects = false, DefectPhotoIds = Array.Empty<Guid>(),
                ItemPriceMinor = 10000, ShippingFeeMinor = 0
            };
            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidateUpdate(product, request, Array.Empty<ProductPhoto>(),
                    new QuoteAmountsCalculator());
            });
            Assert.Equal(ApiErrorCode.ProductConditionInvalid, exception.Code);
        }

        private static Product DigitalProduct()
        {
            return new Product
            {
                ProductType = "digital", Status = "draft", Title = "Digital item",
                Description = "A description", HasDefects = false, DigitalCategory = "digital_code",
                ShippingFeeMinor = 0, ItemPriceMinor = 10000
            };
        }
    }
}
