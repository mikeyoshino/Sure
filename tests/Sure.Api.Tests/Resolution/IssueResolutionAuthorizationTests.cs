using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sure.Api.Features.Resolution;

namespace Sure.Api.Tests.Resolution
{
    public sealed class IssueResolutionAuthorizationTests
    {
        [Fact]
        public async Task ResolveOrderIssues_WhenNoStaffProviderConfigured_RejectsAuthenticatedMember()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
            services.AddIssueResolutionFeature();
            await using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();
            DefaultHttpContext http = CreateContext(scope.ServiceProvider);
            http.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "staff-42"),
                new Claim(ClaimTypes.Role, "staff")
            }, CookieAuthenticationDefaults.AuthenticationScheme));

            AuthorizationResult result = await scope.ServiceProvider
                .GetRequiredService<IAuthorizationService>()
                .AuthorizeAsync(http.User, http, IssueResolutionRegistration.PolicyName);

            Assert.False(result.Succeeded);
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IStaffIssueResolutionIdentity>()
                .GetActorIdAsync(http, CancellationToken.None));
        }

        [Fact]
        public async Task ResolveOrderIssues_WhenStaffSchemeIsTrusted_AcceptsVerifiedActor()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie()
                .AddScheme<AuthenticationSchemeOptions, TestStaffHandler>(
                    "TrustedStaff", options => { });
            services.AddIssueResolutionFeature("TrustedStaff");
            services.AddScoped<ITrustedIssueResolutionStaffProvider, TestStaffProvider>();
            await using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();
            DefaultHttpContext http = CreateContext(scope.ServiceProvider);

            string? actor = await scope.ServiceProvider.GetRequiredService<IStaffIssueResolutionIdentity>()
                .GetActorIdAsync(http, CancellationToken.None);
            AuthorizationResult result = await scope.ServiceProvider
                .GetRequiredService<IAuthorizationService>()
                .AuthorizeAsync(http.User, http, IssueResolutionRegistration.PolicyName);

            Assert.Equal("staff-42", actor);
            Assert.True(result.Succeeded);
        }

        [Fact]
        public void AddIssueResolutionFeature_WhenStaffSchemeIsCookie_RejectsConfiguration()
        {
            ServiceCollection services = new ServiceCollection();

            Assert.Throws<ArgumentException>(() =>
                services.AddIssueResolutionFeature(CookieAuthenticationDefaults.AuthenticationScheme));
        }

        [Fact]
        public async Task ResolveOrderIssues_WhenStaffPolicySchemeForwardsAuthentication_DeniesActor()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestStaffHandler>(
                    "TrustedStaff", options => { })
                .AddPolicyScheme("ForwardedStaff", null, options =>
                {
                    options.ForwardDefault = "TrustedStaff";
                });
            services.AddIssueResolutionFeature("ForwardedStaff");
            services.AddScoped<ITrustedIssueResolutionStaffProvider, TestStaffProvider>();
            await using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();
            DefaultHttpContext http = CreateContext(scope.ServiceProvider);

            string? actor = await scope.ServiceProvider.GetRequiredService<IStaffIssueResolutionIdentity>()
                .GetActorIdAsync(http, CancellationToken.None);

            Assert.Null(actor);
        }

        private static DefaultHttpContext CreateContext(IServiceProvider provider)
        {
            return new DefaultHttpContext { RequestServices = provider };
        }

        private sealed class TestStaffProvider : ITrustedIssueResolutionStaffProvider
        {
            public Task<string?> GetActorIdAsync(
                ClaimsPrincipal staffPrincipal, CancellationToken cancellationToken)
            {
                if (staffPrincipal.HasClaim("verified_staff_actor", "staff-42"))
                {
                    return Task.FromResult<string?>("staff-42");
                }

                return Task.FromResult<string?>(null);
            }
        }

        private sealed class TestStaffHandler : AuthenticationHandler<AuthenticationSchemeOptions>
        {
            public TestStaffHandler(
                IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
                UrlEncoder encoder)
                : base(options, logger, encoder)
            {
            }

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                ClaimsPrincipal staff = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim("verified_staff_actor", "staff-42") }, Scheme.Name));
                return Task.FromResult(AuthenticateResult.Success(
                    new AuthenticationTicket(staff, Scheme.Name)));
            }
        }
    }
}
