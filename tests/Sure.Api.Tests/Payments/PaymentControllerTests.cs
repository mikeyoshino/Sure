using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Payments;

namespace Sure.Api.Tests.Payments
{
    public sealed class PaymentControllerTests
    {
        [Fact]
        public async Task CreateAsync_WhenGatewayIsPreparing_ReturnsAcceptedEnvelope()
        {
            Guid orderId = Guid.NewGuid();
            Guid memberId = Guid.NewGuid();
            PaymentActionResponse response = new PaymentActionResponse(
                new PaymentSummaryResponse(Guid.NewGuid(), "card", "pending", 100, "THB", null, null, null),
                null, 5);
            FakePaymentService service = new FakePaymentService(response);
            PaymentsController controller = CreateController(service, memberId);

            IActionResult result = await controller.CreateAsync(orderId,
                new CreatePaymentRequest { Method = "card" }, Guid.NewGuid().ToString(),
                CancellationToken.None);

            ObjectResult action = Assert.IsType<ObjectResult>(result);
            Assert.Equal(202, action.StatusCode);
            Assert.Same(response, Assert.IsType<ApiSuccessResponse<PaymentActionResponse>>(action.Value).Data);
        }

        [Fact]
        public async Task GetAsync_WhenPaymentIsNotFound_ReturnsBusinessEnvelope()
        {
            FakePaymentService service = new FakePaymentService(null);
            PaymentsController controller = CreateController(service, Guid.NewGuid());

            IActionResult result = await controller.GetAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None);

            ObjectResult action = Assert.IsType<ObjectResult>(result);
            Assert.Equal(404, action.StatusCode);
            Assert.Equal((int)ApiErrorCode.PaymentNotFound,
                Assert.IsType<ApiFailureResponse>(action.Value).Code);
        }

        [Fact]
        public async Task GetAsync_WhenDependencyThrows_PreservesInnerException()
        {
            Exception failure = new InvalidOperationException("db unavailable");
            FakePaymentService service = new FakePaymentService(null, failure);
            PaymentsController controller = CreateController(service, Guid.NewGuid());

            RequestProcessingException wrapper = await Assert.ThrowsAsync<RequestProcessingException>(
                async () => await controller.GetAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None));

            Assert.Same(failure, wrapper.InnerException);
        }

        [Fact]
        public async Task GetAsync_WhenRequestCancelled_PropagatesCancellation()
        {
            using CancellationTokenSource source = new CancellationTokenSource();
            source.Cancel();
            FakePaymentService service = new FakePaymentService(null, new OperationCanceledException());
            PaymentsController controller = CreateController(service, Guid.NewGuid());

            await Assert.ThrowsAsync<OperationCanceledException>(
                async () => await controller.GetAsync(Guid.NewGuid(), Guid.NewGuid(), source.Token));
        }

        [Fact]
        public async Task CreateAsync_WhenMemberIsSuspended_ReturnsAccountUnavailable()
        {
            PaymentsController controller = CreateController(
                new FakePaymentService(new PaymentActionResponse(
                    new PaymentSummaryResponse(Guid.NewGuid(), "card", "pending", 1000, "THB",
                        null, null, null), null, 5)),
                Guid.NewGuid(), "suspended");

            IActionResult result = await controller.CreateAsync(Guid.NewGuid(),
                new CreatePaymentRequest { Method = "card" }, Guid.NewGuid().ToString(),
                CancellationToken.None);

            ObjectResult action = Assert.IsType<ObjectResult>(result);
            Assert.Equal(403, action.StatusCode);
            Assert.Equal((int)ApiErrorCode.AccountUnavailable,
                Assert.IsType<ApiFailureResponse>(action.Value).Code);
        }

        private static PaymentsController CreateController(
            FakePaymentService service, Guid memberId, string accountStatus = "active")
        {
            ClaimsIdentity identity = new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, memberId.ToString()) }, "test");
            PaymentsController controller = new PaymentsController(service,
                new CurrentMemberService(new FakeAccountStatusReader(accountStatus)),
                NullLogger<PaymentsController>.Instance);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        private sealed class FakeAccountStatusReader : IMemberAccountStatusReader
        {
            private readonly string _accountStatus;

            public FakeAccountStatusReader(string accountStatus)
            {
                _accountStatus = accountStatus;
            }

            public Task<string?> GetAccountStatusAsync(Guid memberId, CancellationToken cancellationToken)
            {
                return Task.FromResult<string?>(_accountStatus);
            }
        }

        private sealed class FakePaymentService : IPaymentService
        {
            private readonly PaymentActionResponse? _response;
            private readonly Exception? _failure;

            public FakePaymentService(PaymentActionResponse? response, Exception? failure = null)
            {
                _response = response;
                _failure = failure;
            }

            public Task<PaymentCreateResult> CreateAsync(
                Guid orderId, Guid memberId, Guid idempotencyKey, string? method,
                CancellationToken cancellationToken)
            {
                if (_failure != null)
                {
                    throw _failure;
                }

                if (_response == null)
                {
                    throw new BusinessException(ApiErrorCode.PaymentNotFound);
                }

                return Task.FromResult(new PaymentCreateResult(_response, 202));
            }

            public Task<PaymentActionResponse> GetAsync(
                Guid orderId, Guid paymentId, Guid memberId, CancellationToken cancellationToken)
            {
                if (_failure != null)
                {
                    throw _failure;
                }

                if (_response == null)
                {
                    throw new BusinessException(ApiErrorCode.PaymentNotFound);
                }

                return Task.FromResult(_response);
            }
        }
    }
}
