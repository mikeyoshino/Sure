using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Sure.Api;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;

namespace Sure.Api.Tests.Auth
{
    public sealed class BootstrapAndCsrfTests
    {
        [Fact]
        public async Task Bootstrap_WhenPoliciesAreMissing_FailsClosed()
        {
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:Policies:Terms:Version"] = null,
                            ["Sure:Policies:Terms:Url"] = null,
                            ["Sure:Policies:Privacy:Version"] = null,
                            ["Sure:Policies:Privacy:Url"] = null,
                            ["Sure:Policies:DealTerms:Version"] = null,
                            ["Sure:Policies:DealTerms:Url"] = null
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError, document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Bootstrap_WhenPoliciesConfigured_IssuesCookieAndTokenWithoutInventedMethods()
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Contains(response.Headers.GetValues("Set-Cookie"),
                value => value.Contains("Sure.Antiforgery", StringComparison.Ordinal));
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement data = document.RootElement.GetProperty("data");
            Assert.NotEmpty(data.GetProperty("csrfToken").GetString()!);
            Assert.Equal("v1", data.GetProperty("policies").GetProperty("terms").GetProperty("version").GetString());
            Assert.Empty(data.GetProperty("paymentMethods").EnumerateArray());
            Assert.Empty(data.GetProperty("carriers").EnumerateArray());
            Assert.Equal(200, data.GetProperty("pricing").GetProperty("buyerFeeBasisPoints").GetInt32());
        }

        [Fact]
        public async Task Bootstrap_WhenActiveDealTermsConfigured_AdvertisesQuotePolicy()
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:Policies:DealTerms:Version"] = "active-v2",
                            ["Sure:Policies:DealTerms:Url"] =
                                "https://example.org/deals/active-v2"
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement dealTerms = document.RootElement.GetProperty("data")
                .GetProperty("policies").GetProperty("dealTerms");
            Assert.Equal("active-v2", dealTerms.GetProperty("version").GetString());
            Assert.Equal("https://example.org/deals/active-v2",
                dealTerms.GetProperty("url").GetString());
        }

