using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Auth.Development;

namespace Sure.Api.Tests.Auth.Development
{
    public sealed class DevelopmentAuthRegistrationTests
    {
        [Theory]
        [InlineData("Production", true, false)]
        [InlineData("Staging", true, false)]
        [InlineData("Development", false, false)]
        [InlineData("Testing", true, true)]
        [InlineData("Development", true, true)]
        public void AddDevelopmentAuth_EnablesOnlyExplicitNonProductionEnvironments(
            string environmentName, bool enabled, bool expected)
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:DevelopmentAuth:Enabled"] = enabled.ToString(),
                    ["Sure:DevelopmentAuth:OtpCode"] = "654321",
                    ["Sure:DevelopmentAuth:TestAccounts:0"] = "+66900000001",
                    ["Sure:DevelopmentAuth:TestAccounts:1"] = "+66900000002",
                    ["Sure:DevelopmentAuth:TestAccounts:2"] = "+66900000003",
                    ["ConnectionStrings:Sure"] = "Host=localhost;Database=sure_test",
                    ["Sure:Policies:Terms:Version"] = "dev-v1",
                    ["Sure:Policies:Privacy:Version"] = "dev-v1"
                }).Build();
            ServiceCollection services = new ServiceCollection();
            services.AddScoped<IAuthFlowService, UnavailableAuthFlowService>();
            services.AddScoped<IMemberSessionService, UnavailableMemberSessionService>();

            services.AddDevelopmentAuth(configuration, new TestEnvironment(environmentName));

            Type? flow = services.Last(item => item.ServiceType == typeof(IAuthFlowService))
                .ImplementationType;
            Type? sessions = services.Last(item =>
                item.ServiceType == typeof(IMemberSessionService)).ImplementationType;
            if (expected)
            {
                Assert.Equal(typeof(DevelopmentAuthFlowService), flow);
                Assert.Equal(typeof(DevelopmentMemberSessionService), sessions);
            }
            else
            {
                Assert.Equal(typeof(UnavailableAuthFlowService), flow);
                Assert.Equal(typeof(UnavailableMemberSessionService), sessions);
            }
        }

        private sealed class TestEnvironment : IHostEnvironment
        {
            public string EnvironmentName { get; set; }
            public string ApplicationName { get; set; } = "Sure.Api.Tests";
            public string ContentRootPath { get; set; } = "";
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

            public TestEnvironment(string environmentName)
            {
                EnvironmentName = environmentName;
            }
        }
    }
}
