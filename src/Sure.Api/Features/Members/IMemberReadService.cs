namespace Sure.Api.Features.Members
{
    public interface IMemberReadService
    {
        Task<MemberResponse> GetMemberAsync(Guid memberId, CancellationToken cancellationToken);
        Task<DashboardResponse> GetDashboardAsync(Guid memberId, CancellationToken cancellationToken);
        Task<BuyerDashboardResponse> GetBuyerDashboardAsync(
            Guid memberId, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }
}
