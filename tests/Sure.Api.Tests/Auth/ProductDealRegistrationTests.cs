using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Auth
{
    public sealed class ProductDealRegistrationTests
    {
        [Fact]
        public void Program_RegistersProductDealServicesWithoutInventingPhotoStorage()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] = "Host=localhost;Database=sure_test"
                        });
                    });
                });
            using IServiceScope scope = factory.Services.CreateScope();

            Assert.IsType<ProductService>(
                scope.ServiceProvider.GetRequiredService<IProductService>());
            Assert.IsType<DealService>(
                scope.ServiceProvider.GetRequiredService<IDealService>());
            Assert.IsType<QuoteValidationService>(
                scope.ServiceProvider.GetRequiredService<IQuoteValidationService>());
            IProductPhotoReader reader =
                scope.ServiceProvider.GetRequiredService<IProductPhotoReader>();
            Assert.IsType<UnavailableProductPhotoReader>(reader);
            Assert.Throws<InvalidOperationException>(() =>
            {
                reader.GetReadUrl("immutable-key");
            });
        }

        [Fact]
        public void Program_RegistersOrderServiceAlongsideProductDependencies()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] = "Host=localhost;Database=sure_test"
                        });
                    });
                });
            using IServiceScope scope = factory.Services.CreateScope();

            Assert.IsType<OrderService>(
                scope.ServiceProvider.GetRequiredService<IOrderService>());
        }
    }
}
