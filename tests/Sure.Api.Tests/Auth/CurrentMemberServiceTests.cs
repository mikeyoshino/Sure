using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;

namespace Sure.Api.Tests.Auth
{
    public sealed class CurrentMemberServiceTests
    {
        [Fact]
        public async Task GetRequiredAsync_WhenAuthenticatedAndActive_ReturnsDatabaseStatus()
        {
            Guid memberId = Guid.NewGuid();
            FakeAccountStatusReader reader = new FakeAccountStatusReader("active");
            ICurrentMemberService service = new CurrentMemberService(reader);
            ClaimsPrincipal principal = CreatePrincipal(
                memberId.ToString(), "suspended");

            CurrentMemberIdentity member = await service.GetRequiredAsync(
                principal, CancellationToken.None);

            Assert.Equal(memberId, member.Id);
            Assert.Equal("active", member.AccountStatus);
            Assert.Equal(memberId, reader.LastMemberId);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-a-uuid")]
        [InlineData("00000000-0000-0000-0000-000000000000")]
        public async Task GetRequiredAsync_WhenUuidClaimIsMissingOrInvalid_DoesNotQueryDatabase(
            string? claim)
        {
            FakeAccountStatusReader reader = new FakeAccountStatusReader("active");
            ICurrentMemberService service = new CurrentMemberService(reader);

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () =>
                {
                    await service.GetRequiredAsync(
                        CreatePrincipal(claim, null), CancellationToken.None);
                });

            Assert.Equal(ApiErrorCode.AuthenticationRequired, exception.Code);
            Assert.Equal(0, reader.ReadCount);
        }

        [Theory]
        [InlineData(null, ApiErrorCode.AuthenticationRequired)]
        [InlineData("suspended", ApiErrorCode.AccountUnavailable)]
        [InlineData("closed", ApiErrorCode.AccountUnavailable)]
        public async Task GetRequiredAsync_WhenMemberIsMissingOrInactive_FailsClosed(
            string? status, ApiErrorCode expected)
        {
            FakeAccountStatusReader reader = new FakeAccountStatusReader(status);
            ICurrentMemberService service = new CurrentMemberService(reader);

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () =>
                {
                    await service.GetRequiredAsync(
                        CreatePrincipal(Guid.NewGuid().ToString(), "active"),
                        CancellationToken.None);
                });

            Assert.Equal(expected, exception.Code);
        }

        [Fact]
        public async Task GetRequiredAsync_WhenRequestCancelled_ForwardsCancellation()
        {
            using CancellationTokenSource source = new CancellationTokenSource();
            FakeAccountStatusReader reader = new FakeAccountStatusReader("active");
            ICurrentMemberService service = new CurrentMemberService(reader);

            await service.GetRequiredAsync(
                CreatePrincipal(Guid.NewGuid().ToString(), null), source.Token);

            Assert.Equal(source.Token, reader.LastCancellationToken);
        }

        [Fact]
        public async Task GetRequiredAsync_WhenPrincipalIsUnauthenticated_DoesNotTrustUuidClaim()
        {
            FakeAccountStatusReader reader = new FakeAccountStatusReader("active");
            ICurrentMemberService service = new CurrentMemberService(reader);
            ClaimsPrincipal principal = new ClaimsPrincipal(
                new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())
                }));

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () =>
                {
                    await service.GetRequiredAsync(principal, CancellationToken.None);
                });

            Assert.Equal(ApiErrorCode.AuthenticationRequired, exception.Code);
            Assert.Equal(0, reader.ReadCount);
        }

        [Fact]
        public void Program_RegistersScopedCurrentMemberAndEfAccountReader()
        {
            using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((context, configuration) =>
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] = "Host=localhost;Database=sure_test"
                        });
                    });
                });
            using IServiceScope scope = factory.Services.CreateScope();

            Assert.IsType<CurrentMemberService>(
                scope.ServiceProvider.GetRequiredService<ICurrentMemberService>());
            Assert.IsType<EfMemberAccountStatusReader>(
                scope.ServiceProvider.GetRequiredService<IMemberAccountStatusReader>());
        }

        [Fact]
        public async Task GetRequiredAsync_WhenDatabaseFails_DoesNotMisclassifySystemError()
        {
            InvalidOperationException failure = new InvalidOperationException("db down");
            FakeAccountStatusReader reader = new FakeAccountStatusReader("active")
            {
                Error = failure
            };
            ICurrentMemberService service = new CurrentMemberService(reader);

            InvalidOperationException exception =
                await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                {
                    await service.GetRequiredAsync(
                        CreatePrincipal(Guid.NewGuid().ToString(), null),
                        CancellationToken.None);
                });

            Assert.Same(failure, exception);
        }

        private static ClaimsPrincipal CreatePrincipal(string? id, string? claimedStatus)
        {
            List<Claim> claims = new List<Claim>();
            if (id != null)
            {
                claims.Add(new Claim(ClaimTypes.NameIdentifier, id));
            }

            if (claimedStatus != null)
            {
                claims.Add(new Claim("accountStatus", claimedStatus));
            }

            return new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"));
        }

        private sealed class FakeAccountStatusReader : IMemberAccountStatusReader
        {
            private readonly string? _status;

            public FakeAccountStatusReader(string? status)
            {
                _status = status;
            }

            public Guid LastMemberId { get; private set; }
            public int ReadCount { get; private set; }
            public CancellationToken LastCancellationToken { get; private set; }
            public Exception? Error { get; set; }

            public Task<string?> GetAccountStatusAsync(
                Guid memberId, CancellationToken cancellationToken)
            {
                LastMemberId = memberId;
                LastCancellationToken = cancellationToken;
                ReadCount++;
                if (Error != null)
                {
                    throw Error;
                }

                return Task.FromResult(_status);
            }
        }
    }
}
