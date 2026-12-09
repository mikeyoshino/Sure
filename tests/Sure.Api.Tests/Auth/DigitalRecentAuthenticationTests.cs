using System.Security.Claims;
using Sure.Api.Features.Auth;

namespace Sure.Api.Tests.Auth
{
    public sealed class DigitalRecentAuthenticationTests
    {
        [Fact]
        public void GetAuthenticatedAt_WithoutServerIssuedClaim_FailsClosed()
        {
            ClaimsPrincipal principal = new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())],
                    "Cookies"));
            Assert.Null(CurrentMember.GetAuthenticatedAt(principal));
        }

        [Fact]
        public void GetAuthenticatedAt_WithSignedSessionClaim_DoesNotUseRenewedCookieIssueTime()
        {
            DateTimeOffset login = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
            ClaimsPrincipal principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sure_auth_time", login.ToUnixTimeSeconds().ToString())], "Cookies"));
            Assert.Equal(login, CurrentMember.GetAuthenticatedAt(principal));
        }
    }
}
