namespace Sure.Api.Persistence
{
    public sealed class Order
    {
        public Guid Id { get; set; }
        public string OrderNumber { get; set; } = null!;
        public Guid ProductId { get; set; }
        public Guid BuyerId { get; set; }
        public string Status { get; set; } = null!;
        public DateTimeOffset? ReservationExpiresAt { get; set; }
        public DateTimeOffset? BuyerConfirmedAt { get; set; }
        public DateTimeOffset? ReleaseEligibleAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class OrderAgreement
    {
        public Guid OrderId { get; set; }
        public int ProductRevision { get; set; }
        public string ProductSnapshot { get; set; } = null!;
        public string Currency { get; set; } = "THB";
        public long ItemPriceMinor { get; set; }
        public long ShippingFeeMinor { get; set; }
        public long BuyerFeeMinor { get; set; }
        public long SellerFeeMinor { get; set; }
        public int InspectionHours { get; set; }
        public string TermsVersion { get; set; } = null!;
        public DateTimeOffset AgreedAt { get; set; }
    }

    public sealed class OrderShipment
    {
        public Guid OrderId { get; set; }
        public string RecipientName { get; set; } = null!;
        public string RecipientPhoneE164 { get; set; } = null!;
        public string RecipientAddress { get; set; } = null!;
        public string? Carrier { get; set; }
        public string? TrackingNumber { get; set; }
        public DateTimeOffset? ShippedAt { get; set; }
        public DateTimeOffset? DeliveredAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class OrderIssue
    {
        public Guid OrderId { get; set; }
        public string Description { get; set; } = null!;
        public string? Resolution { get; set; }
        public DateTimeOffset OpenedAt { get; set; }
        public DateTimeOffset? ResolvedAt { get; set; }
    }
}
