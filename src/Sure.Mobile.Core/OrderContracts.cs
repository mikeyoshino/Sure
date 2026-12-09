namespace Sure.Mobile.Core
{
    public sealed class OrderListResponse
    {
        public required OrderListItemResponse[] Items { get; set; }
        public string? NextCursor { get; set; }
    }

    public sealed class OrderRecipientRequest
    {
        public string Name { get; set; } = "";
        public string PhoneNumber { get; set; } = "";
        public string Address { get; set; } = "";
    }

    public sealed class RecipientResponse
    {
        public string Name { get; set; } = "";
        public string PhoneE164 { get; set; } = "";
        public string Address { get; set; } = "";
    }

    public sealed class OrderAgreementResponse
    {
        public int ProductRevision { get; set; }
        public required ProductSnapshotResponse Product { get; set; }
        public required AmountResponse Amounts { get; set; }
        public int InspectionHours { get; set; }
        public string TermsVersion { get; set; } = "";
        public string TermsUrl { get; set; } = "";
        public DateTimeOffset AgreedAt { get; set; }
    }

    public sealed class OrderShipmentResponse
    {
        public RecipientResponse? Recipient { get; set; }
        public string? Carrier { get; set; }
        public string? TrackingNumber { get; set; }
        public DateTimeOffset? ShippedAt { get; set; }
        public DateTimeOffset? DeliveredAt { get; set; }
    }

    public sealed class PaymentSummaryResponse
    {
        public Guid Id { get; set; }
        public string Method { get; set; } = "";
        public string Status { get; set; } = "";
        public long AmountMinor { get; set; }
        public string Currency { get; set; } = "";
        public DateTimeOffset? PaidAt { get; set; }
        public DateTimeOffset? AppliedAt { get; set; }
        public DateTimeOffset? RefundedAt { get; set; }
    }

    public sealed class OrderIssueResponse
    {
        public string Description { get; set; } = "";
        public DateTimeOffset OpenedAt { get; set; }
        public string? Resolution { get; set; }
        public DateTimeOffset? ResolvedAt { get; set; }
    }

    public sealed class PayoutSummaryResponse
    {
        public string Status { get; set; } = "";
        public long AmountMinor { get; set; }
        public string Currency { get; set; } = "";
        public DateTimeOffset? PaidAt { get; set; }
    }

    public sealed class OrderResponse
    {
        public required Guid Id { get; set; }
        public string OrderNumber { get; set; } = "";
        public Guid ProductId { get; set; }
        public string ViewerRole { get; set; } = "";
        public string ProductType { get; set; } = "physical";
        public string Status { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public DateTimeOffset? ReservationExpiresAt { get; set; }
        public DateTimeOffset? BuyerConfirmedAt { get; set; }
        public DateTimeOffset? ReleaseEligibleAt { get; set; }
        public required OrderAgreementResponse Agreement { get; set; }
        public OrderShipmentResponse? Shipment { get; set; }
        public DigitalDeliveryResponse? DigitalDelivery { get; set; }
        public DateTimeOffset? InspectionDeadlineAt { get; set; }
        public PaymentSummaryResponse? Payment { get; set; }
        public OrderIssueResponse? Issue { get; set; }
        public bool RefundPending { get; set; }
        public PayoutSummaryResponse? Payout { get; set; }
        public required string[] AllowedActions { get; set; }
    }

    public sealed class DigitalDeliveryResponse
    {
        public string Status { get; set; } = "";
        public DateTimeOffset? ReadyAt { get; set; }
        public DateTimeOffset? FirstRevealedAt { get; set; }
        public bool CanReveal { get; set; }
        public bool ReauthenticationRequired { get; set; }
    }

    public sealed class DigitalDeliveryRevealResponse
    {
        public Guid OrderId { get; set; }
        public string Content { get; set; } = "";
        public DateTimeOffset FirstRevealedAt { get; set; }
        public DateTimeOffset InspectionDeadlineAt { get; set; }
    }

    public sealed class PaymentNextActionResponse
    {
        public string Type { get; set; } = "";
        public string Url { get; set; } = "";
        public DateTimeOffset ExpiresAt { get; set; }
    }

    public sealed class PaymentActionResponse
    {
        public required PaymentSummaryResponse Payment { get; set; }
        public PaymentNextActionResponse? NextAction { get; set; }
        public int? RetryAfterSeconds { get; set; }
    }
}
