namespace Sure.Api.Features.Orders
{
    public interface IOrderService
    {
        Task<CreateOrderResult> CreateAsync(
            Guid memberId, CreateOrderRequest request, CancellationToken cancellationToken);

        Task<OrderListResponse> ListAsync(
            Guid memberId, string role, string? status, int? limit,
            string? cursor, CancellationToken cancellationToken);
        Task<OrderListResponse> ListFilteredAsync(
            Guid memberId, string role, string? status, string? productType,
            string? deliveryStatus, int? limit, string? cursor,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        Task<OrderResponse> GetByIdAsync(
            Guid memberId, Guid orderId, CancellationToken cancellationToken);
        Task<OrderResponse> GetByIdWithAuthenticationAsync(
            Guid memberId, Guid orderId, DateTimeOffset? authenticatedAt,
            CancellationToken cancellationToken)
        {
            return GetByIdAsync(memberId, orderId, cancellationToken);
        }
    }
}
