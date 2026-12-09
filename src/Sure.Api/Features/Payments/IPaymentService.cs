namespace Sure.Api.Features.Payments
{
    public interface IPaymentService
    {
        Task<PaymentCreateResult> CreateAsync(Guid orderId, Guid memberId, Guid idempotencyKey,
            string? method, CancellationToken cancellationToken);

        Task<PaymentActionResponse> GetAsync(Guid orderId, Guid paymentId, Guid memberId,
            CancellationToken cancellationToken);
    }
}
