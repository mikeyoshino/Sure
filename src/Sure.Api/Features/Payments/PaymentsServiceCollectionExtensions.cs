using Microsoft.Extensions.DependencyInjection.Extensions;
using Sure.Api.Features.Members;

namespace Sure.Api.Features.Payments
{
    public static class PaymentsServiceCollectionExtensions
    {
        public static IServiceCollection AddSurePayments(
            this IServiceCollection services, IConfiguration configuration)
        {
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.TryAddScoped<SellerReadinessEvaluator>();
            services.AddHttpClient("SureStripe");
            services.AddScoped<IStripeGateway>(provider =>
            {
                IHttpClientFactory clients = provider.GetRequiredService<IHttpClientFactory>();
                return new StripeGateway(clients.CreateClient("SureStripe"),
                    configuration["Stripe:SecretKey"] ?? string.Empty,
                    configuration.GetValue<bool>("Stripe:LiveMode"),
                    configuration["Stripe:SuccessUrl"] ?? string.Empty,
                    configuration["Stripe:CancelUrl"] ?? string.Empty);
            });
            services.AddSingleton(provider =>
            {
                return new StripeWebhookVerifier(
                    configuration["Stripe:WebhookSecret"] ?? string.Empty,
                    configuration.GetValue<bool>("Stripe:LiveMode"),
                    provider.GetRequiredService<TimeProvider>());
            });
            services.AddScoped<IPaymentService, PaymentService>();
            services.AddScoped<IStripeWebhookService, StripeWebhookService>();
            return services;
        }
    }
}
