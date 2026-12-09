using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sure.Api;
using Sure.Api.Contracts;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Resolution;

namespace Sure.Api.Tests.Resolution
{
    public sealed class IssueResolutionPipelineTests
    {
        [Fact]
        public async Task Post_WhenStaffCredentialMissing_DeniesWithoutInvokingService()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateClient(factory);
            (string csrf, string cookie) = await GetCsrfAsync(client);
            using HttpRequestMessage request = PostRequest(csrf, cookie, """{"resolution":"release_seller"}""");

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.Unauthorized,
                ApiErrorCode.AuthenticationRequired);
            Assert.Equal(0, factory.Services.GetRequiredService<PipelineSpy>().Calls);
        }

        [Fact]
        public async Task Post_WhenStaffCredentialValidButResolutionMissing_Returns400()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateClient(factory);
            (string csrf, string cookie) = await GetCsrfAsync(client);
            using HttpRequestMessage request = PostRequest(csrf, cookie, "{}");
            request.Headers.Add("X-Test-Staff-Authorization", "credential");

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.BadRequest,
                ApiErrorCode.RequestValidationFailed);
            Assert.Equal(0, factory.Services.GetRequiredService<PipelineSpy>().Calls);
        }

        [Fact]
        public async Task Post_WhenStaffCredentialValidButResolutionUnknown_Returns422()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateClient(factory);
            (string csrf, string cookie) = await GetCsrfAsync(client);
            using HttpRequestMessage request = PostRequest(csrf, cookie, """{"resolution":"other"}""");
            request.Headers.Add("X-Test-Staff-Authorization", "credential");

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.UnprocessableEntity,
                ApiErrorCode.OrderIssueResolutionInvalid);
        }

        [Fact]
        public async Task Post_WhenStaffCredentialValidAndIssueMissing_Returns7005()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateClient(factory);
            (string csrf, string cookie) = await GetCsrfAsync(client);
            using HttpRequestMessage request = PostRequest(
                csrf, cookie, """{"resolution":"refund_buyer"}""");
            request.Headers.Add("X-Test-Staff-Authorization", "credential");

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.NotFound,
                ApiErrorCode.OrderIssueNotFound);
            Assert.Equal(1, factory.Services.GetRequiredService<PipelineSpy>().Calls);
        }

        [Fact]
        public async Task Post_WhenClientOmitsCorrelationId_AuditReceivesResponseCorrelationId()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateClient(factory);
            (string csrf, string cookie) = await GetCsrfAsync(client);
            using HttpRequestMessage request = PostRequest(
                csrf, cookie, """{"resolution":"refund_buyer"}""");
            request.Headers.Add("X-Test-Staff-Authorization", "credential");

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.NotFound,
                ApiErrorCode.OrderIssueNotFound);
            Guid correlation = factory.Services.GetRequiredService<PipelineSpy>().CorrelationId;
            Assert.NotEqual(Guid.Empty, correlation);
            Assert.Equal(correlation.ToString("D"),
                Assert.Single(response.Headers.GetValues("X-Correlation-Id")));
        }

        [Fact]
        public async Task Post_WhenCsrfTokenMissing_Returns403BeforeStaffPolicy()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateClient(factory);
            using HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/v1/internal/orders/{Guid.NewGuid():D}/issue-resolution",
                new { resolution = "release_seller" });

            await AssertFailureAsync(response, HttpStatusCode.Forbidden,
                ApiErrorCode.CsrfValidationFailed);
        }

        private static WebApplicationFactory<Program> CreateFactory()
        {
            WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            return factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:Sure",
                    "Host=127.0.0.1;Database=unused;Username=unused;Password=unused");
                builder.UseSetting("Sure:Policies:Terms:Version", "v1");
                builder.UseSetting("Sure:Policies:Terms:Url", "https://terms.example/v1");
                builder.UseSetting("Sure:Policies:Privacy:Version", "v1");
                builder.UseSetting("Sure:Policies:Privacy:Url", "https://privacy.example/v1");
                builder.UseSetting("Sure:Policies:DealTerms:Version", "v1");
                builder.UseSetting("Sure:Policies:DealTerms:Url", "https://deal.example/v1");
                builder.ConfigureServices(services =>
                {
                    services.AddControllers()
                        .AddApplicationPart(typeof(ResolutionCsrfProbeController).Assembly);
                    services.AddAuthentication()
                        .AddScheme<AuthenticationSchemeOptions, TestStaffHandler>(
                            "TrustedStaff", options => { });
                    services.AddIssueResolutionFeature("TrustedStaff");
                    services.AddScoped<ITrustedIssueResolutionStaffProvider, TestStaffProvider>();
                    services.AddSingleton<PipelineSpy>();
                    services.AddScoped<IIssueResolutionService, FakeResolutionService>();
                });
            });
        }

        private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
        {
            return factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
        }

        private static async Task<(string Csrf, string Cookie)> GetCsrfAsync(HttpClient client)
        {
            using HttpResponseMessage response =
                await client.GetAsync("/api/v1/resolution-csrf-probe");
            response.EnsureSuccessStatusCode();
            using JsonDocument document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());
            string token = document.RootElement.GetProperty("data")
                .GetProperty("csrfToken").GetString()!;
            string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"))
                .Split(';', 2)[0];
            return (token, cookie);
        }

        private static HttpRequestMessage PostRequest(string csrf, string cookie, string json)
        {
            HttpRequestMessage request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/api/v1/internal/orders/{Guid.NewGuid():D}/issue-resolution");
            request.Headers.Add("X-CSRF-Token", csrf);
            request.Headers.Add("Cookie", cookie);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            return request;
        }

        private static async Task AssertFailureAsync(
            HttpResponseMessage response, HttpStatusCode status, ApiErrorCode code)
        {
            Assert.Equal(status, response.StatusCode);
            using JsonDocument body = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());
            Assert.False(body.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)code, body.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, body.RootElement.EnumerateObject().Count());
            Assert.True(response.Headers.Contains("X-Correlation-Id"));
        }

        private sealed class PipelineSpy
        {
            public int Calls { get; set; }
            public Guid CorrelationId { get; set; }
        }

        private sealed class FakeResolutionService : IIssueResolutionService
        {
            private readonly PipelineSpy _spy;
            public FakeResolutionService(PipelineSpy spy)
            {
                _spy = spy;
            }

            public Task<OrderResponse> ResolveAsync(
                Guid orderId, string resolution, string actorId, Guid correlationId,
                CancellationToken cancellationToken)
            {
                _spy.Calls++;
                _spy.CorrelationId = correlationId;
                throw new BusinessException(ApiErrorCode.OrderIssueNotFound);
            }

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
                if (Request.Headers["X-Test-Staff-Authorization"] != "credential")
                {
                    return Task.FromResult(AuthenticateResult.NoResult());
                }

                ClaimsPrincipal staff = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim("verified_staff_actor", "staff-42") }, Scheme.Name));
                return Task.FromResult(AuthenticateResult.Success(
                    new AuthenticationTicket(staff, Scheme.Name)));
            }
        }
    }

    [ApiController]
    [AllowAnonymous]
    [Route("api/v1/resolution-csrf-probe")]
    public sealed class ResolutionCsrfProbeController : ControllerBase
    {
        private readonly IAntiforgery _antiforgery;

        public ResolutionCsrfProbeController(IAntiforgery antiforgery)
        {
            _antiforgery = antiforgery;
        }

        [HttpGet]
        public IActionResult Get()
        {
            AntiforgeryTokenSet tokens = _antiforgery.GetAndStoreTokens(HttpContext);
            return Ok(new ApiSuccessResponse<ResolutionCsrfProbeResponse>(
                new ResolutionCsrfProbeResponse(tokens.RequestToken!)));
        }
    }

    public sealed class ResolutionCsrfProbeResponse
    {
        public string CsrfToken { get; }

        public ResolutionCsrfProbeResponse(string csrfToken)
        {
            CsrfToken = csrfToken;
        }
    }
}
