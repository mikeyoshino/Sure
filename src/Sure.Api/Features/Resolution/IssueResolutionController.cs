using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Orders;

namespace Sure.Api.Features.Resolution
{
    public sealed class IssueResolutionRequest
    {
        [JsonRequired]
        public string? Resolution { get; set; }
    }

    [ApiController]
    [Authorize(Policy = IssueResolutionRegistration.PolicyName)]
    [Route("api/v1/internal/orders")]
    public sealed class IssueResolutionController : ControllerBase
    {
        private readonly IIssueResolutionService _service;
        private readonly IStaffIssueResolutionIdentity _staffIdentity;
        private readonly ILogger<IssueResolutionController> _logger;

        public IssueResolutionController(
            IIssueResolutionService service,
            IStaffIssueResolutionIdentity staffIdentity,
            ILogger<IssueResolutionController> logger)
        {
            _service = service;
            _staffIdentity = staffIdentity;
            _logger = logger;
        }

        [HttpPost("{orderId:guid}/issue-resolution")]
        public async Task<IActionResult> ResolveAsync(
            [FromRoute] Guid orderId, [FromBody] IssueResolutionRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                string? actorId = await _staffIdentity.GetActorIdAsync(HttpContext, cancellationToken);
                if (actorId == null)
                {
                    throw new BusinessException(ApiErrorCode.AccessDenied);
                }

                if (request == null || request.Resolution == null)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }

                if (request.Resolution != "release_seller" &&
                    request.Resolution != "refund_buyer")
                {
                    throw new BusinessException(ApiErrorCode.OrderIssueResolutionInvalid);
                }

                Guid correlationId;
                if (!Guid.TryParseExact(Request.Headers["X-Correlation-Id"], "D", out correlationId))
                {
                    correlationId = Guid.NewGuid();
                }

                OrderResponse result = await _service.ResolveAsync(
                    orderId, request.Resolution, actorId, correlationId, cancellationToken);
                return Ok(new ApiSuccessResponse<OrderResponse>(result));
            }
            catch (BusinessException ex)
            {
                return StatusCode(BusinessErrorHttpStatus.Get(ex.Code), new ApiFailureResponse(ex.Code));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to resolve order issue {OrderId}.", orderId);
                throw new RequestProcessingException("Failed to resolve order issue.", ex);
            }
        }
    }
}
