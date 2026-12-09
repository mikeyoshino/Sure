namespace Sure.Api.Persistence
{
    public sealed class Product
    {
        public Guid Id { get; set; }
        public Guid SellerId { get; set; }
        public string? ShareToken { get; set; }
        public string Status { get; set; } = null!;
        public string ProductType { get; set; } = "physical";
        public string? DigitalCategory { get; set; }
        public Guid? GameId { get; set; }
        public Guid? DigitalPayloadId { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Condition { get; set; }
        public bool? HasDefects { get; set; }
        public string? DefectsDescription { get; set; }
        public long? ItemPriceMinor { get; set; }
        public long? ShippingFeeMinor { get; set; }
        public string Currency { get; set; } = "THB";
        public int InspectionHours { get; set; }
        public int Revision { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class ProductPhoto
    {
        public Guid Id { get; set; }
        public Guid ProductId { get; set; }
        public string StorageKey { get; set; } = null!;
        public short SortOrder { get; set; }
        public string? Caption { get; set; }
        public bool IsDefect { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }
}
