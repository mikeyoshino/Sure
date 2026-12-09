using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api;

namespace Sure.Api.Tests.Integration
{
    public sealed class ApiContractRouteTests
    {
        [Fact]
        public void Api_ExposesExactlyTheContractedRoutes()
        {
            using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            using HttpClient client = factory.CreateClient();
            IActionDescriptorCollectionProvider actions =
                factory.Services.GetRequiredService<IActionDescriptorCollectionProvider>();

            string[] actual = actions.ActionDescriptors.Items
                .OfType<ControllerActionDescriptor>()
                .Where(action => action.AttributeRouteInfo?.Template?.StartsWith(
                    "api/v1/", StringComparison.OrdinalIgnoreCase) == true)
                .SelectMany(action =>
                {
                    string template = action.AttributeRouteInfo!.Template!;

                    return action.ActionConstraints!
                        .OfType<HttpMethodActionConstraint>()
                        .SelectMany(methods => methods.HttpMethods)
                        .Select(method => $"{method.ToUpperInvariant()} /{template}");
                })
                .OrderBy(route => route)
                .ToArray();

            string[] expected =
            [
                "GET /api/v1/bootstrap",
                "GET /api/v1/games",
                "POST /api/v1/games",
                "POST /api/v1/auth/otp/requests",
                "POST /api/v1/auth/otp/verifications",
                "POST /api/v1/auth/registration",
                "POST /api/v1/auth/logout",
                "GET /api/v1/me",
                "GET /api/v1/me/dashboard",
                "GET /api/v1/me/products",
                "GET /api/v1/deals/{shareToken}",
                "POST /api/v1/products",
                "GET /api/v1/products/{productId:guid}",
                "PUT /api/v1/products/{productId:guid}",
                "PUT /api/v1/products/{productId:guid}/digital-delivery",
                "POST /api/v1/products/{productId:guid}/photos",
                "PUT /api/v1/products/{productId:guid}/photos/{photoId:guid}",
                "PUT /api/v1/products/{productId:guid}/photos/order",
                "DELETE /api/v1/products/{productId:guid}/photos/{photoId:guid}",
                "POST /api/v1/products/{productId:guid}/publish",
                "POST /api/v1/orders",
                "GET /api/v1/me/orders",
                "GET /api/v1/orders/{orderId:guid}",
                "POST /api/v1/orders/{orderId:guid}/digital-delivery/reveal",
                "POST /api/v1/orders/{orderId:guid}/payments",
                "GET /api/v1/orders/{orderId:guid}/payments/{paymentId:guid}",
                "PUT /api/v1/orders/{orderId:guid}/shipment",
                "POST /api/v1/orders/{orderId:guid}/confirm-receipt",
                "POST /api/v1/orders/{orderId:guid}/issue",
                "POST /api/v1/webhooks/stripe",
                "POST /api/v1/internal/orders/{orderId:guid}/issue-resolution"
            ];

            Assert.Equal(expected.OrderBy(route => route), actual);
        }
    }
}
