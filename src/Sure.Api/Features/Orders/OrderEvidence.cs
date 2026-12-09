using System.Text.Json;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Orders
{
    internal sealed class OrderEvidence
    {
        public required string Title { get; init; }
        public string ProductType { get; init; } = "physical";
        public DigitalDetailsResponse? DigitalDetails { get; init; }
        public required string Description { get; init; }
        public string? Condition { get; init; }
        public required bool HasDefects { get; init; }
        public string? DefectsDescription { get; init; }
        public required PublicSellerResponse Seller { get; init; }
        public required EvidencePhoto[] Photos { get; init; }
    }

    internal sealed class EvidencePhoto
    {
        public required Guid PhotoId { get; init; }
        public required string StorageKey { get; init; }
        public required short SortOrder { get; init; }
        public string? Caption { get; init; }
        public required bool IsDefect { get; init; }
    }

    public static class OrderEvidenceCodec
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        public static string Capture(Product product, User seller, IReadOnlyCollection<ProductPhoto> photos,
            string? gameName = null)
        {
            if (string.IsNullOrWhiteSpace(product.Title) ||
                string.IsNullOrWhiteSpace(product.Description) ||
                product.HasDefects == null ||
                (product.ProductType == "physical" &&
                    (string.IsNullOrWhiteSpace(product.Condition) || photos.Count is < 1 or > 6)) ||
                (product.ProductType == "digital" && photos.Count != 0))
            {
                throw new InvalidOperationException("The published product evidence is incomplete.");
            }

            foreach (ProductPhoto photo in photos)
            {
                if (string.IsNullOrWhiteSpace(photo.StorageKey))
                {
                    throw new InvalidOperationException("A product photo has no immutable storage key.");
                }
            }

            DigitalDetailsResponse? digitalDetails = null;
            if (product.ProductType == "digital")
            {
                digitalDetails = new DigitalDetailsResponse
                {
                    DigitalCategory = product.DigitalCategory, GameId = product.GameId,
                    GameName = gameName
                };
            }
            OrderEvidence evidence = new OrderEvidence
            {
                Title = product.Title,
                ProductType = product.ProductType,
                DigitalDetails = digitalDetails,
                Description = product.Description,
                Condition = product.Condition,
                HasDefects = product.HasDefects.Value,
                DefectsDescription = product.DefectsDescription,
                Seller = new PublicSellerResponse
                {
                    DisplayName = seller.DisplayName,
                    VerificationStatus = seller.SellerStatus
                },
                Photos = photos.OrderBy(photo => photo.SortOrder).Select(photo => new EvidencePhoto
                {
                    PhotoId = photo.Id,
                    StorageKey = photo.StorageKey,
                    SortOrder = photo.SortOrder,
                    Caption = photo.Caption,
                    IsDefect = photo.IsDefect
                }).ToArray()
            };
            return JsonSerializer.Serialize(evidence, Options);
        }

        public static ProductSnapshotResponse Read(
            string json, IProductPhotoReader photoReader)
        {
            OrderEvidence evidence = JsonSerializer.Deserialize<OrderEvidence>(json, Options)
                ?? throw new InvalidOperationException("Order product evidence is missing.");
            if (string.IsNullOrWhiteSpace(evidence.Title) ||
                evidence.Photos == null ||
                (evidence.ProductType == "physical" && evidence.Photos.Length == 0) ||
                (evidence.ProductType == "digital" && evidence.Photos.Length != 0))
            {
                throw new InvalidOperationException("Order product evidence is incomplete.");
            }

            List<PhotoResponse> photos = new List<PhotoResponse>();
            foreach (EvidencePhoto photo in evidence.Photos.OrderBy(item => item.SortOrder))
            {
                if (string.IsNullOrWhiteSpace(photo.StorageKey))
                {
                    throw new InvalidOperationException("Order product evidence is missing a photo key.");
                }

                photos.Add(new PhotoResponse
                {
                    Id = photo.PhotoId,
                    Url = photoReader.GetReadUrl(photo.StorageKey),
                    SortOrder = photo.SortOrder,
                    Caption = photo.Caption,
                    IsDefect = photo.IsDefect
                });
            }

            return new ProductSnapshotResponse
            {
                ProductType = evidence.ProductType,
                DigitalDetails = evidence.DigitalDetails,
                Title = evidence.Title,
                Description = evidence.Description,
                Condition = evidence.Condition,
                HasDefects = evidence.HasDefects,
                DefectsDescription = evidence.DefectsDescription,
                Seller = evidence.Seller,
                Photos = photos.ToArray()
            };
        }
    }
}
