namespace Sure.Api.Features.Products
{
    public interface IProductPhotoReader
    {
        string GetReadUrl(string immutableStorageKey);
    }

    public sealed class UnavailableProductPhotoReader : IProductPhotoStorage
    {
        public string GetReadUrl(string immutableStorageKey)
        {
            throw new InvalidOperationException(
                "Immutable product photo storage is not configured.");
        }

        public Task<StoredProductPhoto> StoreImmutableAsync(
            ReadOnlyMemory<byte> bytes, string? declaredContentType,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Immutable product photo storage is not configured.");
        }

        public Task<StoredProductPhotoFile> OpenReadAsync(
            string immutableStorageKey, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Immutable product photo storage is not configured.");
        }

        public Task DeleteOrphanAsync(
            string immutableStorageKey, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Immutable product photo storage is not configured.");
        }
    }
}
