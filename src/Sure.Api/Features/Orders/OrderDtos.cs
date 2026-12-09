using System.Text.Json.Serialization;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Products;

namespace Sure.Api.Features.Orders
{
    public sealed class CreateOrderRequest
    {
        [JsonRequired]
        public string? QuoteToken { get; set; }
        public RecipientRequest? Recipient { get; set; }
        [JsonRequired]
        public bool? AgreementAccepted { get; set; }
    }

    public sealed class RecipientRequest
    {
        [JsonRequired]
        public string? Name { get; set; }
        [JsonRequired]
        public string? PhoneNumber { get; set; }
        [JsonRequired]
        public string? Address { get; set; }
    }

    public sealed class RecipientResponse
    {
        public required string Name { get; init; }
        public required string PhoneE164 { get; init; }
        public required string Address { get; init; }
    }

    public sealed class OrderAgreementResponse
    {
        public required int ProductRevision { get; init; }
        public required ProductSnapshotResponse Product { get; init; }
        public required QuoteAmounts Amounts { get; init; }
        public required int InspectionHours { get; init; }
        public required string TermsVersion { get; init; }
        public required string TermsUrl { get; init; }
        public required DateTimeOffset AgreedAt { get; init; }
    }

    public sealed class OrderShipmentResponse
    {
        public RecipientResponse? Recipient { get; init; }
        public string? Carrier { get; init; }
        public string? TrackingNumber { get; init; }
        public DateTimeOffset? ShippedAt { get; init; }
        public DateTimeOffset? DeliveredAt { get; init; }
    }

    public sealed class PaymentSummaryResponse
    {
        public required Guid Id { get; init; }
        public required string Method { get; init; }
        public required string Status { get; init; }
        public required long AmountMinor { get; init; }
        public required string Currency { get; init; }
        public DateTimeOffset? PaidAt { get; init; }
        public DateTimeOffset? AppliedAt { get; init; }
        public DateTimeOffset? RefundedAt { get; init; }
    }

    public sealed class DigitalDeliveryResponse
    {
        public required string Status { get; init; }
        public DateTimeOffset? ReadyAt { get; init; }
        public DateTimeOffset? FirstRevealedAt { get; init; }
        public required bool CanReveal { get; set; }
        public required bool ReauthenticationRequired { get; set; }
    }

    public sealed class DigitalDeliveryRevealRequest
    {
        [JsonRequired]
        public bool? AcknowledgeInspectionStart { get; set; }
    }

    public sealed class DigitalDeliveryRevealResponse
    {
        public required Guid OrderId { get; init; }
        public required string Content { get; init; }
        public required DateTimeOffset FirstRevealedAt { get; init; }
        public required DateTimeOffset InspectionDeadlineAt { get; init; }
    }

    public sealed class IssueResponse
    {
        public required string Description { get; init; }
        public required DateTimeOffset OpenedAt { get; init; }
        public string? Resolution { get; init; }
        public DateTimeOffset? ResolvedAt { get; init; }
    }

    public sealed class PayoutSummaryResponse
    {
        public required string Status { get; init; }
        public required long AmountMinor { get; init; }
        public required string Currency { get; init; }
        public DateTimeOffset? PaidAt { get; init; }
    }

    public sealed class OrderResponse
    {
        public required Guid Id { get; init; }
        public required string OrderNumber { get; init; }
        public required Guid ProductId { get; init; }
        public required string ViewerRole { get; init; }
        public required string Status { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }
        public required DateTimeOffset UpdatedAt { get; init; }
        public DateTimeOffset? ReservationExpiresAt { get; init; }
        public DateTimeOffset? BuyerConfirmedAt { get; init; }
        public DateTimeOffset? ReleaseEligibleAt { get; init; }
        public required OrderAgreementResponse Agreement { get; init; }
        public OrderShipmentResponse? Shipment { get; init; }
        public DigitalDeliveryResponse? DigitalDelivery { get; init; }
        public DateTimeOffset? InspectionDeadlineAt { get; init; }
        public PaymentSummaryResponse? Payment { get; init; }
        public IssueResponse? Issue { get; init; }
        public required bool RefundPending { get; init; }
        public PayoutSummaryResponse? Payout { get; init; }
        public required string[] AllowedActions { get; init; }
    }

    public sealed class OrderListItemResponse
    {
        public required Guid Id { get; init; }
        public required string OrderNumber { get; init; }
        public required string ViewerRole { get; init; }
        public required string Status { get; init; }
        public required string Title { get; init; }
        public string? CoverPhotoUrl { get; init; }
        public string ProductType { get; init; } = "physical";
        public DigitalDetailsResponse? DigitalDetails { get; init; }
        public DigitalDeliveryResponse? DigitalDelivery { get; init; }
        public required long ItemPriceMinor { get; init; }
        public required long BuyerTotalMinor { get; init; }
        public required long SellerTotalMinor { get; init; }
        public required string Currency { get; init; }
        public string? PayoutStatus { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }
    }

    public sealed class OrderListResponse
    {
        public required OrderListItemResponse[] Items { get; init; }
        public string? NextCursor { get; init; }
    }

    public sealed class CreateOrderResult
    {
        public OrderResponse Order { get; }
        public bool Created { get; }

        public CreateOrderResult(OrderResponse order, bool created)
        {
            Order = order;
            Created = created;
        }
    }
}
