using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Members;

namespace Sure.Api.Tests.Auth
{
    public sealed class MemberCookiePipelineTests
    {
        [Fact]
        public async Task Me_WithoutSignedCookie_ReturnsAuthenticationRequiredEnvelope()
        {
            await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/me");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.AuthenticationRequired, document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Me_WithSignedMemberUuidCookie_ReturnsOwnerOnlyProfile()
        {
            Guid id = Guid.NewGuid();
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddControllers().AddApplicationPart(typeof(TestCookieIssuerController).Assembly);
                        services.AddScoped<IMemberReadService>(provider =>
                        {
                            return new CookieMemberReader(id);
                        });
                        services.AddScoped<IMemberSessionService, AcceptingTestSessionService>();
                    });
                });
            using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using HttpResponseMessage issued = await client.GetAsync($"/api/v1/test-cookie/{id}");
            Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
            string cookie = Assert.Single(issued.Headers.GetValues("Set-Cookie")).Split(';')[0];

            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            request.Headers.Add("Cookie", cookie);
            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(id.ToString(),
                document.RootElement.GetProperty("data").GetProperty("id").GetString());
            Assert.False(document.RootElement.GetProperty("data")
                .TryGetProperty("accountReference", out _));
        }

        [Fact]
        public async Task Me_WhenDurableSessionStoreIsMissing_RejectsSignedCookie()
        {
            Guid id = Guid.NewGuid();
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddControllers().AddApplicationPart(typeof(TestCookieIssuerController).Assembly);
                        services.AddScoped<IMemberReadService>(provider =>
                        {
                            return new CookieMemberReader(id);
                        });
                    });
                });
            using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using HttpResponseMessage issued = await client.GetAsync($"/api/v1/test-cookie/{id}");
            string cookie = Assert.Single(issued.Headers.GetValues("Set-Cookie")).Split(';')[0];
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            request.Headers.Add("Cookie", cookie);

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Me_WhenSessionWasRevoked_RejectsPreviouslySignedCookie()
        {
            Guid id = Guid.NewGuid();
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddControllers().AddApplicationPart(typeof(TestCookieIssuerController).Assembly);
                        services.AddScoped<IMemberSessionService, RevokedTestSessionService>();
                        services.AddScoped<IMemberReadService>(provider =>
                        {
                            return new CookieMemberReader(id);
                        });
                    });
                });
            using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using HttpResponseMessage issued = await client.GetAsync($"/api/v1/test-cookie/{id}");
            string cookie = Assert.Single(issued.Headers.GetValues("Set-Cookie")).Split(';')[0];
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            request.Headers.Add("Cookie", cookie);

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.AuthenticationRequired,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Logout_AfterIdentityChanges_RejectsPreviousAnonymousCsrfToken()
        {
            Guid id = Guid.NewGuid();
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddControllers().AddApplicationPart(typeof(TestCookieIssuerController).Assembly);
                        services.AddScoped<IMemberSessionService, AcceptingTestSessionService>();
                    });
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:Policies:Terms:Version"] = "v1",
                            ["Sure:Policies:Terms:Url"] = "https://example.org/terms/v1",
                            ["Sure:Policies:Privacy:Version"] = "v1",
                            ["Sure:Policies:Privacy:Url"] = "https://example.org/privacy/v1",
                            ["Sure:Policies:DealTerms:Version"] = "v1",
                            ["Sure:Policies:DealTerms:Url"] = "https://example.org/deals/v1"
                        });
                    });
                });
            using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            string csrfToken = document.RootElement.GetProperty("data")
                .GetProperty("csrfToken").GetString()!;
            string antiforgeryCookie = Assert.Single(bootstrap.Headers.GetValues("Set-Cookie"))
                .Split(';')[0];
            using HttpResponseMessage issued = await client.GetAsync($"/api/v1/test-cookie/{id}");
            string sessionCookie = Assert.Single(issued.Headers.GetValues("Set-Cookie"))
                .Split(';')[0];

            using HttpRequestMessage request = new HttpRequestMessage(
                HttpMethod.Post, "/api/v1/auth/logout");
            request.Headers.Add("Cookie", $"{sessionCookie}; {antiforgeryCookie}");
            request.Headers.Add("X-CSRF-Token", csrfToken);
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using JsonDocument failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.CsrfValidationFailed,
                failure.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Logout_WithoutDurableRevocation_DoesNotClaimSessionWasRevoked()
        {
            Guid id = Guid.NewGuid();
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddControllers().AddApplicationPart(typeof(TestCookieIssuerController).Assembly);
                        services.AddScoped<IMemberSessionService, AcceptingTestSessionService>();
                    });
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:Policies:Terms:Version"] = "v1",
                            ["Sure:Policies:Terms:Url"] = "https://example.org/terms/v1",
                            ["Sure:Policies:Privacy:Version"] = "v1",
                            ["Sure:Policies:Privacy:Url"] = "https://example.org/privacy/v1",
                            ["Sure:Policies:DealTerms:Version"] = "v1",
                            ["Sure:Policies:DealTerms:Url"] = "https://example.org/deals/v1"
                        });
                    });
                });
            using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using HttpResponseMessage issued = await client.GetAsync($"/api/v1/test-cookie/{id}");
            string sessionCookie = Assert.Single(issued.Headers.GetValues("Set-Cookie")).Split(';')[0];
            using HttpRequestMessage bootstrapRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/bootstrap");
            bootstrapRequest.Headers.Add("Cookie", sessionCookie);
            using HttpResponseMessage bootstrap = await client.SendAsync(bootstrapRequest);
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            string csrfToken = document.RootElement.GetProperty("data").GetProperty("csrfToken").GetString()!;
            string antiforgeryCookie = Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0];
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
            request.Headers.Add("Cookie", $"{sessionCookie}; {antiforgeryCookie}");
            request.Headers.Add("X-CSRF-Token", csrfToken);
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                failure.RootElement.GetProperty("code").GetInt32());
        }

        private sealed class CookieMemberReader : IMemberReadService
        {
            private readonly Guid _id;

            public CookieMemberReader(Guid id)
            {
                _id = id;
            }

            public Task<MemberResponse> GetMemberAsync(Guid memberId, CancellationToken cancellationToken)
            {
                if (memberId != _id)
                {
                    throw new BusinessException(ApiErrorCode.AuthenticationRequired);
                }

                return Task.FromResult(new MemberResponse(
                    _id, "Seller", "+66812345678", DateTimeOffset.UtcNow, "active",
                    "not_started",
                    new SellerReadinessResponse(false,
                        new[] { (int)ApiErrorCode.SellerVerificationRequired }),
                    null));
            }

            public Task<DashboardResponse> GetDashboardAsync(
                Guid memberId, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }
        }

        private sealed class AcceptingTestSessionService : IMemberSessionService
        {
            public Task<bool> ValidateAsync(
                Guid memberId, string sessionId, CancellationToken cancellationToken)
            {
                return Task.FromResult(true);
            }

            public Task SignInAsync(
                HttpContext context, Guid memberId, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }

            public Task RevokeAsync(
                HttpContext context, CancellationToken cancellationToken)
            {
                throw new InvalidOperationException("No durable revocation available.");
            }
        }

        private sealed class RevokedTestSessionService : IMemberSessionService
        {
            public Task<bool> ValidateAsync(
                Guid memberId, string sessionId, CancellationToken cancellationToken)
            {
                return Task.FromResult(false);
            }

            public Task SignInAsync(
                HttpContext context, Guid memberId, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }

            public Task RevokeAsync(
                HttpContext context, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }
        }
    }

    [ApiController]
    [Route("api/v1/test-cookie")]
    public sealed class TestCookieIssuerController : ControllerBase
    {
        [HttpGet("{memberId:guid}")]
        public async Task<IActionResult> IssueAsync(Guid memberId)
        {
            ClaimsIdentity identity = new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, memberId.ToString()),
                    new Claim(ClaimTypes.Sid, Guid.NewGuid().ToString())
                },
                CookieAuthenticationDefaults.AuthenticationScheme);
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity));
            return Ok();
        }
    }
}
