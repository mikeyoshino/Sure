using System.Text.Json;
using Sure.Api.Features.Products;

namespace Sure.Api.Features.Members
{
    public sealed class DashboardSnapshotReader
    {
        private readonly IProductPhotoReader _photos;

        public DashboardSnapshotReader(IProductPhotoReader photos)
        {
            _photos = photos;
        }

        public (string Title, string? PhotoUrl, string ProductType) Read(string snapshot)
        {
            using JsonDocument document = JsonDocument.Parse(snapshot);
            JsonElement root = document.RootElement;
            string title = root.GetProperty("title").GetString()
                ?? throw new InvalidOperationException("Order snapshot has no title.");
            string productType = "physical";
            if (root.TryGetProperty("productType", out JsonElement type))
            {
                productType = type.GetString()
                    ?? throw new InvalidOperationException("Order snapshot product type is invalid.");
            }
            if (productType != "physical" && productType != "digital")
            {
                throw new InvalidOperationException("Order snapshot product type is invalid.");
            }
            JsonElement images = root.GetProperty("photos");
            if (images.GetArrayLength() == 0)
            {
                if (productType == "digital")
                {
                    return (title, null, productType);
                }
                throw new InvalidOperationException("Order snapshot has no cover photo.");
            }
            if (productType == "digital")
            {
                throw new InvalidOperationException("Digital order snapshot cannot have photos.");
            }

            JsonElement cover = images[0];
            if (!cover.TryGetProperty("storage_key", out JsonElement storageKey) &&
                !cover.TryGetProperty("storageKey", out storageKey))
            {
                throw new InvalidOperationException(
                    "Order snapshot has no immutable cover photo key.");
            }

            string key = storageKey.GetString()
                ?? throw new InvalidOperationException("Order snapshot cover photo key is invalid.");
            string url = _photos.GetReadUrl(key);
            bool httpsUrl = Uri.TryCreate(url, UriKind.Absolute, out Uri? address) &&
                address.Scheme == Uri.UriSchemeHttps;
            bool localPhotoUrl = url.StartsWith("/photos/", StringComparison.Ordinal) &&
                url.Length > "/photos/".Length &&
                !url.AsSpan("/photos/".Length).Contains('/') &&
                !url.AsSpan("/photos/".Length).Contains('\\') &&
                !url.Contains("..", StringComparison.Ordinal) &&
                Uri.IsWellFormedUriString(url, UriKind.Relative);
            if (!httpsUrl && !localPhotoUrl)
            {
                throw new InvalidOperationException("Order snapshot cover photo URL is invalid.");
            }

            return (title, url, productType);
        }
    }
}
