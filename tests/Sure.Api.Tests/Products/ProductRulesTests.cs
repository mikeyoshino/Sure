using Sure.Api.Contracts;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Products
{
    public sealed class ProductRulesTests
    {
        [Fact]
        public void ValidatePublish_WhenNoPhotos_RejectsWithoutChangingDraft()
        {
            Product product = CompleteProduct();

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidatePublish(product, Array.Empty<ProductPhoto>());
            });

            Assert.Equal(ApiErrorCode.ProductPhotoRequired, exception.Code);
            Assert.Equal("draft", product.Status);
        }

        [Fact]
        public void ValidatePublish_WhenDefectPhotoMissing_Rejects()
        {
            Product product = CompleteProduct();
            product.HasDefects = true;
            product.DefectsDescription = "Scratch";

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidatePublish(product, new[] { new ProductPhoto() });
            });

            Assert.Equal(ApiErrorCode.ProductDefectPhotoRequired, exception.Code);
        }

        [Fact]
        public void ValidatePublish_WhenComplete_AllowsDraft()
        {
            ProductRules.ValidatePublish(CompleteProduct(), new[] { new ProductPhoto() });
        }

        [Fact]
        public void ValidatePublish_WhenDefectDescriptionMissing_Rejects()
        {
            Product product = CompleteProduct();
            product.HasDefects = true;

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidatePublish(product, new[]
                {
                    new ProductPhoto { IsDefect = true }
                });
            });

            Assert.Equal(ApiErrorCode.ProductDefectsInvalid, exception.Code);
        }

        [Fact]
        public void ValidatePublish_WhenMoreThanSixPhotos_Rejects()
        {
            Product product = CompleteProduct();
            ProductPhoto[] photos = Enumerable.Range(0, 7)
                .Select(index => new ProductPhoto()).ToArray();

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidatePublish(product, photos);
            });

            Assert.Equal(ApiErrorCode.ProductPhotoLimitExceeded, exception.Code);
        }

        [Fact]
        public void ValidateEditable_WhenRevisionChanged_RejectsStaleWrite()
        {
            Product product = CompleteProduct();
            product.Revision = 3;

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidateEditable(product, 2, false);
            });

            Assert.Equal(ApiErrorCode.ProductRevisionConflict, exception.Code);
        }

        [Fact]
        public void ValidateUpdate_WhenDefectIdsAreDuplicated_RejectsInvalidRequest()
        {
            Product product = CompleteProduct();
            Guid photoId = Guid.NewGuid();
            ProductUpdateRequest request = new ProductUpdateRequest
            {
                ExpectedRevision = 1,
                Title = "Camera",
                Description = "A used camera",
                Condition = "good",
                HasDefects = true,
                DefectsDescription = "Scratch",
                DefectPhotoIds = new[] { photoId, photoId },
                ItemPriceMinor = 10000,
                ShippingFeeMinor = 0
            };

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                ProductRules.ValidateUpdate(product, request, new[]
                {
                    new ProductPhoto { Id = photoId }
                }, new Sure.Api.Features.Deals.QuoteAmountsCalculator());
            });

            Assert.Equal(ApiErrorCode.RequestValidationFailed, exception.Code);
        }

        private static Product CompleteProduct()
        {
            return new Product
            {
                Status = "draft",
                Title = "Camera",
                Description = "A used camera",
                Condition = "good",
                HasDefects = false,
                ItemPriceMinor = 10000,
                ShippingFeeMinor = 0,
                InspectionHours = 24
            };
        }
    }
}
