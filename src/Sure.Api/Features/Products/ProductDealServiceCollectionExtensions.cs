using Microsoft.Extensions.DependencyInjection.Extensions;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Members;

namespace Sure.Api.Features.Products
{
    public static class ProductDealServiceCollectionExtensions
    {
        public static IServiceCollection AddProductDealFeatures(
            this IServiceCollection services, bool runPhotoCleanup = false)
        {
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.TryAddSingleton<QuoteAmountsCalculator>();
            services.TryAddSingleton<SellerReadinessEvaluator>();
            services.TryAddSingleton<IDigitalKeyWrapper, UnavailableDigitalKeyWrapper>();
            services.AddScoped<DigitalTradingGate>();
            services.AddScoped<DigitalPayloadProtector>();
            services.AddSingleton<IQuoteValidationService, QuoteValidationService>();
            services.TryAddScoped<IProductPhotoStorage>(provider =>
            {
                string? root = provider.GetService<IConfiguration>()?["Sure:PhotoStorageRoot"];
                IHostEnvironment? environment = provider.GetService<IHostEnvironment>();
                if (string.IsNullOrWhiteSpace(root) ||
                    environment == null || !environment.IsDevelopment())
                {
                    return new UnavailableProductPhotoReader();
                }

                return new FileSystemProductPhotoStorage(root);
            });
            services.TryAddScoped<IProductPhotoReader>(provider =>
            {
                return provider.GetRequiredService<IProductPhotoStorage>();
            });
            services.AddScoped<PhotoOrphanReconciler>();
            if (runPhotoCleanup)
            {
                services.AddHostedService<ProductPhotoCleanupWorker>();
            }

            services.AddScoped<ProductService>();
            services.AddScoped<IProductService>(provider =>
            {
                return provider.GetRequiredService<ProductService>();
            });
            services.AddScoped<IDealService, DealService>();
            return services;
        }
    }
}
