using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sure.Api.Development.Fixtures
{
    public static class DevelopmentFixtureRegistration
    {
        public static IServiceCollection AddDevelopmentFixtures(
            this IServiceCollection services,
            IConfiguration configuration,
            IHostEnvironment environment)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(environment);

            services.TryAddScoped<DevelopmentFixtureSeeder>();
            if (environment.IsDevelopment() &&
                configuration.GetValue<bool>("Sure:DevelopmentFixtures:Enabled") &&
                configuration.GetValue<bool>("Sure:DevelopmentFixtures:SeedOnStartup"))
            {
                bool alreadyRegistered = false;
                foreach (ServiceDescriptor descriptor in services)
                {
                    if (descriptor.ServiceType == typeof(IHostedService) &&
                        descriptor.ImplementationType == typeof(DevelopmentFixtureStartupService))
                    {
                        alreadyRegistered = true;
                        break;
                    }
                }

                if (!alreadyRegistered)
                {
                    // Run before the web server's hosted service starts accepting requests.
                    services.Insert(0, ServiceDescriptor.Singleton<IHostedService,
                        DevelopmentFixtureStartupService>());
                }
            }

            return services;
        }
    }
}
