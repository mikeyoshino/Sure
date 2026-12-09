namespace Sure.Api.Features.Products
{
    public interface IProductService
    {
        Task<ProductListResponse> ListAsync(
            Guid memberId, string? status, int? limit, string? cursor,
            CancellationToken cancellationToken, string? productType = null);
        Task<ProductResponse> CreateAsync(Guid memberId, CancellationToken cancellationToken);
        Task<ProductResponse> CreateDigitalAsync(Guid memberId, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
        Task<DigitalDeliveryDraftMutationResponse> SaveDigitalDeliveryAsync(
            Guid memberId, Guid productId, DigitalDeliveryDraftRequest request,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
        Task<ProductResponse> GetOwnedAsync(Guid memberId, Guid productId, CancellationToken cancellationToken);
        Task<ProductResponse> UpdateAsync(
            Guid memberId, Guid productId, ProductUpdateRequest request,
            CancellationToken cancellationToken);
        Task<PhotoMutationResponse> UploadPhotoAsync(
            Guid memberId, Guid productId, int expectedRevision,
            byte[] bytes, string contentType, string? caption, bool isDefect,
            CancellationToken cancellationToken);
        Task<PhotoMutationResponse> UpdatePhotoAsync(
            Guid memberId, Guid productId, Guid photoId, ProductPhotoUpdateRequest request,
            CancellationToken cancellationToken);
        Task<PhotoMutationResponse> ReorderPhotosAsync(
            Guid memberId, Guid productId, ProductPhotoOrderRequest request,
            CancellationToken cancellationToken);
        Task<PhotoMutationResponse> DeletePhotoAsync(
            Guid memberId, Guid productId, Guid photoId, int expectedRevision,
            CancellationToken cancellationToken);
        Task<PublishResponse> PublishAsync(
            Guid memberId, Guid productId, int expectedRevision,
            CancellationToken cancellationToken);
    }
}
