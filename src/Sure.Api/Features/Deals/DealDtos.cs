using Sure.Api.Features.Products;

namespace Sure.Api.Features.Deals
{
    public sealed class PolicyDocument
    {
        public required string Version { get; init; }
        public required string Url { get; init; }
    }

    public sealed class ProductSnapshotResponse
    {
        public string ProductType { get; init; } = "physical";
        public DigitalDetailsResponse? DigitalDetails { get; init; }
        public required string Title { get; init; }
        public required string Description { get; init; }
        public string? Condition { get; init; }
        public required bool HasDefects { get; init; }
        public string? DefectsDescription { get; init; }
        public required PublicSellerResponse Seller { get; init; }
        public required PhotoResponse[] Photos { get; init; }
    }

    public sealed class QuoteResponse
    {
        public required string Token { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public required string[] AvailablePaymentMethods { get; init; }
    }

    public sealed class DealResponse
    {
        public required Guid ProductId { get; init; }
        public required int Revision { get; init; }
        public required string Status { get; init; }
        public required ProductSnapshotResponse Product { get; init; }
        public required QuoteAmounts Amounts { get; init; }
        public required int InspectionHours { get; init; }
        public required PolicyDocument DealTerms { get; init; }
        public required bool CanCheckout { get; init; }
        public int? CheckoutBlockCode { get; init; }
        public QuoteResponse? Quote { get; init; }
    }
}
