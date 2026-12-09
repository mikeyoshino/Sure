using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Fulfillment;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Deals;

namespace Sure.Api.Tests.Fulfillment
{
    public sealed class FulfillmentControllerTests
    {
        [Theory]
        [InlineData("shipment", 200)]
        [InlineData("confirm", 200)]
        [InlineData("issue", 201)]
        public async Task Mutations_WhenSuccessful_ReturnOrderEnvelope(string operation, int status)
        {
            StubFulfillment service = new StubFulfillment();
            FulfillmentController controller = CreateController(service);

            IActionResult action = await InvokeAsync(controller, operation, CancellationToken.None);

            ObjectResult result = Assert.IsAssignableFrom<ObjectResult>(action);
            Assert.Equal(status, result.StatusCode);
            Assert.IsType<ApiSuccessResponse<OrderResponse>>(result.Value);
            Assert.Equal("buyer", service.LastMember!.AccountStatus);
        }

        [Theory]
        [InlineData("shipment", ApiErrorCode.ShipmentAlreadySubmitted, 409)]
        [InlineData("confirm", ApiErrorCode.InspectionPeriodEnded, 409)]
        [InlineData("issue", ApiErrorCode.OrderIssueDescriptionInvalid, 422)]
        public async Task Mutations_WhenBusinessFailure_ReturnNumericError(
            string operation, ApiErrorCode code, int status)
        {
            StubFulfillment service = new StubFulfillment { Error = new BusinessException(code) };

            ObjectResult result = Assert.IsAssignableFrom<ObjectResult>(
                await InvokeAsync(CreateController(service), operation, CancellationToken.None));

            Assert.Equal(status, result.StatusCode);
            ApiFailureResponse failure = Assert.IsType<ApiFailureResponse>(result.Value);
            using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(failure));
            Assert.Equal(JsonValueKind.Number, json.RootElement.GetProperty("Code").ValueKind);
            Assert.Equal((int)code, failure.Code);
        }

        [Theory]
        [InlineData("shipment")]
        [InlineData("confirm")]
        [InlineData("issue")]
        public async Task Mutations_WhenSystemFailure_LogAndWrapOriginal(string operation)
        {
            InvalidOperationException original = new InvalidOperationException("db failed");
            StubFulfillment service = new StubFulfillment { Error = original };
            RecordingLogger logger = new RecordingLogger();

            RequestProcessingException wrapper = await Assert.ThrowsAsync<RequestProcessingException>(
                async () => await InvokeAsync(CreateController(service, logger), operation, CancellationToken.None));

            Assert.Same(original, wrapper.InnerException);
            Assert.Same(original, logger.LastException);
            Assert.Equal(1, logger.Errors);
        }

        [Theory]
        [InlineData("shipment")]
        [InlineData("confirm")]
        [InlineData("issue")]
        public async Task Mutations_WhenRequestCancelled_PropagateWithoutLogging(string operation)
        {
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            StubFulfillment service = new StubFulfillment
            {
                Error = new OperationCanceledException(cancellation.Token)
            };
            RecordingLogger logger = new RecordingLogger();

            await Assert.ThrowsAsync<OperationCanceledException>(
                async () => await InvokeAsync(CreateController(service, logger), operation, cancellation.Token));

            Assert.Equal(0, logger.Errors);
        }

        private static Task<IActionResult> InvokeAsync(
            FulfillmentController controller, string operation, CancellationToken cancellationToken)
        {
            Guid orderId = Guid.NewGuid();
            if (operation == "shipment")
            {
                return controller.SubmitShipmentAsync(orderId,
                    new SubmitShipmentRequest { Carrier = "test", TrackingNumber = "12345" }, cancellationToken);
            }
            if (operation == "confirm")
            {
                return controller.ConfirmReceiptAsync(orderId,
                    new ConfirmReceiptRequest { Accepted = true }, cancellationToken);
            }
            return controller.ReportIssueAsync(orderId,
                new ReportIssueRequest { Description = "damaged" }, cancellationToken);
        }

        private static FulfillmentController CreateController(
            StubFulfillment service, ILogger<FulfillmentController>? logger = null)
        {
            FulfillmentController controller = new FulfillmentController(
                service, new StubCurrentMember(), logger ?? NullLogger<FulfillmentController>.Instance);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())
                    }, "cookie"))
                }
            };
            return controller;
        }

        private sealed class StubCurrentMember : ICurrentMemberService
        {
            public Task<CurrentMemberIdentity> GetRequiredAsync(
                ClaimsPrincipal principal, CancellationToken cancellationToken)
            {
                return Task.FromResult(new CurrentMemberIdentity(Guid.NewGuid(), "buyer"));
            }
        }

        private sealed class StubFulfillment : IFulfillmentService
        {
            public Exception? Error { get; set; }
            public CurrentMemberIdentity? LastMember { get; private set; }

            public Task<OrderResponse> SubmitShipmentAsync(
                Guid memberId, Guid orderId, SubmitShipmentRequest request, CancellationToken cancellationToken)
            {
                ThrowIfNeeded();
                LastMember = new CurrentMemberIdentity(memberId, "buyer");
                return Task.FromResult(SampleOrder());
            }

            public Task<OrderResponse> ConfirmReceiptAsync(
                Guid memberId, Guid orderId, ConfirmReceiptRequest request, CancellationToken cancellationToken)
            {
                ThrowIfNeeded();
                LastMember = new CurrentMemberIdentity(memberId, "buyer");
                return Task.FromResult(SampleOrder());
            }

            public Task<ReportIssueResult> ReportIssueAsync(
                Guid memberId, Guid orderId, ReportIssueRequest request, CancellationToken cancellationToken)
            {
                ThrowIfNeeded();
                LastMember = new CurrentMemberIdentity(memberId, "buyer");
                return Task.FromResult(new ReportIssueResult(SampleOrder(), true));
            }

            private void ThrowIfNeeded()
            {
                if (Error != null)
                {
                    throw Error;
                }
            }
        }

        private static OrderResponse SampleOrder()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            return new OrderResponse
            {
                Id = Guid.NewGuid(),
                OrderNumber = "SUR-TEST",
                ProductId = Guid.NewGuid(),
                ViewerRole = "buyer",
                Status = "inspection",
                CreatedAt = now,
                UpdatedAt = now,
                Agreement = new OrderAgreementResponse
                {
                    ProductRevision = 1,
                    Product = new ProductSnapshotResponse
                    {
                        Title = "Test",
                        Description = "Test",
                        Condition = "good",
                        HasDefects = false,
                        Photos = Array.Empty<Sure.Api.Features.Products.PhotoResponse>(),
                        Seller = new Sure.Api.Features.Products.PublicSellerResponse
                        {
                            DisplayName = "Test",
                            VerificationStatus = "verified"
                        }
                    },
                    Amounts = new Sure.Api.Features.Deals.QuoteAmounts(100, 0, 0, 0, 100, 100),
                    InspectionHours = 24,
                    TermsVersion = "v1",
                    TermsUrl = "https://terms.example/v1",
                    AgreedAt = now
                },
                Shipment = new OrderShipmentResponse(),
                RefundPending = false,
                AllowedActions = Array.Empty<string>()
            };
        }

        private sealed class RecordingLogger : ILogger<FulfillmentController>
        {
            public int Errors { get; private set; }
            public Exception? LastException { get; private set; }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Error)
                {
                    Errors++;
                    LastException = exception;
                }
            }
        }
    }
}
