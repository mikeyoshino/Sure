namespace Sure.Api.Persistence
{
    public sealed class Game
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = null!;
        public string NormalizedName { get; set; } = null!;
        public string Status { get; set; } = "active";
        public Guid CreatedBy { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }

    public sealed class DigitalDeliveryPayload
    {
        public Guid Id { get; set; }
        public Guid ProductId { get; set; }
        public Guid? OrderId { get; set; }
        public int PayloadVersion { get; set; }
        public short CryptoVersion { get; set; }
        public string KmsKeyVersion { get; set; } = null!;
        public byte[]? WrappedDek { get; set; }
        public byte[]? Nonce { get; set; }
        public byte[]? Ciphertext { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset? PurgedAt { get; set; }
    }

    public sealed class DigitalFulfillment
    {
        public Guid OrderId { get; set; }
        public Guid PayloadId { get; set; }
        public DateTimeOffset? ReadyAt { get; set; }
        public DateTimeOffset? FirstRevealedAt { get; set; }
        public Guid? FirstRevealKey { get; set; }
        public DateTimeOffset? RetentionExpiresAt { get; set; }
    }
}
