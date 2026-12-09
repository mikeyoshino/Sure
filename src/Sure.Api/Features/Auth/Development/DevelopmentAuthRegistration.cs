using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sure.Api.Features.Auth;
using Sure.Api.Persistence.Development;

namespace Sure.Api.Features.Auth.Development
{
    public static class DevelopmentAuthRegistration
    {
        public static IServiceCollection AddDevelopmentAuth(
            this IServiceCollection services,
            IConfiguration configuration,
            IHostEnvironment environment)
        {
            if (!configuration.GetValue<bool>("Sure:DevelopmentAuth:Enabled") ||
                (environment.EnvironmentName != Environments.Development &&
                 environment.EnvironmentName != "Testing"))
            {
                return services;
            }

            DevelopmentAuthOptions settings = DevelopmentAuthOptions.FromConfiguration(configuration);
            services.AddSingleton(settings);
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.AddHttpContextAccessor();
            services.AddDbContext<DevelopmentAuthDbContext>(options =>
            {
                string connectionString = configuration.GetConnectionString("Sure")
                    ?? throw new InvalidOperationException("ConnectionStrings:Sure is required.");
                options.UseNpgsql(connectionString,
                    database => database.MigrationsHistoryTable(
                        "__EFMigrationsHistory", "sure_dev"));
            });
            services.AddScoped<IAuthFlowService, DevelopmentAuthFlowService>();
            services.AddScoped<IMemberSessionService, DevelopmentMemberSessionService>();
            return services;
        }
    }

    public sealed class DevelopmentAuthOptions
    {
        public string OtpCode { get; }
        public IReadOnlySet<string> TestAccounts { get; }
        public string TermsVersion { get; }
        public string PrivacyVersion { get; }

        private DevelopmentAuthOptions(string code, HashSet<string> phones,
            string termsVersion, string privacyVersion)
        {
            OtpCode = code;
            TestAccounts = phones;
            TermsVersion = termsVersion;
            PrivacyVersion = privacyVersion;
        }

        public static DevelopmentAuthOptions FromConfiguration(IConfiguration configuration)
        {
            string? code = configuration["Sure:DevelopmentAuth:OtpCode"];
            string[] phones = configuration.GetSection("Sure:DevelopmentAuth:TestAccounts")
                .Get<string[]>() ?? Array.Empty<string>();
            string? terms = configuration["Sure:Policies:Terms:Version"];
            string? privacy = configuration["Sure:Policies:Privacy:Version"];
            if (code == null || code.Length != 6 || !code.All(char.IsAsciiDigit) ||
                phones.Length == 0 || string.IsNullOrWhiteSpace(terms) ||
                string.IsNullOrWhiteSpace(privacy))
            {
                throw new InvalidOperationException("Development authentication configuration is incomplete.");
            }

            HashSet<string> allowed = new HashSet<string>(StringComparer.Ordinal);
            foreach (string phone in phones)
            {
                if (!DevelopmentAuthFlowService.IsNormalizedPhone(phone))
                {
                    throw new InvalidOperationException("Development authentication test account is invalid.");
                }
                allowed.Add(phone);
            }
            return new DevelopmentAuthOptions(code, allowed, terms, privacy);
        }
    }
}