        [Theory]
        [InlineData("Production", null, false)]
        [InlineData("Production", "true", false)]
        [InlineData("Staging", "true", false)]
        [InlineData("Development", null, false)]
        [InlineData("Development", "true", false)]
        [InlineData("Test", "true", false)]
        [InlineData("Test", "invalid", false)]
        public async Task Bootstrap_AdvertisesV13LimitsAndFailsClosed(
            string environment, string? optIn, bool expected)
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment(environment);
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:Capabilities:DigitalTradingEnabled"] = optIn
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);
            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");
            response.EnsureSuccessStatusCode();
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement data = document.RootElement.GetProperty("data");
            Assert.Equal(100, data.GetProperty("limits").GetProperty("maxGameNameLength").GetInt32());
            Assert.Equal(8000, data.GetProperty("limits").GetProperty("maxDigitalDeliveryBytes").GetInt32());
            Assert.Equal(expected, data.GetProperty("capabilities").GetProperty("digitalTradingEnabled").GetBoolean());
        }

        [Fact]
        public async Task Bootstrap_WhenOnlyCanonicalNestedDealTermsConfigured_AdvertisesActivePolicy()
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:DealTermsVersion"] = null,
                            ["Sure:DealTermsUrl"] = null,
                            ["Sure:Policies:DealTerms:Version"] = "active-v2",
                            ["Sure:Policies:DealTerms:Url"] =
                                "https://example.org/deals/active-v2"
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement dealTerms = document.RootElement.GetProperty("data")
                .GetProperty("policies").GetProperty("dealTerms");
            Assert.Equal("active-v2", dealTerms.GetProperty("version").GetString());
            Assert.Equal("https://example.org/deals/active-v2", dealTerms.GetProperty("url").GetString());
        }

        [Fact]
        public async Task Bootstrap_WhenOnlyLegacyFlatDealTermsConfigured_FailsClosed()
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:Policies:DealTerms:Version"] = null,
                            ["Sure:Policies:DealTerms:Url"] = null,
                            ["Sure:DealTermsVersion"] = "v1",
                            ["Sure:DealTermsUrl"] = "https://example.org/deals/v1"
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Bootstrap_WhenLegacyFlatDealTermsConflictWithActivePolicy_FailsClosed()
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:DealTermsVersion"] = "obsolete-v1",
                            ["Sure:DealTermsUrl"] =
                                "https://example.org/deals/obsolete-v1"
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Bootstrap_WhenPricingConfigured_UsesSameValuesAsProductQuote()
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:Pricing:BuyerFeeBasisPoints"] = "250",
                            ["Sure:Pricing:SellerFeeBasisPoints"] = "100",
                            ["Sure:InspectionHours"] = "48"
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement pricing = document.RootElement.GetProperty("data").GetProperty("pricing");
            Assert.Equal(250, pricing.GetProperty("buyerFeeBasisPoints").GetInt32());
            Assert.Equal(100, pricing.GetProperty("sellerFeeBasisPoints").GetInt32());
            Assert.Equal(48, pricing.GetProperty("inspectionHours").GetInt32());
        }

        [Fact]
        public async Task Bootstrap_WhenAuthenticatedFallbackPolicyEnabled_RemainsPublic()
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureServices(services =>
                    {
                        services.AddAuthorization(options =>
                        {
                            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                                .RequireAuthenticatedUser().Build();
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Fact]
        public async Task Logout_WhenCsrfIsMissing_RejectsRequestBeforeAction()
        {
            await using WebApplicationFactory<Program> factory = CreateConfiguredFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using StringContent body = new StringContent("{}", Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.PostAsync("/api/v1/auth/logout", body);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.CsrfValidationFailed, document.RootElement.GetProperty("code").GetInt32());

        }

        [Fact]
        public async Task Logout_WhenCsrfCookieAndHeaderMatch_AllowsAnonymousLogout()
        {
            await using WebApplicationFactory<Program> factory = CreateConfiguredFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            string token = document.RootElement.GetProperty("data").GetProperty("csrfToken").GetString()!;
            string cookie = Assert.Single(bootstrap.Headers.GetValues("Set-Cookie"))
                .Split(';')[0];

            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
            request.Headers.Add("Cookie", cookie);
            request.Headers.Add("X-CSRF-Token", token);
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument logout = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(JsonValueKind.Object, logout.RootElement.GetProperty("data").ValueKind);
        }

        [Theory]
        [InlineData("/api/v1/auth/otp/requests", """{"phoneNumber":"0812345678","privacyNoticeVersion":"v1"}""")]
        [InlineData("/api/v1/auth/otp/verifications", """{"challengeId":"opaque","otp":"123456"}""")]
        [InlineData("/api/v1/auth/registration", """{"registrationToken":"opaque","displayName":"Seller","acceptTerms":true,"termsVersion":"v1","privacyNoticeVersion":"v1"}""")]
        public async Task AuthFlow_WithoutDurableOtpAndSmsProvider_FailsClosed(
            string path, string body)
        {
            await using WebApplicationFactory<Program> factory = CreateConfiguredFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path);
            request.Headers.Add("Cookie",
                Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0]);
            request.Headers.Add("X-CSRF-Token",
                document.RootElement.GetProperty("data").GetProperty("csrfToken").GetString());
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                failure.RootElement.GetProperty("code").GetInt32());
        }

        [Theory]
        [InlineData("/api/v1/auth/otp/requests",
            """{"phoneNumber":"0812345678","privacyNoticeVersion":"v1"}""",
            ApiErrorCode.OtpResendTooSoon, "31")]
        [InlineData("/api/v1/auth/otp/verifications",
            """{"challengeId":"opaque","otp":"123456"}""",
            ApiErrorCode.OtpAttemptsExceeded, "11")]
        public async Task Otp_WhenRateLimited_PreservesRetryAfterAcrossHttpPipeline(
            string path, string body, ApiErrorCode code, string retryAfter)
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddScoped<IAuthFlowService>(provider =>
                        {
                            return new RateLimitedAuthFlowService();
                        });
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path);
            request.Headers.Add("Cookie",
                Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0]);
            request.Headers.Add("X-CSRF-Token",
                document.RootElement.GetProperty("data").GetProperty("csrfToken").GetString());
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
            Assert.Equal(retryAfter,
                Assert.Single(response.Headers.GetValues("Retry-After")));
            using JsonDocument failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(failure.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)code, failure.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, failure.RootElement.EnumerateObject().Count());
        }

        [Fact]
        public async Task RequestOtp_WhenRequiredPhoneIsNull_ReturnsValidationFailure()
        {
            await using WebApplicationFactory<Program> factory = CreateConfiguredFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            using HttpRequestMessage request = new HttpRequestMessage(
                HttpMethod.Post, "/api/v1/auth/otp/requests");
            request.Headers.Add("Cookie",
                Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0]);
            request.Headers.Add("X-CSRF-Token",
                document.RootElement.GetProperty("data").GetProperty("csrfToken").GetString());
            request.Content = new StringContent(
                """{"phoneNumber":null,"privacyNoticeVersion":"v1"}""",
                Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using JsonDocument failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.RequestValidationFailed,
                failure.RootElement.GetProperty("code").GetInt32());
        }

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("DELETE")]
        public async Task BrowserMutation_WithoutCsrf_RejectsEveryUnsafeMethod(string method)
        {
            await using WebApplicationFactory<Program> factory =
                CreateConfiguredFactory().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureServices(services =>
                    {
                        services.AddControllers().AddApplicationPart(typeof(CsrfProbeController).Assembly);
                    });
                });
            using HttpClient client = CreateHttpsClient(factory);
            using HttpRequestMessage request = new HttpRequestMessage(
                new HttpMethod(method), "/api/v1/csrf-probe");

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.CsrfValidationFailed, document.RootElement.GetProperty("code").GetInt32());

            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            using JsonDocument tokens = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            using HttpRequestMessage validRequest = new HttpRequestMessage(
                new HttpMethod(method), "/api/v1/csrf-probe");
            validRequest.Headers.Add("X-CSRF-Token",
                tokens.RootElement.GetProperty("data").GetProperty("csrfToken").GetString());
            validRequest.Headers.Add("Cookie",
                Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0]);
            using HttpResponseMessage validResponse = await client.SendAsync(validRequest);
            Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
        }

        private static WebApplicationFactory<Program> CreateConfiguredFactory()
        {
            return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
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
        }

        private static HttpClient CreateHttpsClient(WebApplicationFactory<Program> factory)
        {
            return factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
        }
    }

    [ApiController]
    [Route("api/v1/csrf-probe")]
    public sealed class CsrfProbeController : ControllerBase
    {
        [HttpPost]
        [HttpPut]
        [HttpDelete]
        public IActionResult Mutate()
        {
            return Ok();
        }
    }

    public sealed class RateLimitedAuthFlowService : IAuthFlowService
    {
        public Task<OtpChallengeResponse> RequestOtpAsync(
            OtpRequest request, CancellationToken cancellationToken)
        {
            throw new BusinessException(
                ApiErrorCode.OtpResendTooSoon, TimeSpan.FromSeconds(30.1));
        }

        public Task<AuthResultResponse> VerifyOtpAsync(
            OtpVerificationRequest request, CancellationToken cancellationToken)
        {
            throw new BusinessException(
                ApiErrorCode.OtpAttemptsExceeded, TimeSpan.FromSeconds(11));
        }

        public Task<RegistrationResult> RegisterAsync(
            RegistrationRequest request, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }
    }
}
