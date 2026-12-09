namespace Sure.Api.Features.Deals
{
    public interface IDealService
    {
        Task<DealResponse> GetPublicAsync(string shareToken, CancellationToken cancellationToken);
    }
}
