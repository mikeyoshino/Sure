using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Members;

namespace Sure.Api.Tests.Members
{
    public sealed class MemberEndpointTests
    {
        [Fact]
        public void CurrentMember_WhenClaimIsMissing_ReturnsAuthenticationRequired()
        {
            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                CurrentMember.GetId(new ClaimsPrincipal(new ClaimsIdentity()));
            });

            Assert.Equal(ApiErrorCode.AuthenticationRequired, exception.Code);
        }

        [Fact]
        public async Task GetMeAsync_WhenAuthenticated_ReturnsMemberObject()
        {
            Guid id = Guid.NewGuid();
            MemberResponse member = new MemberResponse(
                id, "Seller", "+66812345678", DateTimeOffset.UtcNow, "active",
                "not_started", new SellerReadinessResponse(false, new[] { 2001, 2002 }), null);
            FakeMemberReader reader = new FakeMemberReader(member);
            MembersController controller = CreateController(reader, id);

            OkObjectResult result = Assert.IsType<OkObjectResult>(
                await controller.GetMeAsync(CancellationToken.None));

            ApiSuccessResponse<MemberResponse> envelope =
                Assert.IsType<ApiSuccessResponse<MemberResponse>>(result.Value);
            Assert.Equal(id, envelope.Data.Id);
            Assert.Null(envelope.Data.ActiveBankAccount);
            Assert.Equal(new[] { 2001, 2002 }, envelope.Data.SellerReadiness.BlockingCodes);
            Assert.Equal(id, reader.LastMemberId);
        }

        [Fact]
        public async Task GetDashboardAsync_WhenMemberIsSuspended_ReturnsAccountUnavailable()
        {
            FakeMemberReader reader = new FakeMemberReader(null)
            {
                Error = new BusinessException(ApiErrorCode.AccountUnavailable)
            };
            MembersController controller = CreateController(reader, Guid.NewGuid());

            ObjectResult result = Assert.IsType<ObjectResult>(
                await controller.GetDashboardAsync(CancellationToken.None));

            Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
            ApiFailureResponse failure = Assert.IsType<ApiFailureResponse>(result.Value);
            Assert.Equal((int)ApiErrorCode.AccountUnavailable, failure.Code);
        }

        [Fact]
        public async Task GetMeAsync_WhenDependencyFails_WrapsOriginalException()
        {
            InvalidOperationException original = new InvalidOperationException("db down");
            FakeMemberReader reader = new FakeMemberReader(null) { Error = original };
            MembersController controller = CreateController(reader, Guid.NewGuid());

            RequestProcessingException exception =
                await Assert.ThrowsAsync<RequestProcessingException>(async () =>
                {
                    await controller.GetMeAsync(CancellationToken.None);
                });

            Assert.Same(original, exception.InnerException);
        }

        [Fact]
        public async Task GetMeAsync_WhenRequestCancelled_PropagatesCancellation()
        {
            using CancellationTokenSource source = new CancellationTokenSource();
            source.Cancel();
            FakeMemberReader reader = new FakeMemberReader(null)
            {
                Error = new OperationCanceledException(source.Token)
            };
            MembersController controller = CreateController(reader, Guid.NewGuid());

            await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            {
                await controller.GetMeAsync(source.Token);
            });
        }

        private static MembersController CreateController(FakeMemberReader reader, Guid id)
        {
            MembersController controller = new MembersController(reader, NullLogger<MembersController>.Instance);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(
                        new ClaimsIdentity(
                            new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) },
                            "Cookies"))
                }
            };
            return controller;
        }

        private sealed class FakeMemberReader : IMemberReadService
        {
            private readonly MemberResponse? _member;

            public FakeMemberReader(MemberResponse? member)
            {
                _member = member;
            }

            public Guid LastMemberId { get; private set; }
            public Exception? Error { get; set; }

            public Task<MemberResponse> GetMemberAsync(Guid memberId, CancellationToken cancellationToken)
            {
                LastMemberId = memberId;
                if (Error != null)
                {
                    throw Error;
                }

                return Task.FromResult(_member!);
            }

            public Task<DashboardResponse> GetDashboardAsync(Guid memberId, CancellationToken cancellationToken)
            {
                if (Error != null)
                {
                    throw Error;
                }

                throw new NotImplementedException();
            }
        }
    }
}
