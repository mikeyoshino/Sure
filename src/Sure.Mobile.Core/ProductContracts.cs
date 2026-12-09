namespace Sure.Mobile.Core
{
    public sealed class ProductListResponse
    {
        public required ProductListItemResponse[] Items { get; set; }
        public required string? NextCursor { get; set; }
    }

    public sealed class ProductListItemResponse
    {
        public Guid Id { get; set; }
        public int Revision { get; set; }
        public string Status { get; set; } = "";
        public string ProductType { get; set; } = "physical";
        public string? Title { get; set; }
        public string? CoverPhotoUrl { get; set; }
        public long? ItemPriceMinor { get; set; }
        public string Currency { get; set; } = "";
        public string? ShareUrl { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class ProductResponse
    {
        public required Guid Id { get; set; }
        public required int Revision { get; set; }
        public required string Status { get; set; }
        public string ProductType { get; set; } = "physical";
        public DigitalDetailsResponse? DigitalDetails { get; set; }
        public DigitalDeliveryDraftStatusResponse? DigitalDeliveryDraft { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Condition { get; set; }
        public bool? HasDefects { get; set; }
        public string? DefectsDescription { get; set; }
        public long? ItemPriceMinor { get; set; }
        public long? ShippingFeeMinor { get; set; }
        public string Currency { get; set; } = "";
        public int InspectionHours { get; set; }
        public required PhotoResponse[] Photos { get; set; }
        public AmountResponse? Amounts { get; set; }
        public string? ShareUrl { get; set; }
        public PublicSellerResponse Seller { get; set; } = new PublicSellerResponse();
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class ProductUpdateRequest
    {
        public int ExpectedRevision { get; set; }
        public string ProductType { get; set; } = "physical";
        public DigitalDetailsRequest? DigitalDetails { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Condition { get; set; }
        public bool? HasDefects { get; set; }
        public string? DefectsDescription { get; set; }
        public Guid[] DefectPhotoIds { get; set; } = [];
        public long? ItemPriceMinor { get; set; }
        public long? ShippingFeeMinor { get; set; }
    }

    public sealed class DigitalDetailsRequest
    {
        public string? DigitalCategory { get; set; }
        public Guid? GameId { get; set; }
    }

    public sealed class DigitalDetailsResponse
    {
        public string? DigitalCategory { get; set; }
        public Guid? GameId { get; set; }
        public string? GameName { get; set; }
    }

    public sealed class DigitalDeliveryDraftStatusResponse
    {
        public bool HasContent { get; set; }
        public int? PayloadVersion { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
    }

    public sealed class DigitalDeliveryDraftMutationResponse
    {
        public Guid ProductId { get; set; }
        public int Revision { get; set; }
        public required DigitalDeliveryDraftStatusResponse DigitalDeliveryDraft { get; set; }
    }

    public sealed class GameResponse
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class GameListResponse
    {
        public required GameResponse[] Items { get; set; }
        public string? NextCursor { get; set; }
    }

    public sealed class PhotoResponse
    {
        public Guid Id { get; set; }
        public string Url { get; set; } = "";
        public int SortOrder { get; set; }
        public string? Caption { get; set; }
        public bool IsDefect { get; set; }
    }

    public sealed class PhotoMutationResponse
    {
        public Guid ProductId { get; set; }
        public int Revision { get; set; }
        public PhotoResponse[] Photos { get; set; } = [];
    }

    public sealed class PublishResponse
    {
        public Guid ProductId { get; set; }
        public int Revision { get; set; }
        public string Status { get; set; } = "";
        public string ShareToken { get; set; } = "";
        public string ShareUrl { get; set; } = "";
        public bool CanCheckout { get; set; }
        public int? CheckoutBlockCode { get; set; }
    }

    public sealed class PublicSellerResponse
    {
        public string DisplayName { get; set; } = "";
        public string VerificationStatus { get; set; } = "";
    }

    public sealed class AmountResponse
    {
        public string Currency { get; set; } = "";
        public long ItemPriceMinor { get; set; }
        public long ShippingFeeMinor { get; set; }
        public long BuyerFeeMinor { get; set; }
        public long SellerFeeMinor { get; set; }
        public long BuyerTotalMinor { get; set; }
        public long SellerTotalMinor { get; set; }
    }

    public sealed class ProductSnapshotResponse
    {
        public string ProductType { get; set; } = "physical";
        public DigitalDetailsResponse? DigitalDetails { get; set; }
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string? Condition { get; set; }
        public bool HasDefects { get; set; }
        public string? DefectsDescription { get; set; }
        public PublicSellerResponse Seller { get; set; } = new PublicSellerResponse();
        public PhotoResponse[] Photos { get; set; } = [];
    }

    public sealed class QuoteResponse
    {
        public string Token { get; set; } = "";
        public DateTimeOffset ExpiresAt { get; set; }
        public string[] AvailablePaymentMethods { get; set; } = [];
    }

    public sealed class DealResponse
    {
        public required Guid ProductId { get; set; }
        public required int Revision { get; set; }
        public required string Status { get; set; }
        public required ProductSnapshotResponse Product { get; set; }
        public required AmountResponse Amounts { get; set; }
        public int InspectionHours { get; set; }
        public PolicyDocument DealTerms { get; set; } = new PolicyDocument();
        public bool CanCheckout { get; set; }
        public int? CheckoutBlockCode { get; set; }
        public QuoteResponse? Quote { get; set; }
    }

    public sealed class PhotoBytesResponse
    {
        public byte[] Bytes { get; }
        public string ContentType { get; }

        public PhotoBytesResponse(byte[] bytes, string contentType)
        {
            Bytes = bytes;
            ContentType = contentType;
        }
    }
}
