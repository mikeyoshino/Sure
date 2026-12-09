using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Auth
{
    public sealed class CurrentMemberIdentity
    {
        public Guid Id { get; }
        public string AccountStatus { get; }

        public CurrentMemberIdentity(Guid id, string accountStatus)
        {
            Id = id;
            AccountStatus = accountStatus;
        }
    }

    public interface ICurrentMemberService
    {
        Task<CurrentMemberIdentity> GetRequiredAsync(
            ClaimsPrincipal principal,
            CancellationToken cancellationToken);
    }

    public interface IMemberAccountStatusReader
    {
        Task<string?> GetAccountStatusAsync(
            Guid memberId,
            CancellationToken cancellationToken);
    }

    public sealed class EfMemberAccountStatusReader : IMemberAccountStatusReader
    {
        private readonly SureDbContext _database;

        public EfMemberAccountStatusReader(SureDbContext database)
        {
            _database = database;
        }

        public async Task<string?> GetAccountStatusAsync(
            Guid memberId,
            CancellationToken cancellationToken)
        {
            return await _database.Users.AsNoTracking()
                .Where(user => user.Id == memberId)
                .Select(user => user.AccountStatus)
                .SingleOrDefaultAsync(cancellationToken);
        }
    }

    public sealed class CurrentMemberService : ICurrentMemberService
    {
        private readonly IMemberAccountStatusReader _accounts;

        public CurrentMemberService(IMemberAccountStatusReader accounts)
        {
            _accounts = accounts;
        }

        public async Task<CurrentMemberIdentity> GetRequiredAsync(
            ClaimsPrincipal principal,
            CancellationToken cancellationToken)
        {
            Guid memberId = CurrentMember.GetId(principal);
            string? status = await _accounts.GetAccountStatusAsync(
                memberId, cancellationToken);

            if (status == null)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            if (status != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            return new CurrentMemberIdentity(memberId, status);
        }
    }
}
