using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;

namespace Sure.Api.Features.Orders
{
    [ApiController]
    [Authorize]
    [Route("api/v1/orders")]
    public sealed class DigitalDeliveryController : ControllerBase
    {
        private readonly IDigitalDeliveryService _service;
        private readonly ILogger<DigitalDeliveryController> _logger;

        public DigitalDeliveryController(
            IDigitalDeliveryService service, ILogger<DigitalDeliveryController> logger)
        {
            _service = service;
            _logger = logger;
        }

        [HttpPost("{orderId:guid}/digital-delivery/reveal")]
        public async Task<IActionResult> RevealAsync(
            [FromRoute] Guid orderId, [FromHeader(Name = "Idempotency-Key")] string? key,
            [FromBody] DigitalDeliveryRevealRequest request, CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store, private";
            try
            {
                if (!Guid.TryParseExact(key, "D", out Guid revealKey) ||
                    revealKey == Guid.Empty)
                {
                    throw new BusinessException(ApiErrorCode.IdempotencyKeyRequired);
                }
                if (request.AcknowledgeInspectionStart != true)
                {
                    throw new BusinessException(ApiErrorCode.AgreementAcceptanceRequired);
                }
                Guid memberId = CurrentMember.GetId(User);
                DateTimeOffset? authenticatedAt = CurrentMember.GetAuthenticatedAt(User);
                DigitalDeliveryRevealResponse result = await _service.RevealAsync(
                    memberId, orderId, revealKey, authenticatedAt, cancellationToken);
                return Ok(new ApiSuccessResponse<DigitalDeliveryRevealResponse>(result));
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
                _logger.LogError(ex, "Failed to reveal digital order {OrderId}.", orderId);
                throw new RequestProcessingException("Failed to reveal digital order.", ex);
            }
        }
    }
}
