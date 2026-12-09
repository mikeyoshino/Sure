using System.Text.Json.Serialization;
using Sure.Api.Features.Deals;

namespace Sure.Api.Features.Products
{
    public sealed class ProductUpdateRequest
    {
        [JsonRequired]
        public int ExpectedRevision { get; set; }
        public string? ProductType { get; set; }
        public DigitalDetailsRequest? DigitalDetails { get; set; }
        [JsonRequired]
        public string? Title { get; set; }
        [JsonRequired]
        public string? Description { get; set; }
        [JsonRequired]
        public string? Condition { get; set; }
        [JsonRequired]
        public bool? HasDefects { get; set; }
        [JsonRequired]
        public string? DefectsDescription { get; set; }
        [JsonRequired]
        public Guid[] DefectPhotoIds { get; set; } = null!;
        [JsonRequired]
        public long? ItemPriceMinor { get; set; }
        [JsonRequired]
        public long? ShippingFeeMinor { get; set; }
    }

    public sealed class DigitalDetailsRequest
    {
        public string? DigitalCategory { get; set; }
        public Guid? GameId { get; set; }
    }

    public sealed class DigitalDetailsResponse
    {
        public string? DigitalCategory { get; init; }
        public Guid? GameId { get; init; }
        public string? GameName { get; init; }
    }

    public sealed class DigitalDeliveryDraftStatusResponse
    {
        public required bool HasContent { get; init; }
        public int? PayloadVersion { get; init; }
        public DateTimeOffset? UpdatedAt { get; init; }
    }

    public sealed class DigitalDeliveryDraftRequest
    {
        [JsonRequired]
        public int ExpectedRevision { get; set; }
        [JsonRequired]
        public string? Content { get; set; }
    }

    public sealed class DigitalDeliveryDraftMutationResponse
    {
        public required Guid ProductId { get; init; }
        public required int Revision { get; init; }
        public required DigitalDeliveryDraftStatusResponse DigitalDeliveryDraft { get; init; }
    }

    public sealed class ExpectedRevisionRequest
    {
        [JsonRequired]
        public int ExpectedRevision { get; set; }
    }

    public sealed class ProductPhotoUpdateRequest
    {
        [JsonRequired]
        public int ExpectedRevision { get; set; }
        [JsonRequired]
        public string? Caption { get; set; }
        [JsonRequired]
        public bool IsDefect { get; set; }
    }

    public sealed class ProductPhotoOrderRequest
    {
        [JsonRequired]
        public int ExpectedRevision { get; set; }
        [JsonRequired]
        public Guid[] PhotoIds { get; set; } = null!;
    }

    public sealed class PublicSellerResponse
    {
        public required string DisplayName { get; init; }
        public required string VerificationStatus { get; init; }
    }

    public sealed class PhotoResponse
    {
        public required Guid Id { get; init; }
        public required string Url { get; init; }
        public required int SortOrder { get; init; }
        public string? Caption { get; init; }
        public required bool IsDefect { get; init; }
    }

    public sealed class ProductResponse
    {
        public required Guid Id { get; init; }
        public string ProductType { get; init; } = "physical";
        public DigitalDetailsResponse? DigitalDetails { get; init; }
        public DigitalDeliveryDraftStatusResponse? DigitalDeliveryDraft { get; init; }
        public required int Revision { get; init; }
        public required string Status { get; init; }
        public string? Title { get; init; }
        public string? Description { get; init; }
        public string? Condition { get; init; }
        public bool? HasDefects { get; init; }
        public string? DefectsDescription { get; init; }
        public long? ItemPriceMinor { get; init; }
        public long? ShippingFeeMinor { get; init; }
        public required string Currency { get; init; }
        public required int InspectionHours { get; init; }
        public required PhotoResponse[] Photos { get; init; }
        public QuoteAmounts? Amounts { get; init; }
        public string? ShareUrl { get; init; }
        public required PublicSellerResponse Seller { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }
        public required DateTimeOffset UpdatedAt { get; init; }
    }

    public sealed class ProductListItemResponse
    {
        public required Guid Id { get; init; }
        public string ProductType { get; init; } = "physical";
        public DigitalDetailsResponse? DigitalDetails { get; init; }
        public required int Revision { get; init; }
        public required string Status { get; init; }
        public string? Title { get; init; }
        public string? CoverPhotoUrl { get; init; }
        public long? ItemPriceMinor { get; init; }
        public required string Currency { get; init; }
        public string? ShareUrl { get; init; }
        public required DateTimeOffset UpdatedAt { get; init; }
    }

    public sealed class ProductListResponse
    {
        public required ProductListItemResponse[] Items { get; init; }
        public string? NextCursor { get; init; }
    }

    public sealed class PhotoMutationResponse
    {
        public required Guid ProductId { get; init; }
        public required int Revision { get; init; }
        public required PhotoResponse[] Photos { get; init; }
    }

    public sealed class PublishResponse
    {
        public required Guid ProductId { get; init; }
        public required int Revision { get; init; }
        public required string Status { get; init; }
        public required string ShareToken { get; init; }
        public required string ShareUrl { get; init; }
        public required bool CanCheckout { get; init; }
        public int? CheckoutBlockCode { get; init; }
    }
}
