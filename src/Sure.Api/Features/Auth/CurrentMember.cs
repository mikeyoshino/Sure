using System.Security.Claims;
using System.Globalization;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Auth
{
    public static class CurrentMember
    {
        public const string AuthenticationTimeClaim = "sure_auth_time";

        public static DateTimeOffset? GetAuthenticatedAt(ClaimsPrincipal principal)
        {
            if (principal.Identity?.IsAuthenticated != true ||
                !long.TryParse(principal.FindFirstValue(AuthenticationTimeClaim),
                    NumberStyles.None, CultureInfo.InvariantCulture, out long seconds))
            {
                return null;
            }
            try
            {
                return DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        public static Guid GetId(ClaimsPrincipal principal)
        {
            string? value = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (principal.Identity?.IsAuthenticated != true ||
                !Guid.TryParse(value, out Guid memberId) ||
                memberId == Guid.Empty)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            return memberId;
        }
    }
}
