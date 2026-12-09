using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Sure.Api.Contracts;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Resolution;

namespace Sure.Api.Tests.Resolution
{
    public sealed class IssueResolutionControllerTests
    {
        [Fact]
        public void ResolveAsync_IsProtectedByDedicatedStaffPolicy()
        {
            AuthorizeAttribute policy = Assert.Single(
                typeof(IssueResolutionController).GetCustomAttributes(typeof(AuthorizeAttribute), true)
                    .Cast<AuthorizeAttribute>());
            Assert.Equal("ResolveOrderIssues", policy.Policy);

            RouteAttribute route = Assert.Single(
                typeof(IssueResolutionController).GetCustomAttributes(typeof(RouteAttribute), true)
                    .Cast<RouteAttribute>());
            Assert.Equal("api/v1/internal/orders", route.Template);
            HttpPostAttribute post = Assert.Single(
                typeof(IssueResolutionController).GetMethod("ResolveAsync")!
                    .GetCustomAttributes(typeof(HttpPostAttribute), true).Cast<HttpPostAttribute>());
            Assert.Equal("{orderId:guid}/issue-resolution", post.Template);
        }

        [Theory]
        [InlineData("release_seller")]
        [InlineData("refund_buyer")]
        public async Task ResolveAsync_WhenAuthorized_ReturnsOrderResponse(string resolution)
        {
            Guid orderId = Guid.NewGuid();
            FakeService service = new FakeService { Result = SampleOrder(orderId) };
            IssueResolutionController controller = CreateController(service);

            OkObjectResult result = Assert.IsType<OkObjectResult>(await controller.ResolveAsync(
                orderId, new IssueResolutionRequest { Resolution = resolution }, CancellationToken.None));

            OrderResponse data = Assert.IsType<ApiSuccessResponse<OrderResponse>>(result.Value).Data;
            Assert.Equal("staff", data.ViewerRole);
            Assert.Equal(orderId, data.Id);
            Assert.Equal("staff-42", service.ActorId);
            Assert.Equal(resolution, service.Resolution);
        }

        [Theory]
        [InlineData(ApiErrorCode.OrderNotFound, 404)]
        [InlineData(ApiErrorCode.AccessDenied, 403)]
        [InlineData(ApiErrorCode.OrderIssueNotFound, 404)]
        [InlineData(ApiErrorCode.OrderIssueAlreadyResolved, 409)]
        [InlineData(ApiErrorCode.OrderIssueResolutionInvalid, 422)]
        [InlineData(ApiErrorCode.PaymentRefundNotAllowed, 409)]
        [InlineData(ApiErrorCode.PayoutAlreadySucceeded, 409)]
        [InlineData(ApiErrorCode.PayoutAttemptInProgress, 409)]
        [InlineData(ApiErrorCode.PayoutOutcomeUnconfirmed, 409)]
        public async Task ResolveAsync_WhenBusinessError_ReturnsMappedFailure(
            ApiErrorCode code, int status)
        {
            FakeService service = new FakeService { Error = new BusinessException(code) };

            ObjectResult result = Assert.IsType<ObjectResult>(
                await CreateController(service).ResolveAsync(
                    Guid.NewGuid(), new IssueResolutionRequest { Resolution = "refund_buyer" },
                    CancellationToken.None));

            Assert.Equal(status, result.StatusCode);
            Assert.Equal((int)code, Assert.IsType<ApiFailureResponse>(result.Value).Code);
        }

        [Fact]
        public async Task ResolveAsync_WhenNoStaffIdentity_DoesNotCallService()
        {
            FakeService service = new FakeService();
            IssueResolutionController controller = CreateController(
                service, new FakeStaffIdentity { ActorId = null });

            ObjectResult result = Assert.IsType<ObjectResult>(
                await controller.ResolveAsync(Guid.NewGuid(),
                    new IssueResolutionRequest { Resolution = "release_seller" },
                    CancellationToken.None));

            Assert.Equal(403, result.StatusCode);
            Assert.Equal((int)ApiErrorCode.AccessDenied,
                Assert.IsType<ApiFailureResponse>(result.Value).Code);
            Assert.Null(service.Resolution);
        }

        [Fact]
        public async Task ResolveAsync_WhenSystemFails_LogsOnceAndRetainsInnerException()
        {
            InvalidOperationException original = new InvalidOperationException("audit unavailable");
            FakeService service = new FakeService { Error = original };
            RecordingLogger logger = new RecordingLogger();

            RequestProcessingException wrapper = await Assert.ThrowsAsync<RequestProcessingException>(
                async () => await CreateController(service, logger: logger).ResolveAsync(
                    Guid.NewGuid(), new IssueResolutionRequest { Resolution = "release_seller" },
                    CancellationToken.None));

            Assert.Same(original, wrapper.InnerException);
            Assert.Equal(1, logger.Errors);
        }

        [Fact]
        public async Task ResolveAsync_WhenRequestCancelled_PropagatesWithoutLogging()
        {
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            RecordingLogger logger = new RecordingLogger();
            FakeService service = new FakeService
            {
                Error = new OperationCanceledException(cancellation.Token)
            };

            await Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await CreateController(service, logger: logger).ResolveAsync(
                    Guid.NewGuid(), new IssueResolutionRequest { Resolution = "release_seller" },
                    cancellation.Token));
            Assert.Equal(0, logger.Errors);
        }

        private static IssueResolutionController CreateController(
            FakeService service, FakeStaffIdentity? identity = null, RecordingLogger? logger = null)
        {
            IssueResolutionController controller = new IssueResolutionController(
                service, identity ?? new FakeStaffIdentity(), logger ?? new RecordingLogger());
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        new[] { new Claim(ClaimTypes.NameIdentifier, "member-id") }, "Cookies"))
                }
            };
            controller.HttpContext.Request.Headers["X-Correlation-Id"] = Guid.NewGuid().ToString("D");
            return controller;
        }

        private static OrderResponse SampleOrder(Guid orderId)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            return new OrderResponse
            {
                Id = orderId,
                ProductId = Guid.NewGuid(),
                OrderNumber = "SUR-TEST",
                ViewerRole = "staff",
                Status = "issue_open",
                CreatedAt = now,
                UpdatedAt = now,
                Agreement = null!,
                Shipment = new OrderShipmentResponse(),
                RefundPending = false,
                AllowedActions = Array.Empty<string>()
            };
        }

        private sealed class FakeService : IIssueResolutionService
        {
            public OrderResponse Result { get; set; } = null!;
            public Exception? Error { get; set; }
            public string? Resolution { get; private set; }
            public string? ActorId { get; private set; }

            public Task<OrderResponse> ResolveAsync(
                Guid orderId, string resolution, string actorId, Guid correlationId,
                CancellationToken cancellationToken)
            {
                Resolution = resolution;
                ActorId = actorId;
                if (Error != null)
                {
                    throw Error;
                }

                return Task.FromResult(Result);
            }
        }

        private sealed class FakeStaffIdentity : IStaffIssueResolutionIdentity
        {
            public string? ActorId { get; set; } = "staff-42";

            public Task<string?> GetActorIdAsync(HttpContext context, CancellationToken cancellationToken)
            {
                return Task.FromResult(ActorId);
            }
        }

        private sealed class RecordingLogger : ILogger<IssueResolutionController>
        {
            public int Errors { get; private set; }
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
                }
            }
        }
    }
}
