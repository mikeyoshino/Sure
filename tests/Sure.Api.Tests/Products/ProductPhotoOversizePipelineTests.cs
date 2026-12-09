using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sure.Api;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class ProductPhotoOversizePipelineTests
    {
        [Fact]
        public async Task UploadPhotoAsync_WhenMultipartFileExceedsLimit_ReturnsPayloadTooLargeEnvelope()
        {
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] =
                                "Host=localhost;Database=unused;Username=unused;Password=unused",
                            ["Sure:Policies:Terms:Version"] = "v1",
                            ["Sure:Policies:Terms:Url"] = "https://example.org/terms/v1",
                            ["Sure:Policies:Privacy:Version"] = "v1",
                            ["Sure:Policies:Privacy:Url"] = "https://example.org/privacy/v1",
                            ["Sure:Policies:DealTerms:Version"] = "v1",
                            ["Sure:Policies:DealTerms:Url"] = "https://example.org/deals/v1"
                        });
                    });
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddAuthentication(options =>
                        {
                            options.DefaultAuthenticateScheme = "PhotoTest";
                            options.DefaultChallengeScheme = "PhotoTest";
                        }).AddScheme<AuthenticationSchemeOptions, PhotoTestAuthenticationHandler>(
                            "PhotoTest", options =>
                            {
                            });
                    });
                });
            using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
            using HttpRequestMessage request = new HttpRequestMessage(
                HttpMethod.Post, $"/api/v1/products/{Guid.NewGuid():D}/photos");
            request.Headers.Add(
                "Cookie", Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0]);
            request.Headers.Add(
                "X-CSRF-Token", document.RootElement.GetProperty("data")
                    .GetProperty("csrfToken").GetString());
            using MultipartFormDataContent multipart = new MultipartFormDataContent();
            using ByteArrayContent file = new ByteArrayContent(
                new byte[ProductPhotoImageValidator.MaxPhotoBytes + 1]);
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            multipart.Add(file, "file", "large.png");
            multipart.Add(new StringContent("0"), "expectedRevision");
            request.Content = multipart;

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            using JsonDocument failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(failure.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(
                (int)ApiErrorCode.RequestBodyTooLarge,
                failure.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, failure.RootElement.EnumerateObject().Count());
        }

        private sealed class PhotoTestAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
        {
            public PhotoTestAuthenticationHandler(
                IOptionsMonitor<AuthenticationSchemeOptions> options,
                ILoggerFactory logger, UrlEncoder encoder)
                : base(options, logger, encoder)
            {
            }

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                ClaimsPrincipal principal = new ClaimsPrincipal(
                    new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, "8c80391e-8fdb-458d-a365-90e369064891")],
                        Scheme.Name));
                return Task.FromResult(AuthenticateResult.Success(
                    new AuthenticationTicket(principal, Scheme.Name)));
            }
        }
    }
}
