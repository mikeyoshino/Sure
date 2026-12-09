using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Sure.Api;
using Sure.Api.Contracts;

namespace Sure.Api.Tests.Fulfillment
{
    public sealed class FulfillmentPipelineTests
    {
        [Theory]
        [InlineData("PUT", "shipment")]
        [InlineData("POST", "confirm-receipt")]
        [InlineData("POST", "issue")]
        public async Task Mutations_WithoutCsrfToken_ReturnForbiddenEnvelope(
            string method, string operation)
        {
            await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using HttpRequestMessage request = new HttpRequestMessage(
                new HttpMethod(method), $"/api/v1/orders/{Guid.NewGuid():D}/{operation}");
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.SendAsync(request);
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.False(body.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)ApiErrorCode.CsrfValidationFailed,
                body.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, body.RootElement.EnumerateObject().Count());
            Assert.True(response.Headers.Contains("X-Correlation-Id"));
        }

        [Fact]
        public async Task Shipment_WhenWrongMethod_ReturnMethodNotAllowedWithAllowHeader()
        {
            await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync(
                $"/api/v1/orders/{Guid.NewGuid():D}/shipment");
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
            Assert.Contains("PUT", response.Content.Headers.Allow);
            Assert.Equal((int)ApiErrorCode.HttpMethodNotAllowed,
                body.RootElement.GetProperty("code").GetInt32());
        }
    }
}
