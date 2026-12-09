using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Members;

namespace Sure.Api.Tests.Auth
{
    public sealed class AuthControllerTests
    {
        [Fact]
        public async Task VerifyOtpAsync_WhenMemberIsReadyButNoDurableSessionProvider_RejectsSuccess()
        {
            MemberResponse member = new MemberResponse(
                Guid.NewGuid(), "Member", "+66812345678", DateTimeOffset.UtcNow,
                "active", "not_started", new SellerReadinessResponse(false,
                    new[] { (int)ApiErrorCode.SellerVerificationRequired }), null);
            FakeAuthFlowService flow = new FakeAuthFlowService(
                new AuthResultResponse("ready", member, null, null));
            AuthController controller = new AuthController(
                flow, new UnavailableMemberSessionService(),
                NullLogger<AuthController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext()
                }
            };

            RequestProcessingException exception =
                await Assert.ThrowsAsync<RequestProcessingException>(async () =>
                {
                    await controller.VerifyOtpAsync(
                        new OtpVerificationRequest
                        {
                            ChallengeId = "opaque",
                            Otp = "123456"
                        },
                        CancellationToken.None);
                });

            Assert.IsType<InvalidOperationException>(exception.InnerException);
        }

        [Theory]
        [InlineData(true, StatusCodes.Status201Created)]
        [InlineData(false, StatusCodes.Status200OK)]
        public async Task RegisterAsync_WhenMemberIsCreatedOrReused_ReturnsCorrectStatus(
            bool created, int expectedStatus)
        {
            MemberResponse member = new MemberResponse(
                Guid.NewGuid(), "Member", "+66812345678", DateTimeOffset.UtcNow,
                "active", "not_started", new SellerReadinessResponse(false,
                    new[] { (int)ApiErrorCode.SellerVerificationRequired }), null);
            FakeAuthFlowService flow = new FakeAuthFlowService(
                new AuthResultResponse("ready", member, null, null))
            {
                Registration = new RegistrationResult(member, created)
            };
            AuthController controller = new AuthController(
                flow, new AcceptingTestSessionService(),
                NullLogger<AuthController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext()
                }
            };

            ObjectResult result = Assert.IsAssignableFrom<ObjectResult>(
                await controller.RegisterAsync(
                    new RegistrationRequest
                    {
                        RegistrationToken = "opaque",
                        DisplayName = "Member",
                        AcceptTerms = true,
                        TermsVersion = "v1",
                        PrivacyNoticeVersion = "v1"
                    }, CancellationToken.None));

            Assert.Equal(expectedStatus, result.StatusCode);
            ApiSuccessResponse<MemberResponse> envelope =
                Assert.IsType<ApiSuccessResponse<MemberResponse>>(result.Value);
            Assert.Equal(member.Id, envelope.Data.Id);
        }

        [Theory]
        [InlineData(true, ApiErrorCode.OtpResendTooSoon, 31)]
        [InlineData(false, ApiErrorCode.OtpAttemptsExceeded, 11)]
        public async Task OtpAsync_WhenThrottled_PreservesRetryAfter(
            bool requestOtp, ApiErrorCode code, int expectedSeconds)
        {
            BusinessException throttled = new BusinessException(
                code, TimeSpan.FromSeconds(expectedSeconds - 0.1));
            FakeAuthFlowService flow = new FakeAuthFlowService(
                new AuthResultResponse("complete_profile", null, "continuation", DateTimeOffset.UtcNow))
            {
                Error = throttled
            };
            AuthController controller = new AuthController(
                flow, new UnavailableMemberSessionService(),
                NullLogger<AuthController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext()
                }
            };

            IActionResult action;
            if (requestOtp)
            {
                action = await controller.RequestOtpAsync(
                    new OtpRequest
                    {
                        PhoneNumber = "0812345678",
                        PrivacyNoticeVersion = "v1"
                    }, CancellationToken.None);
            }
            else
            {
                action = await controller.VerifyOtpAsync(
                    new OtpVerificationRequest
                    {
                        ChallengeId = "opaque",
                        Otp = "123456"
                    }, CancellationToken.None);
            }

            ObjectResult result = Assert.IsType<ObjectResult>(action);
            Assert.Equal(StatusCodes.Status429TooManyRequests, result.StatusCode);
            ApiFailureResponse failure = Assert.IsType<ApiFailureResponse>(result.Value);
            Assert.Equal((int)code, failure.Code);
            Assert.Equal(expectedSeconds.ToString(),
                controller.Response.Headers.RetryAfter.ToString());
        }

        private sealed class FakeAuthFlowService : IAuthFlowService
        {
            private readonly AuthResultResponse _result;

            public FakeAuthFlowService(AuthResultResponse result)
            {
                _result = result;
            }

            public RegistrationResult? Registration { get; set; }
            public Exception? Error { get; set; }

            public Task<OtpChallengeResponse> RequestOtpAsync(
                OtpRequest request, CancellationToken cancellationToken)
            {
                if (Error != null)
                {
                    throw Error;
                }

                throw new NotImplementedException();
            }

            public Task<AuthResultResponse> VerifyOtpAsync(
                OtpVerificationRequest request, CancellationToken cancellationToken)
            {
                if (Error != null)
                {
                    throw Error;
                }

                return Task.FromResult(_result);
            }

            public Task<RegistrationResult> RegisterAsync(
                RegistrationRequest request, CancellationToken cancellationToken)
            {
                return Task.FromResult(Registration!);
            }
        }

        private sealed class AcceptingTestSessionService : IMemberSessionService
        {
            public Task<bool> ValidateAsync(
                Guid memberId, string sessionId, CancellationToken cancellationToken)
            {
                return Task.FromResult(true);
            }

            public Task SignInAsync(
                HttpContext context, Guid memberId, CancellationToken cancellationToken)
            {
                return Task.CompletedTask;
            }

            public Task RevokeAsync(
                HttpContext context, CancellationToken cancellationToken)
            {
                return Task.CompletedTask;
            }
        }
    }
}
