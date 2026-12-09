using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Orders;

namespace Sure.Api.Tests.Orders
{
    public sealed class OrderControllerTests
    {
        [Fact]
        public async Task GetByIdAsync_WhenOrderDoesNotBelongToMember_ReturnsOrderNotFound()
        {
            FakeOrders service = new FakeOrders();
            service.Error = new BusinessException(ApiErrorCode.OrderNotFound);
            OrdersController controller = CreateController(service);

            ObjectResult result = Assert.IsType<ObjectResult>(
                await controller.GetByIdAsync(Guid.NewGuid(), CancellationToken.None));

            Assert.Equal(404, result.StatusCode);
            Assert.Equal((int)ApiErrorCode.OrderNotFound,
                Assert.IsType<ApiFailureResponse>(result.Value).Code);
        }

        [Fact]
        public async Task GetByIdAsync_WhenUnexpectedError_WrapsOriginalException()
        {
            FakeOrders service = new FakeOrders();
            InvalidOperationException original = new InvalidOperationException("db failed");
            service.Error = original;
            RecordingLogger logger = new RecordingLogger();
            OrdersController controller = CreateController(service, logger);

            RequestProcessingException wrapper = await Assert.ThrowsAsync<RequestProcessingException>(
                async () => await controller.GetByIdAsync(Guid.NewGuid(), CancellationToken.None));

            Assert.Same(original, wrapper.InnerException);
            Assert.Equal(1, logger.Errors);
            Assert.Same(original, logger.LastException);
        }

        [Fact]
        public async Task GetByIdAsync_WhenRequestCancelled_PropagatesCancellation()
        {
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            FakeOrders service = new FakeOrders();
            service.Error = new OperationCanceledException(cancellation.Token);

            await Assert.ThrowsAsync<OperationCanceledException>(
                async () => await CreateController(service).GetByIdAsync(Guid.NewGuid(), cancellation.Token));
        }

        [Fact]
        public async Task GetByIdAsync_WhenAuthorized_ReturnsSuccessfulObjectEnvelope()
        {
            FakeOrders service = new FakeOrders { Order = SampleOrder() };

            OkObjectResult result = Assert.IsType<OkObjectResult>(
                await CreateController(service).GetByIdAsync(
                    service.Order.Id, CancellationToken.None));

            ApiSuccessResponse<OrderResponse> envelope =
                Assert.IsType<ApiSuccessResponse<OrderResponse>>(result.Value);
            Assert.True(envelope.Success);
            Assert.Equal(service.Order.Id, envelope.Data.Id);
        }

        [Theory]
        [InlineData(true, 201)]
        [InlineData(false, 200)]
        public async Task CreateAsync_WhenServiceReturnsOrder_UsesCreatedOrRetryStatus(
            bool created, int expectedStatus)
        {
            FakeOrders service = new FakeOrders { Order = SampleOrder(), Created = created };
            CreateOrderRequest request = new CreateOrderRequest();

            IActionResult action = await CreateController(service).CreateAsync(
                request, CancellationToken.None);

            ObjectResult result = Assert.IsAssignableFrom<ObjectResult>(action);
            Assert.Equal(expectedStatus, result.StatusCode);
            Assert.Equal(service.Order.Id,
                Assert.IsType<ApiSuccessResponse<OrderResponse>>(result.Value).Data.Id);
        }

        [Fact]
        public async Task ListAsync_WhenEmpty_ReturnsItemsArrayInsideEnvelope()
        {
            MyOrdersController controller = new MyOrdersController(
                new FakeOrders(), NullLogger<MyOrdersController>.Instance);
            controller.ControllerContext = CreateController(new FakeOrders()).ControllerContext;

            OkObjectResult result = Assert.IsType<OkObjectResult>(
                await controller.ListAsync("buyer", null, null, null, CancellationToken.None));

            OrderListResponse data = Assert.IsType<ApiSuccessResponse<OrderListResponse>>(
                result.Value).Data;
            Assert.Empty(data.Items);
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
                Status = "awaiting_payment",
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
                        Seller = new Sure.Api.Features.Products.PublicSellerResponse
                        {
                            DisplayName = "Test",
                            VerificationStatus = "verified"
                        },
                        Photos = Array.Empty<Sure.Api.Features.Products.PhotoResponse>()
                    },
                    Amounts = new QuoteAmounts(100, 0, 2, 0, 102, 100),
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

        private static OrdersController CreateController(
            FakeOrders service, ILogger<OrdersController>? logger = null)
        {
            OrdersController controller = new OrdersController(
                service, logger ?? NullLogger<OrdersController>.Instance);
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

        private sealed class RecordingLogger : ILogger<OrdersController>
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

        private sealed class FakeOrders : IOrderService
        {
            public Exception? Error { get; set; }
            public OrderResponse? Order { get; set; }
            public bool Created { get; set; }

            public Task<OrderResponse> GetByIdAsync(
                Guid memberId, Guid orderId, CancellationToken cancellationToken)
            {
                if (Error != null)
                {
                    throw Error;
                }

                return Task.FromResult(Order
                    ?? throw new InvalidOperationException("No fake response was configured."));
            }

            public Task<OrderListResponse> ListAsync(
                Guid memberId, string role, string? status, int? limit,
                string? cursor, CancellationToken cancellationToken)
            {
                return Task.FromResult(new OrderListResponse
                {
                    Items = Array.Empty<OrderListItemResponse>()
                });
            }

            public Task<CreateOrderResult> CreateAsync(
                Guid memberId, CreateOrderRequest request, CancellationToken cancellationToken)
            {
                return Task.FromResult(new CreateOrderResult(
                    Order ?? throw new InvalidOperationException("No fake response was configured."),
                    Created));
            }
        }
    }
}
