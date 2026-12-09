using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Products
{
    /// <summary>
    /// Serves immutable image bytes by opaque key at /photos/{storageKey}.
    /// This is delivery infrastructure, not one of the 27 /api/v1 business endpoints.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("photos")]
    public sealed class PhotoFilesController : ControllerBase
    {
        private readonly IProductPhotoStorage _storage;
        private readonly ILogger<PhotoFilesController> _logger;

        public PhotoFilesController(
            IProductPhotoStorage storage,
            ILogger<PhotoFilesController> logger)
        {
            _storage = storage;
            _logger = logger;
        }

        [HttpGet("{storageKey}")]
        public async Task<IActionResult> GetAsync(
            [FromRoute] string storageKey, CancellationToken cancellationToken)
        {
            try
            {
                StoredProductPhotoFile photo =
                    await _storage.OpenReadAsync(storageKey, cancellationToken);
                Response.Headers["X-Content-Type-Options"] = "nosniff";
                Response.Headers.CacheControl = "private, max-age=31536000, immutable";
                return File(photo.Content, photo.ContentType);
            }
            catch (BusinessException ex)
            {
                return StatusCode(BusinessErrorHttpStatus.Get(ex.Code),
                    new ApiFailureResponse(ex.Code));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read immutable product photo.");
                throw new RequestProcessingException("Failed to read product photo.", ex);
            }
        }
    }
}
