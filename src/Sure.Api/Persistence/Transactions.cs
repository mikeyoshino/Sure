namespace Sure.Api.Persistence
{
    public sealed class Payment
    {
        public Guid Id { get; set; }
        public Guid OrderId { get; set; }
        public string Provider { get; set; } = null!;
        public string? ProviderPaymentId { get; set; }
        public string IdempotencyKey { get; set; } = null!;
        public string Method { get; set; } = null!;
        public long AmountMinor { get; set; }
        public string Currency { get; set; } = "THB";
        public string Status { get; set; } = null!;
        public DateTimeOffset? PaidAt { get; set; }
        public DateTimeOffset? RefundedAt { get; set; }
        public DateTimeOffset? AppliedAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class Payout
    {
        public Guid Id { get; set; }
        public Guid OrderId { get; set; }
        public Guid SellerBankAccountId { get; set; }
        public string Provider { get; set; } = null!;
        public long AmountMinor { get; set; }
        public string Currency { get; set; } = "THB";
        public string IdempotencyKey { get; set; } = null!;
        public string? ProviderTransferId { get; set; }
        public string Status { get; set; } = null!;
        public DateTimeOffset? PaidAt { get; set; }
        public string? FailureReason { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }
}
