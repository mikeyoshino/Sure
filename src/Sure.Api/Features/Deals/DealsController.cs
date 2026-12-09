using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Deals
{
    [ApiController]
    [AllowAnonymous]
    [Route("api/v1/deals")]
    public sealed class DealsController : ControllerBase
    {
        private readonly IDealService _service;
        private readonly ILogger<DealsController> _logger;

        public DealsController(IDealService service, ILogger<DealsController> logger)
        {
            _service = service;
            _logger = logger;
        }

        [HttpGet("{shareToken}")]
        public async Task<IActionResult> GetAsync(
            [FromRoute] string shareToken, CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store";
            try
            {
                DealResponse response = await _service.GetPublicAsync(shareToken, cancellationToken);
                return Ok(new ApiSuccessResponse<DealResponse>(response));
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
                _logger.LogError(ex, "Failed to read public deal.");
                throw new RequestProcessingException("Failed to read public deal.", ex);
            }
        }
    }
}
