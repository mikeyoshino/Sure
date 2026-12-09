using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Persistence;
using Sure.Api.Persistence.Development;

namespace Sure.Api.Features.Auth.Development
{
    public sealed class DevelopmentMemberSessionService : IMemberSessionService
    {
        private readonly DevelopmentAuthDbContext _database;
        private readonly SureDbContext _members;
        private readonly TimeProvider _clock;

        public DevelopmentMemberSessionService(
            DevelopmentAuthDbContext database,
            SureDbContext members,
            TimeProvider clock)
        {
            _database = database;
            _members = members;
            _clock = clock;
        }

        public async Task<bool> ValidateAsync(
            Guid memberId, string sessionId, CancellationToken cancellationToken)
        {
            if (memberId == Guid.Empty || sessionId == null ||
                sessionId.Length != 43)
            {
                return false;
            }
            string hash = DevelopmentAuthFlowService.Digest(sessionId);
            DateTimeOffset now = _clock.GetUtcNow();
            DevelopmentSession? session = await _database.Sessions.AsNoTracking()
                .SingleOrDefaultAsync(row => row.IdHash == hash &&
                    row.MemberId == memberId, cancellationToken);
            if (session == null || session.RevokedAt != null || session.ExpiresAt <= now)
            {
                return false;
            }
            string? status = await _members.Users.AsNoTracking()
                .Where(user => user.Id == memberId)
                .Select(user => user.AccountStatus)
                .SingleOrDefaultAsync(cancellationToken);
            if (status == null)
            {
                return false;
            }
            if (status != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }
            return true;
        }

        public async Task SignInAsync(
            HttpContext context, Guid memberId, CancellationToken cancellationToken)
        {
            string? status = await _members.Users.AsNoTracking()
                .Where(user => user.Id == memberId)
                .Select(user => user.AccountStatus)
                .SingleOrDefaultAsync(cancellationToken);
            if (status != "active")
            {
                if (status == null)
                {
                    throw new BusinessException(ApiErrorCode.AuthenticationRequired);
                }
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }
            DateTimeOffset now = _clock.GetUtcNow();
            DateTimeOffset expiresAt = now.AddHours(12);
            string id = DevelopmentAuthFlowService.NewOpaqueId();
            _database.Sessions.Add(new DevelopmentSession
            {
                IdHash = DevelopmentAuthFlowService.Digest(id),
                MemberId = memberId,
                CreatedAt = now,
                ExpiresAt = expiresAt
            });
            await _database.SaveChangesAsync(cancellationToken);
            ClaimsIdentity identity = new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, memberId.ToString()),
                    new Claim(ClaimTypes.Sid, id),
                    new Claim(CurrentMember.AuthenticationTimeClaim,
                        now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture))
                },
                CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                new AuthenticationProperties { IsPersistent = false, ExpiresUtc = expiresAt });
        }

        public async Task RevokeAsync(
            HttpContext context, CancellationToken cancellationToken)
        {
            string? memberClaim = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            string? sessionId = context.User.FindFirstValue(ClaimTypes.Sid);
            if (!Guid.TryParse(memberClaim, out Guid memberId) ||
                sessionId == null || sessionId.Length != 43)
            {
                return;
            }
            string hash = DevelopmentAuthFlowService.Digest(sessionId);
            DateTimeOffset now = _clock.GetUtcNow();
            await _database.Sessions
                .Where(row => row.IdHash == hash && row.MemberId == memberId &&
                    row.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(row => row.RevokedAt, now), cancellationToken);
        }
    }
}
