using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Orders;

namespace Sure.Api.Tests.Orders
{
    public sealed class DigitalDeliveryControllerTests
    {
        [Fact]
        public async Task RevealAsync_WhenKeyMissing_ReturnsNumericFailureWithoutCallingService()
        {
            StubService service = new StubService();
            DigitalDeliveryController controller = CreateController(service);
            IActionResult result = await controller.RevealAsync(
                Guid.NewGuid(), null, new DigitalDeliveryRevealRequest
                {
                    AcknowledgeInspectionStart = true
                }, CancellationToken.None);
            ObjectResult response = Assert.IsType<ObjectResult>(result);
            Assert.Equal(400, response.StatusCode);
            Assert.Equal((int)ApiErrorCode.IdempotencyKeyRequired,
                Assert.IsType<ApiFailureResponse>(response.Value).Code);
            Assert.Equal("no-store, private", controller.Response.Headers.CacheControl);
            Assert.False(service.Called);
        }

        [Fact]
        public async Task RevealAsync_WhenAcknowledgeFalse_DoesNotStartInspection()
        {
            StubService service = new StubService();
            DigitalDeliveryController controller = CreateController(service);
            IActionResult result = await controller.RevealAsync(
                Guid.NewGuid(), Guid.NewGuid().ToString("D"),
                new DigitalDeliveryRevealRequest { AcknowledgeInspectionStart = false },
                CancellationToken.None);
            Assert.Equal((int)ApiErrorCode.AgreementAcceptanceRequired,
                Assert.IsType<ApiFailureResponse>(
                    Assert.IsType<ObjectResult>(result).Value).Code);
            Assert.False(service.Called);
        }

        [Fact]
        public async Task RevealAsync_WhenServiceSucceeds_ReturnsOnlyPrivateEnvelope()
        {
            StubService service = new StubService();
            DigitalDeliveryController controller = CreateController(service);
            Guid orderId = Guid.NewGuid();
            IActionResult result = await controller.RevealAsync(orderId, Guid.NewGuid().ToString("D"),
                new DigitalDeliveryRevealRequest { AcknowledgeInspectionStart = true },
                CancellationToken.None);
            OkObjectResult ok = Assert.IsType<OkObjectResult>(result);
            var envelope = Assert.IsType<ApiSuccessResponse<DigitalDeliveryRevealResponse>>(ok.Value);
            Assert.True(envelope.Success);
            Assert.Equal("private", envelope.Data.Content);
            Assert.Equal("no-store, private", controller.Response.Headers.CacheControl);
            Assert.True(service.Called);
        }

        [Fact]
        public async Task RevealAsync_WhenSystemFails_PreservesInnerException()
        {
            InvalidOperationException failure = new InvalidOperationException("external failure");
            StubService service = new StubService { Failure = failure };
            DigitalDeliveryController controller = CreateController(service);
            RequestProcessingException wrapper = await Assert.ThrowsAsync<RequestProcessingException>(
                async () => await controller.RevealAsync(Guid.NewGuid(),
                    Guid.NewGuid().ToString("D"),
                    new DigitalDeliveryRevealRequest { AcknowledgeInspectionStart = true },
                    CancellationToken.None));
            Assert.Same(failure, wrapper.InnerException);
        }

        private static DigitalDeliveryController CreateController(StubService service)
        {
            Guid memberId = Guid.NewGuid();
            DefaultHttpContext http = new DefaultHttpContext();
            http.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, memberId.ToString("D"))], "Cookies"));
            DigitalDeliveryController controller = new DigitalDeliveryController(
                service, NullLogger<DigitalDeliveryController>.Instance);
            controller.ControllerContext = new ControllerContext { HttpContext = http };
            return controller;
        }

        private sealed class StubService : IDigitalDeliveryService
        {
            public bool Called { get; private set; }
            public Exception? Failure { get; set; }

            public Task<DigitalDeliveryRevealResponse> RevealAsync(
                Guid memberId, Guid orderId, Guid revealKey,
                DateTimeOffset? authenticatedAt, CancellationToken cancellationToken)
            {
                Called = true;
                if (Failure != null)
                {
                    throw Failure;
                }
                return Task.FromResult(new DigitalDeliveryRevealResponse
                {
                    OrderId = orderId, Content = "private",
                    FirstRevealedAt = DateTimeOffset.UtcNow,
                    InspectionDeadlineAt = DateTimeOffset.UtcNow.AddHours(24)
                });
            }
        }
    }
}
