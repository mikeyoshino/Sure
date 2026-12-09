using Microsoft.Extensions.DependencyInjection;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class ProductRegistrationTests
    {
        [Fact]
        public void AddProductDealFeatures_WithoutStorageAdapter_FailsClosedForExistingPhoto()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddProductDealFeatures();
            using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();
            IProductPhotoReader reader =
                scope.ServiceProvider.GetRequiredService<IProductPhotoReader>();

            Assert.Throws<InvalidOperationException>(() =>
            {
                reader.GetReadUrl("original-immutable-key");
            });
        }
    }
}
