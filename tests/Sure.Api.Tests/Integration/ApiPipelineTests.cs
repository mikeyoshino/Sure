using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api;
using Sure.Api.Contracts;

namespace Sure.Api.Tests.Integration
{
    public sealed class ApiPipelineTests
    {
        [Fact]
        public async Task Get_WhenRouteDoesNotExist_ReturnsFailureEnvelope()
        {
            await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/unknown");
            string json = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            using JsonDocument document = JsonDocument.Parse(json);
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(
                (int)ApiErrorCode.RouteNotFound,
                document.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, document.RootElement.EnumerateObject().Count());
            Assert.True(response.Headers.Contains("X-Correlation-Id"));
        }

        [Fact]
        public async Task Put_WhenRouteDoesNotSupportMethod_ReturnsEnvelopeAndAllow()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using HttpRequestMessage request = await CreateCsrfRequestAsync(
                client, HttpMethod.Put, "/api/v1/pipeline-probe");
            request.Content = new StringContent("{}");

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.MethodNotAllowed, ApiErrorCode.HttpMethodNotAllowed);
            Assert.Contains("GET", response.Content.Headers.Allow);
        }

        [Fact]
        public async Task Post_WhenTestAssemblyControllerHasNoCsrfToken_ReturnsCsrfFailure()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using StringContent body = new StringContent(
                "{\"value\":\"ok\"}", Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.PostAsync(
                "/api/v1/pipeline-probe", body);

            await AssertFailureAsync(
                response, HttpStatusCode.Forbidden, ApiErrorCode.CsrfValidationFailed);
        }

        [Fact]
        public async Task Post_WhenJsonCannotBind_ReturnsValidationEnvelope()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using StringContent body = new StringContent("{\"value\":15}", Encoding.UTF8, "application/json");
            using HttpRequestMessage request = await CreateCsrfRequestAsync(
                client, HttpMethod.Post, "/api/v1/pipeline-probe");
            request.Content = body;

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.BadRequest, ApiErrorCode.RequestValidationFailed);
        }

        [Fact]
        public async Task Post_WhenBodyHasUndeclaredField_ReturnsValidationEnvelope()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using StringContent body = new StringContent(
                "{\"value\":\"ok\",\"buyerId\":\"not-allowed\"}",
                Encoding.UTF8,
                "application/json");
            using HttpRequestMessage request = await CreateCsrfRequestAsync(
                client, HttpMethod.Post, "/api/v1/pipeline-probe");
            request.Content = body;

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.BadRequest, ApiErrorCode.RequestValidationFailed);
        }

        [Fact]
        public async Task Post_WhenContentTypeIsUnsupported_ReturnsEnvelope()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateHttpsClient(factory);
            using StringContent body = new StringContent("text", Encoding.UTF8, "text/plain");
            using HttpRequestMessage request = await CreateCsrfRequestAsync(
                client, HttpMethod.Post, "/api/v1/pipeline-probe");
            request.Content = body;

            using HttpResponseMessage response = await client.SendAsync(request);

            await AssertFailureAsync(response, HttpStatusCode.UnsupportedMediaType, ApiErrorCode.UnsupportedMediaType);
        }

        [Fact]
        public async Task Get_WhenBusinessRuleFails_ReturnsMappedFailure()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe/business");

            await AssertFailureAsync(response, HttpStatusCode.UnprocessableEntity, ApiErrorCode.OtpInvalid);
        }

        [Fact]
        public async Task Get_WhenOtpIsThrottled_ReturnsRetryAfterHeader()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe/too-soon");

            await AssertFailureAsync(response, HttpStatusCode.TooManyRequests, ApiErrorCode.OtpResendTooSoon);
            Assert.Equal("30", Assert.Single(response.Headers.GetValues("Retry-After")));
        }

        [Fact]
        public async Task Get_WhenSystemFails_ReturnsInternalFailureWithoutDetails()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe/system");

            await AssertFailureAsync(response, HttpStatusCode.InternalServerError, ApiErrorCode.UnexpectedSystemError);
        }

        [Fact]
        public async Task Get_WhenAppHandlesOversizedRequest_ReturnsPayloadTooLargeEnvelope()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe/too-large");

            await AssertFailureAsync(response, HttpStatusCode.RequestEntityTooLarge, ApiErrorCode.RequestBodyTooLarge);
        }

        [Fact]
        public async Task Get_WhenAuthenticationIsMissing_ReturnsUnauthorizedEnvelope()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe/secured");

            await AssertFailureAsync(response, HttpStatusCode.Unauthorized, ApiErrorCode.AuthenticationRequired);
        }

        [Fact]
        public async Task Get_WhenAuthorizationIsDenied_ReturnsForbiddenEnvelope()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe/forbidden");

            await AssertFailureAsync(response, HttpStatusCode.Forbidden, ApiErrorCode.AccessDenied);
        }

        [Fact]
        public async Task Get_WhenRateLimitResponds_PreservesRetryAfter()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe/limited");

            await AssertFailureAsync(response, HttpStatusCode.TooManyRequests, ApiErrorCode.RateLimitExceeded);
            Assert.Equal("12", Assert.Single(response.Headers.GetValues("Retry-After")));
        }

        [Fact]
        public async Task Get_WhenSuccessful_ReturnsObjectDataEnvelope()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync("/api/v1/pipeline-probe");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using JsonDocument document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.True(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(JsonValueKind.Object, document.RootElement.GetProperty("data").ValueKind);
            Assert.Equal(2, document.RootElement.EnumerateObject().Count());
        }

        [Fact]
        public async Task Get_WhenCorrelationIdIsMalformed_GeneratesNewId()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = factory.CreateClient();
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/unknown");
            request.Headers.Add("X-Correlation-Id", "not-a-guid");

            using HttpResponseMessage response = await client.SendAsync(request);

            string value = Assert.Single(response.Headers.GetValues("X-Correlation-Id"));
            Assert.True(Guid.TryParseExact(value, "D", out _));
            Assert.NotEqual("not-a-guid", value);
        }

        private static WebApplicationFactory<Program> CreateFactory()
        {
            WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();

            return factory.WithWebHostBuilder(builder =>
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
                builder.ConfigureServices(services =>
                {
                    services.AddControllers().AddApplicationPart(typeof(PipelineProbeController).Assembly);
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

        private static async Task<HttpRequestMessage> CreateCsrfRequestAsync(
            HttpClient client, HttpMethod method, string path)
        {
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            HttpRequestMessage request = new HttpRequestMessage(method, path);
            request.Headers.Add("Cookie",
                Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0]);
            request.Headers.Add("X-CSRF-Token",
                document.RootElement.GetProperty("data").GetProperty("csrfToken").GetString());
            return request;
        }

        private static async Task AssertFailureAsync(
            HttpResponseMessage response,
            HttpStatusCode expectedStatus,
            ApiErrorCode expectedCode)
        {
            Assert.Equal(expectedStatus, response.StatusCode);

            string json = await response.Content.ReadAsStringAsync();
            using JsonDocument document = JsonDocument.Parse(json);
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)expectedCode, document.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, document.RootElement.EnumerateObject().Count());
            Assert.True(response.Headers.Contains("X-Correlation-Id"));
        }
    }

    [ApiController]
    [Route("api/v1/pipeline-probe")]
    public sealed class PipelineProbeController : ControllerBase
    {
        [HttpGet]
        public IActionResult Get()
        {
            return Ok(new ApiSuccessResponse<ProbeResponse>(new ProbeResponse()));
        }

        [HttpPost]
        public IActionResult Post([FromBody] ProbeRequest request)
        {
            return Ok(new ApiSuccessResponse<ProbeResponse>(new ProbeResponse()));
        }

        [HttpGet("business")]
        public IActionResult Business()
        {
            throw new BusinessException(ApiErrorCode.OtpInvalid);
        }

        [HttpGet("too-soon")]
        public IActionResult TooSoon()
        {
            throw new BusinessException(
                ApiErrorCode.OtpResendTooSoon,
                TimeSpan.FromSeconds(30));
        }

        [HttpGet("system")]
        public IActionResult System()
        {
            throw new InvalidOperationException("private system detail");
        }

        [HttpGet("too-large")]
        public IActionResult TooLarge()
        {
            throw new BadHttpRequestException(
                "request body exceeded configured maximum",
                StatusCodes.Status413PayloadTooLarge);
        }

        [Authorize]
        [HttpGet("secured")]
        public IActionResult Secured()
        {
            return Ok(new ApiSuccessResponse<ProbeResponse>(new ProbeResponse()));
        }

        [HttpGet("forbidden")]
        public IActionResult Forbidden()
        {
            return Forbid();
        }

        [HttpGet("limited")]
        public IActionResult Limited()
        {
            Response.Headers.RetryAfter = "12";

            return StatusCode(StatusCodes.Status429TooManyRequests);
        }
    }

    public sealed class ProbeRequest
    {
        public required string Value { get; set; }
    }

    public sealed class ProbeResponse
    {
    }
}
