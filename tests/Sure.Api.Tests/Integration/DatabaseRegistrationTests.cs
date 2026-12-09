using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sure.Api;
using Sure.Api.Development.Fixtures;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Auth.Development;
using Sure.Api.Features.Fulfillment;
using Sure.Api.Features.Payments;
using Sure.Api.Features.Products;
using Sure.Api.Features.Resolution;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Integration
{
    public sealed class DatabaseRegistrationTests
    {
        [Fact]
        public void Api_WhenDatabaseIsConfigured_RegistersPostgreSqlContext()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] =
                                "Host=localhost;Database=sure_test;Username=sure_test"
                        });
                    });
                });

            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();
            SureDbContext database = scope.ServiceProvider.GetRequiredService<SureDbContext>();

            Assert.True(database.Database.IsNpgsql());
            Assert.Contains("Database=sure_test", database.Database.GetDbConnection().ConnectionString);
        }

        [Fact]
        public void Api_WhenStarted_RegistersPaymentOperations()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] =
                                "Host=localhost;Database=sure_test;Username=sure_test",
                            ["Stripe:SecretKey"] = "sk_test_" + new string('x', 32),
                            ["Stripe:SuccessUrl"] = "https://example.invalid/success",
                            ["Stripe:CancelUrl"] = "https://example.invalid/cancel"
                        });
                    });
                });
            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();

            IPaymentService service = scope.ServiceProvider.GetRequiredService<IPaymentService>();

            Assert.NotNull(service);
        }

        [Fact]
        public void Api_WhenStarted_RegistersFulfillmentOperations()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] =
                                "Host=localhost;Database=sure_test;Username=sure_test"
                        });
                    });
                });
            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();

            IFulfillmentService service =
                scope.ServiceProvider.GetRequiredService<IFulfillmentService>();

            Assert.NotNull(service);
        }

        [Fact]
        public async Task Api_WhenStarted_RegistersStaffResolutionPolicy()
        {
            using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            using HttpClient client = factory.CreateClient();
            IAuthorizationPolicyProvider policies =
                factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();

            AuthorizationPolicy? policy =
                await policies.GetPolicyAsync(IssueResolutionRegistration.PolicyName);

            Assert.NotNull(policy);
        }

        [Fact]
        public void Api_WhenStarted_RegistersFailClosedSettlementOperations()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] =
                                "Host=localhost;Database=sure_test;Username=sure_test"
                        });
                    });
                });
            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();

            ISettlementOperations service =
                scope.ServiceProvider.GetRequiredService<ISettlementOperations>();

            Assert.NotNull(service);
            Assert.Null(scope.ServiceProvider.GetService<ISettlementPayoutProvider>());
        }

        [Fact]
        public void Api_WhenDevelopmentOtpIsExplicitlyEnabled_RegistersDurableAdapters()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                    builder.UseSetting("Sure:DevelopmentAuth:Enabled", "true");
                    builder.UseSetting("Sure:DevelopmentAuth:OtpCode", "123456");
                    builder.UseSetting("ConnectionStrings:Sure",
                        "Host=localhost;Database=sure_test;Username=sure_test");
                });
            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();

            Assert.IsType<DevelopmentAuthFlowService>(
                scope.ServiceProvider.GetRequiredService<IAuthFlowService>());
            Assert.IsType<DevelopmentMemberSessionService>(
                scope.ServiceProvider.GetRequiredService<IMemberSessionService>());
        }

        [Fact]
        public void Api_InProduction_NeverRegistersTestOtpAdapters()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                    builder.UseSetting("Sure:DevelopmentAuth:Enabled", "true");
                    builder.UseSetting("Sure:DevelopmentAuth:OtpCode", "123456");
                });
            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();

            Assert.IsType<UnavailableAuthFlowService>(
                scope.ServiceProvider.GetRequiredService<IAuthFlowService>());
            Assert.IsType<UnavailableMemberSessionService>(
                scope.ServiceProvider.GetRequiredService<IMemberSessionService>());
        }

        [Fact]
        public void Api_InDevelopment_RegistersExplicitFixtureSeeder()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                    builder.UseSetting("ConnectionStrings:Sure",
                        "Host=localhost;Database=sure_test;Username=sure_test");
                });
            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();

            Assert.NotNull(
                scope.ServiceProvider.GetRequiredService<DevelopmentFixtureSeeder>());
        }

        [Fact]
        public void Api_InProduction_DoesNotRegisterDevelopmentFixtureSeeder()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                });
            using HttpClient client = factory.CreateClient();
            using IServiceScope scope = factory.Services.CreateScope();

            Assert.Null(scope.ServiceProvider.GetService<DevelopmentFixtureSeeder>());
        }

        [PostgreSqlFact]
        public void Api_WhenPhotoCleanupIsEnabled_RegistersCleanupWorker()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseSetting("Sure:RunPhotoCleanup", "true");
                });
            using HttpClient client = factory.CreateClient();

            Assert.Single(factory.Services.GetServices<IHostedService>()
                .OfType<ProductPhotoCleanupWorker>());
        }
    }
}
