using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Payments;

namespace Sure.Api.Tests.Payments
{
    public sealed class StripeWebhooksControllerTests
    {
        [Fact]
        public async Task ReceiveAsync_WhenSignatureInvalid_Returns400Envelope()
        {
            StripeWebhooksController controller = CreateController(
                new FakeWebhookService(new BusinessException(ApiErrorCode.WebhookSignatureInvalid)));

            IActionResult result = await controller.ReceiveAsync(CancellationToken.None);

            ObjectResult action = Assert.IsType<ObjectResult>(result);
            Assert.Equal(400, action.StatusCode);
            Assert.Equal((int)ApiErrorCode.WebhookSignatureInvalid,
                Assert.IsType<ApiFailureResponse>(action.Value).Code);
        }

        [Fact]
        public async Task ReceiveAsync_WhenCommitted_ReturnsReceiptEnvelope()
        {
            StripeWebhooksController controller = CreateController(new FakeWebhookService(null));

            IActionResult result = await controller.ReceiveAsync(CancellationToken.None);

            OkObjectResult action = Assert.IsType<OkObjectResult>(result);
            Assert.True(Assert.IsType<ApiSuccessResponse<WebhookReceiptResponse>>(action.Value)
                .Data.Received);
        }

        [Fact]
        public async Task ReceiveAsync_WhenLengthUnknownAndBodyTooLarge_Returns413BeforeConsumingAll()
        {
            FakeWebhookService service = new FakeWebhookService(null);
            StripeWebhooksController controller = CreateController(service);
            using MemoryStream body = new MemoryStream(new byte[5 * 1024 * 1024]);
            controller.Request.ContentLength = null;
            controller.Request.Body = body;

            IActionResult result = await controller.ReceiveAsync(CancellationToken.None);

            ObjectResult action = Assert.IsType<ObjectResult>(result);
            Assert.Equal(413, action.StatusCode);
            Assert.Equal((int)ApiErrorCode.RequestBodyTooLarge,
                Assert.IsType<ApiFailureResponse>(action.Value).Code);
            Assert.True(body.Position <= 1048576 + 16384);
            Assert.Equal(0, service.Calls);
        }

        [Fact]
        public async Task ReceiveAsync_WhenLengthUnknownAndBodyExactlyAtLimit_ProcessesEvent()
        {
            FakeWebhookService service = new FakeWebhookService(null);
            StripeWebhooksController controller = CreateController(service);
            using MemoryStream body = new MemoryStream(new byte[1048576]);
            controller.Request.ContentLength = null;
            controller.Request.Body = body;

            IActionResult result = await controller.ReceiveAsync(CancellationToken.None);

            Assert.IsType<OkObjectResult>(result);
            Assert.Equal(1, service.Calls);
        }

        private static StripeWebhooksController CreateController(FakeWebhookService service)
        {
            DefaultHttpContext context = new DefaultHttpContext();
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{}"));
            context.Request.Headers["Stripe-Signature"] = "signed";
            StripeWebhooksController controller = new StripeWebhooksController(
                service, NullLogger<StripeWebhooksController>.Instance);
            controller.ControllerContext = new ControllerContext { HttpContext = context };
            return controller;
        }

        private sealed class FakeWebhookService : IStripeWebhookService
        {
            private readonly Exception? _error;
            public int Calls { get; private set; }

            public FakeWebhookService(Exception? error)
            {
                _error = error;
            }

            public Task ProcessAsync(byte[] body, string? signature, CancellationToken cancellationToken)
            {
                Calls++;
                if (_error != null)
                {
                    throw _error;
                }

                return Task.CompletedTask;
            }
        }
    }
}
