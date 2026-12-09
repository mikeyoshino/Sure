namespace Sure.Api.Features.Auth
{
    public interface IMemberSessionService
    {
        // Return false for revoked sessions; throw AccountUnavailable for suspended accounts.
        Task<bool> ValidateAsync(
            Guid memberId, string sessionId, CancellationToken cancellationToken);

        Task SignInAsync(
            HttpContext context, Guid memberId, CancellationToken cancellationToken);

        Task RevokeAsync(
            HttpContext context, CancellationToken cancellationToken);
    }

    public sealed class UnavailableMemberSessionService : IMemberSessionService
    {
        public Task<bool> ValidateAsync(
            Guid memberId, string sessionId, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException(
                "A durable, revocable member session store is required.");
        }

        public Task SignInAsync(
            HttpContext context, Guid memberId, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException(
                "A durable, revocable member session store is required.");
        }

        public Task RevokeAsync(
            HttpContext context, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException(
                "A durable, revocable member session store is required.");
        }
    }
}
