using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api;
using Sure.Api.Contracts;

namespace Sure.Api.Tests.Auth
{
    public sealed class DevelopmentBootstrapTests
    {
        [Fact]
        public async Task Bootstrap_InDevelopment_AdvertisesReachableHttpsTestPolicies()
        {
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(document.RootElement.GetProperty("success").GetBoolean());
            JsonElement data = document.RootElement.GetProperty("data");
            Assert.NotEmpty(data.GetProperty("csrfToken").GetString()!);
            JsonElement policies = data.GetProperty("policies");
            foreach (string name in new[] { "terms", "privacy", "dealTerms" })
            {
                JsonElement policy = policies.GetProperty(name);
                Assert.Equal("dev-v1", policy.GetProperty("version").GetString());
                string path = name == "dealTerms" ? "deal-terms" : name;
                string expectedUrl = $"https://localhost:7285/dev-policies/{path}.html";
                Uri url = new Uri(policy.GetProperty("url").GetString()!);
                Assert.Equal(expectedUrl, url.AbsoluteUri);
                Assert.Equal(Uri.UriSchemeHttps, url.Scheme);
                Assert.Empty(url.UserInfo);
                using HttpResponseMessage page = await client.GetAsync(url);
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
                string html = await page.Content.ReadAsStringAsync();
                Assert.Contains("TEST", html, StringComparison.Ordinal);
                Assert.Contains("dev-v1", html, StringComparison.Ordinal);
            }

            Assert.Empty(data.GetProperty("paymentMethods").EnumerateArray());
            JsonElement carrier = Assert.Single(data.GetProperty("carriers").EnumerateArray());
            Assert.Equal("other", carrier.GetProperty("code").GetString());
            Assert.Equal("ขนส่งอื่น (ทดสอบ)", carrier.GetProperty("label").GetString());
            Assert.False(carrier.GetProperty("deliveryTrackingSupported").GetBoolean());
            Assert.Equal(3, carrier.EnumerateObject().Count());
        }

