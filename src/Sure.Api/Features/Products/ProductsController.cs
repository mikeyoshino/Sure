using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Products
{
    [ApiController]
    [Authorize]
    [Route("api/v1/products")]
    public sealed class ProductsController : ProductApiControllerBase
    {
        private readonly IProductService _service;
        private readonly ILogger<ProductsController> _logger;

        public ProductsController(IProductService service, ILogger<ProductsController> logger)
        {
            _service = service;
            _logger = logger;
        }

        [HttpPost]
        public async Task<IActionResult> CreateAsync(
            [FromBody] EmptyProductRequest request, CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                if (request.ProductType == "digital")
                {
                    return await _service.CreateDigitalAsync(CurrentMemberId(), cancellationToken);
                }
                if (request.ProductType != null && request.ProductType != "physical")
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }
                return await _service.CreateAsync(CurrentMemberId(), cancellationToken);
            }, StatusCodes.Status201Created, _logger, "create", cancellationToken);
        }

        [HttpPut("{productId:guid}/digital-delivery")]
        [RequestSizeLimit(16384)]
        public async Task<IActionResult> SaveDigitalDeliveryAsync(
            [FromRoute] Guid productId,
            [FromBody] DigitalDeliveryDraftRequest request,
            CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store, private";
            return await RespondAsync(async () =>
            {
                return await _service.SaveDigitalDeliveryAsync(
                    CurrentMemberId(), productId, request, cancellationToken);
            }, StatusCodes.Status200OK, _logger, "save digital delivery", cancellationToken);
        }

        [HttpGet("{productId:guid}")]
        public async Task<IActionResult> GetAsync(
            [FromRoute] Guid productId, CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                return await _service.GetOwnedAsync(CurrentMemberId(), productId, cancellationToken);
            }, StatusCodes.Status200OK, _logger, "get", cancellationToken);
        }

        [HttpPut("{productId:guid}")]
        public async Task<IActionResult> UpdateAsync(
            [FromRoute] Guid productId,
            [FromBody] ProductUpdateRequest request,
            CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                return await _service.UpdateAsync(CurrentMemberId(), productId, request, cancellationToken);
            }, StatusCodes.Status200OK, _logger, "update", cancellationToken);
        }

        [HttpPut("{productId:guid}/photos/order")]
        public async Task<IActionResult> ReorderPhotosAsync(
            [FromRoute] Guid productId,
            [FromBody] ProductPhotoOrderRequest request,
            CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                return await _service.ReorderPhotosAsync(
                    CurrentMemberId(), productId, request, cancellationToken);
            }, StatusCodes.Status200OK, _logger, "reorder photos", cancellationToken);
        }

        [HttpPost("{productId:guid}/photos")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(ProductPhotoImageValidator.MaxPhotoBytes + 65536)]
        public async Task<IActionResult> UploadPhotoAsync(
            [FromRoute] Guid productId,
            [FromForm] PhotoUploadRequest request,
            CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                if (request.File == null || !request.ExpectedRevision.HasValue)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }

                if (request.File.Length > ProductPhotoImageValidator.MaxPhotoBytes)
                {
                    throw new BusinessException(ApiErrorCode.RequestBodyTooLarge);
                }

                if (Request.HasFormContentType)
                {
                    IFormCollection form = await Request.ReadFormAsync(cancellationToken);
                    foreach (string key in form.Keys)
                    {
                        if (key != "file" && key != "expectedRevision" &&
                            key != "caption" && key != "isDefect")
                        {
                            throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                        }
                    }

                    if (form.Files.Count != 1 || form.Files[0].Name != "file")
                    {
                        throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                    }
                }

                using MemoryStream data = new MemoryStream(checked((int)request.File.Length));
                await using (Stream source = request.File.OpenReadStream())
                {
                    await source.CopyToAsync(data, cancellationToken);
                }

                if (data.Length > ProductPhotoImageValidator.MaxPhotoBytes)
                {
                    throw new BusinessException(ApiErrorCode.RequestBodyTooLarge);
                }

                return await _service.UploadPhotoAsync(
                    CurrentMemberId(), productId, request.ExpectedRevision.Value,
                    data.ToArray(), request.File.ContentType, request.Caption,
                    request.IsDefect ?? false, cancellationToken);
            }, StatusCodes.Status201Created, _logger, "upload photo", cancellationToken);
        }

        [HttpPut("{productId:guid}/photos/{photoId:guid}")]
        public async Task<IActionResult> UpdatePhotoAsync(
            [FromRoute] Guid productId,
            [FromRoute] Guid photoId,
            [FromBody] ProductPhotoUpdateRequest request,
            CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                return await _service.UpdatePhotoAsync(
                    CurrentMemberId(), productId, photoId, request, cancellationToken);
            }, StatusCodes.Status200OK, _logger, "update photo", cancellationToken);
        }

        [HttpDelete("{productId:guid}/photos/{photoId:guid}")]
        public async Task<IActionResult> DeletePhotoAsync(
            [FromRoute] Guid productId,
            [FromRoute] Guid photoId,
            [FromQuery] int? expectedRevision,
            CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                if (!expectedRevision.HasValue)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }

                return await _service.DeletePhotoAsync(
                    CurrentMemberId(), productId, photoId, expectedRevision.Value, cancellationToken);
            }, StatusCodes.Status200OK, _logger, "delete photo", cancellationToken);
        }

        [HttpPost("{productId:guid}/publish")]
        public async Task<IActionResult> PublishAsync(
            [FromRoute] Guid productId,
            [FromBody] ExpectedRevisionRequest request,
            CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                return await _service.PublishAsync(
                    CurrentMemberId(), productId, request.ExpectedRevision, cancellationToken);
            }, StatusCodes.Status200OK, _logger, "publish", cancellationToken);
        }
    }

    public sealed class EmptyProductRequest
    {
        public string? ProductType { get; set; }
    }
}
