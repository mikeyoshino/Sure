using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Sure.Api.Features.Auth
{
    public sealed class CookieSessionValidationEvents : CookieAuthenticationEvents
    {
        private readonly IMemberSessionService _sessions;

        public CookieSessionValidationEvents(IMemberSessionService sessions)
        {
            _sessions = sessions;
        }

        public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
        {
            string? memberClaim = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            string? sessionId = context.Principal?.FindFirstValue(ClaimTypes.Sid);

            if (!Guid.TryParse(memberClaim, out Guid memberId) ||
                memberId == Guid.Empty ||
                string.IsNullOrWhiteSpace(sessionId) ||
                sessionId.Length > 128)
            {
                context.RejectPrincipal();
                return;
            }

            bool active = await _sessions.ValidateAsync(
                memberId, sessionId, context.HttpContext.RequestAborted);
            if (!active)
            {
                context.RejectPrincipal();
            }
        }

        public override Task RedirectToLogin(
            RedirectContext<CookieAuthenticationOptions> context)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        public override Task RedirectToAccessDenied(
            RedirectContext<CookieAuthenticationOptions> context)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
    }
}
