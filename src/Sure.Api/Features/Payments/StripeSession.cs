namespace Sure.Api.Features.Payments
{
    public sealed class StripeSession
    {
        public string Id { get; }
        public Guid PaymentId { get; }
        public Guid OrderId { get; }
        public string Method { get; }
        public long AmountMinor { get; }
        public string Currency { get; }
        public string PaymentStatus { get; }
        public string Status { get; }
        public string? Url { get; }
        public DateTimeOffset ExpiresAt { get; }
        public bool VerifiedReceipt { get; }
        public long AmountReceived { get; }
        public long RefundedMinor { get; }
        public bool ConfirmedFailure { get; }
        public bool VerifiedFullRefund { get; }

        public StripeSession(string id, Guid paymentId, Guid orderId, string method, long amountMinor,
            string currency, string paymentStatus, string status, string? url, DateTimeOffset expiresAt,
            bool verifiedReceipt, long amountReceived, long refundedMinor,
            bool confirmedFailure = false, bool verifiedFullRefund = false)
        {
            Id = id;
            PaymentId = paymentId;
            OrderId = orderId;
            Method = method;
            AmountMinor = amountMinor;
            Currency = currency;
            PaymentStatus = paymentStatus;
            Status = status;
            Url = url;
            ExpiresAt = expiresAt;
            VerifiedReceipt = verifiedReceipt;
            AmountReceived = amountReceived;
            RefundedMinor = refundedMinor;
            ConfirmedFailure = confirmedFailure;
            VerifiedFullRefund = verifiedFullRefund;
        }
    }

    public interface IStripeGateway
    {
        Task<StripeSession> CreateSessionAsync(
            Persistence.Payment payment, DateTimeOffset expiresAt, CancellationToken cancellationToken);

        Task<StripeSession> GetSessionAsync(string sessionId, CancellationToken cancellationToken);

        Task<StripeSession> GetSessionForRefundAsync(string refundId, CancellationToken cancellationToken);
    }
}