        [Theory]
        [InlineData("terms")]
        [InlineData("privacy")]
        [InlineData("deal-terms")]
        public async Task PolicyDocument_InDevelopment_IsReachable(string name)
        {
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync($"/dev-policies/{name}.html");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
            string html = await response.Content.ReadAsStringAsync();
            Assert.Contains("TEST", html, StringComparison.Ordinal);
            Assert.Contains("dev-v1", html, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Bootstrap_InProduction_WithoutProductionPolicies_FailsClosed()
        {
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            IConfiguration configuration = factory.Services.GetRequiredService<IConfiguration>();
            Assert.Null(configuration["Sure:Policies:Terms:Version"]);
            Assert.Null(configuration["Sure:Policies:Privacy:Version"]);
            Assert.Null(configuration["Sure:Policies:DealTerms:Version"]);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, document.RootElement.EnumerateObject().Count());
        }

        [Fact]
        public async Task Bootstrap_InProduction_WithAllDevelopmentPolicies_RefusesToStart()
        {
            await using WebApplicationFactory<Program> factory = CreateProductionFactory(
                new Dictionary<string, string?>
                {
                    ["Sure:Policies:Terms:Version"] = "dev-v1",
                    ["Sure:Policies:Terms:Url"] =
                        "https://localhost:7285/dev-policies/terms.html",
                    ["Sure:Policies:Privacy:Version"] = "dev-v1",
                    ["Sure:Policies:Privacy:Url"] =
                        "https://localhost:7285/dev-policies/privacy.html",
                    ["Sure:Policies:DealTerms:Version"] = "dev-v1",
                    ["Sure:Policies:DealTerms:Url"] =
                        "https://localhost:7285/dev-policies/deal-terms.html"
                });

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            {
                using HttpClient client = CreateHttpsClient(factory);
            });
            Assert.Contains("Development policies", error.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("Terms", "dev-v1", "https://example.org/policies/terms-v2")]
        [InlineData("Privacy", "dev-v1", "https://example.org/policies/privacy-v2")]
        [InlineData("DealTerms", "dev-v1", "https://example.org/policies/deal-terms-v2")]
        [InlineData("Terms", "v2", "https://localhost:7285/dev-policies/terms.html")]
        [InlineData("Privacy", "v2", "https://localhost:7285/dev-policies/privacy.html")]
        [InlineData("DealTerms", "v2", "https://localhost:7285/dev-policies/deal-terms.html")]
        public async Task Bootstrap_InProduction_WithAnyDevelopmentPolicy_RefusesToStart(
            string policyName,
            string version,
            string url)
        {
            await using WebApplicationFactory<Program> factory = CreateProductionFactory(
                new Dictionary<string, string?>
                {
                    [$"Sure:Policies:{policyName}:Version"] = version,
                    [$"Sure:Policies:{policyName}:Url"] = url
                });

            Assert.Throws<InvalidOperationException>(() =>
            {
                using HttpClient client = CreateHttpsClient(factory);
            });
        }

        [Fact]
        public async Task Bootstrap_InProduction_WithRealHttpsPolicies_Succeeds()
        {
            await using WebApplicationFactory<Program> factory =
                CreateProductionFactory(new Dictionary<string, string?>());
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            JsonElement policies = document.RootElement.GetProperty("data").GetProperty("policies");
            Assert.Equal("v2", policies.GetProperty("terms").GetProperty("version").GetString());
            Assert.Equal("https://example.org/policies/deal-terms-v2",
                policies.GetProperty("dealTerms").GetProperty("url").GetString());
            Assert.Empty(document.RootElement.GetProperty("data")
                .GetProperty("carriers").EnumerateArray());
        }

        [Theory]
        [InlineData(null, "Other", "false")]
        [InlineData("", "Other", "false")]
        [InlineData("oth er", "Other", "false")]
        [InlineData("other", null, "false")]
        [InlineData("other", "", "false")]
        [InlineData("other", "Other", null)]
        [InlineData("other", "Other", "not-a-boolean")]
        [InlineData("other", "Other", "true")]
        public async Task Bootstrap_WhenCarrierConfigurationIsInvalid_FailsClosed(
            string? code,
            string? label,
            string? deliveryTrackingSupported)
        {
            await using WebApplicationFactory<Program> factory = CreateProductionFactory(
                new Dictionary<string, string?>
                {
                    ["Sure:Carriers:0:Code"] = code,
                    ["Sure:Carriers:0:Label"] = label,
                    ["Sure:Carriers:0:DeliveryTrackingSupported"] = deliveryTrackingSupported
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Bootstrap_WhenCarrierCodesAreDuplicated_FailsClosed()
        {
            await using WebApplicationFactory<Program> factory = CreateProductionFactory(
                new Dictionary<string, string?>
                {
                    ["Sure:Carriers:0:Code"] = "other",
                    ["Sure:Carriers:0:Label"] = "Other",
                    ["Sure:Carriers:0:DeliveryTrackingSupported"] = "false",
                    ["Sure:Carriers:1:Code"] = "other",
                    ["Sure:Carriers:1:Label"] = "Second",
                    ["Sure:Carriers:1:DeliveryTrackingSupported"] = "false"
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Bootstrap_WhenCarriersAreNotAnIndexedList_FailsClosed()
        {
            await using WebApplicationFactory<Program> factory = CreateProductionFactory(
                new Dictionary<string, string?>
                {
                    ["Sure:Carriers:unknown:Code"] = "other",
                    ["Sure:Carriers:unknown:Label"] = "Other",
                    ["Sure:Carriers:unknown:DeliveryTrackingSupported"] = "false"
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Theory]
        [InlineData("terms")]
        [InlineData("privacy")]
        [InlineData("deal-terms")]
        public async Task PolicyDocument_InProduction_IsNotServed(string name)
        {
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                });
            using HttpClient client = CreateHttpsClient(factory);

            using HttpResponseMessage response = await client.GetAsync($"/dev-policies/{name}.html");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal((int)ApiErrorCode.RouteNotFound,
                document.RootElement.GetProperty("code").GetInt32());
        }

        private static WebApplicationFactory<Program> CreateProductionFactory(
            Dictionary<string, string?> overrides)
        {
            Dictionary<string, string?> policies = new Dictionary<string, string?>
            {
                ["Sure:Policies:Terms:Version"] = "v2",
                ["Sure:Policies:Terms:Url"] = "https://example.org/policies/terms-v2",
                ["Sure:Policies:Privacy:Version"] = "v2",
                ["Sure:Policies:Privacy:Url"] = "https://example.org/policies/privacy-v2",
                ["Sure:Policies:DealTerms:Version"] = "v2",
                ["Sure:Policies:DealTerms:Url"] = "https://example.org/policies/deal-terms-v2"
            };
            foreach (KeyValuePair<string, string?> entry in overrides)
            {
                policies[entry.Key] = entry.Value;
            }

            return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureAppConfiguration((context, configuration) =>
                {
                    configuration.AddInMemoryCollection(policies);
                });
            });
        }

        private static HttpClient CreateHttpsClient(WebApplicationFactory<Program> factory)
        {
            return factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost:7285")
            });
        }
    }
}
