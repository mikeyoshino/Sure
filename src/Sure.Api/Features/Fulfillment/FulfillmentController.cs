using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Orders;

namespace Sure.Api.Features.Fulfillment
{
    [ApiController]
    [Authorize]
    [Route("api/v1/orders/{orderId:guid}")]
    public sealed class FulfillmentController : ControllerBase
    {
        private readonly IFulfillmentService _fulfillment;
        private readonly ICurrentMemberService _currentMember;
        private readonly ILogger<FulfillmentController> _logger;

        public FulfillmentController(
            IFulfillmentService fulfillment,
            ICurrentMemberService currentMember,
            ILogger<FulfillmentController> logger)
        {
            _fulfillment = fulfillment;
            _currentMember = currentMember;
            _logger = logger;
        }

        [HttpPut("shipment")]
        public async Task<IActionResult> SubmitShipmentAsync(
            [FromRoute] Guid orderId, [FromBody] SubmitShipmentRequest request,
            CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store";
            try
            {
                CurrentMemberIdentity member = await _currentMember.GetRequiredAsync(User, cancellationToken);
                OrderResponse result = await _fulfillment.SubmitShipmentAsync(
                    member.Id, orderId, request, cancellationToken);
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
                _logger.LogError(ex, "Failed to submit shipment for order {OrderId}.", orderId);
                throw new RequestProcessingException("Failed to submit shipment.", ex);
            }
        }

        [HttpPost("confirm-receipt")]
        public async Task<IActionResult> ConfirmReceiptAsync(
            [FromRoute] Guid orderId, [FromBody] ConfirmReceiptRequest request,
            CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store";
            try
            {
                CurrentMemberIdentity member = await _currentMember.GetRequiredAsync(User, cancellationToken);
                OrderResponse result = await _fulfillment.ConfirmReceiptAsync(
                    member.Id, orderId, request, cancellationToken);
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
                _logger.LogError(ex, "Failed to confirm receipt for order {OrderId}.", orderId);
                throw new RequestProcessingException("Failed to confirm receipt.", ex);
            }
        }

        [HttpPost("issue")]
        public async Task<IActionResult> ReportIssueAsync(
            [FromRoute] Guid orderId, [FromBody] ReportIssueRequest request,
            CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store";
            try
            {
                CurrentMemberIdentity member = await _currentMember.GetRequiredAsync(User, cancellationToken);
                ReportIssueResult result = await _fulfillment.ReportIssueAsync(
                    member.Id, orderId, request, cancellationToken);
                ApiSuccessResponse<OrderResponse> response =
                    new ApiSuccessResponse<OrderResponse>(result.Order);
                if (result.Created)
                {
                    return StatusCode(StatusCodes.Status201Created, response);
                }

                return Ok(response);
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
                _logger.LogError(ex, "Failed to report issue for order {OrderId}.", orderId);
                throw new RequestProcessingException("Failed to report issue.", ex);
            }
        }
    }
}
