using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sure.Api.Features.Fulfillment
{
    public static class FulfillmentServiceCollectionExtensions
    {
        public static IServiceCollection AddFulfillmentFeature(
            this IServiceCollection services, bool runInspectionWorker = false)
        {
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.AddScoped<IFulfillmentService, FulfillmentService>();
            services.AddScoped<IInspectionExpiryService, InspectionExpiryService>();
            if (runInspectionWorker)
            {
                services.AddHostedService<InspectionExpiryWorker>();
            }

            return services;
        }
    }
}
