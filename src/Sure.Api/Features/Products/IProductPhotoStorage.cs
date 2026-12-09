namespace Sure.Api.Features.Products
{
    public interface IProductPhotoStorage : IProductPhotoReader
    {
        Task<StoredProductPhoto> StoreImmutableAsync(
            ReadOnlyMemory<byte> bytes, string? declaredContentType,
            CancellationToken cancellationToken);

        Task<StoredProductPhotoFile> OpenReadAsync(
            string immutableStorageKey, CancellationToken cancellationToken);

        Task DeleteOrphanAsync(string immutableStorageKey, CancellationToken cancellationToken);
    }

    public sealed class StoredProductPhoto
    {
        public string StorageKey { get; }
        public string ContentType { get; }

        public StoredProductPhoto(string storageKey, string contentType)
        {
            StorageKey = storageKey;
            ContentType = contentType;
        }
    }

    public sealed class StoredProductPhotoFile : IAsyncDisposable
    {
        public Stream Content { get; }
        public string ContentType { get; }

        public StoredProductPhotoFile(Stream content, string contentType)
        {
            Content = content;
            ContentType = contentType;
        }

        public async ValueTask DisposeAsync()
        {
            await Content.DisposeAsync();
        }
    }
}
