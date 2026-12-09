using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;

namespace Sure.Api.Features.Payments
{
    [ApiController]
    [Authorize]
    [Route("api/v1/orders/{orderId:guid}/payments")]
    public sealed class PaymentsController : ControllerBase
    {
        private readonly IPaymentService _payments;
        private readonly ICurrentMemberService _currentMember;
        private readonly ILogger<PaymentsController> _logger;

        public PaymentsController(IPaymentService payments, ICurrentMemberService currentMember,
            ILogger<PaymentsController> logger)
        {
            _payments = payments;
            _currentMember = currentMember;
            _logger = logger;
        }

        [HttpPost]
        public async Task<IActionResult> CreateAsync([FromRoute] Guid orderId,
            [FromBody] CreatePaymentRequest request, [FromHeader(Name = "Idempotency-Key")] string? key,
            CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store";
            try
            {
                if (!Guid.TryParseExact(key, "D", out Guid idempotencyKey) ||
                    idempotencyKey == Guid.Empty)
                {
                    throw new BusinessException(ApiErrorCode.IdempotencyKeyRequired);
                }

                CurrentMemberIdentity member = await _currentMember.GetRequiredAsync(User, cancellationToken);
                PaymentCreateResult result = await _payments.CreateAsync(
                    orderId, member.Id, idempotencyKey, request.Method, cancellationToken);
                return StatusCode(result.StatusCode,
                    new ApiSuccessResponse<PaymentActionResponse>(result.Response));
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
                _logger.LogError(ex, "Failed to prepare payment for order {OrderId}.", orderId);
                throw new RequestProcessingException("Failed to prepare payment.", ex);
            }
        }

        [HttpGet("{paymentId:guid}")]
        public async Task<IActionResult> GetAsync([FromRoute] Guid orderId, [FromRoute] Guid paymentId,
            CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store";
            try
            {
                CurrentMemberIdentity member = await _currentMember.GetRequiredAsync(User, cancellationToken);
                PaymentActionResponse result = await _payments.GetAsync(
                    orderId, paymentId, member.Id, cancellationToken);
                return Ok(new ApiSuccessResponse<PaymentActionResponse>(result));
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
                _logger.LogError(ex, "Failed to read payment {PaymentId} for order {OrderId}.",
                    paymentId, orderId);
                throw new RequestProcessingException("Failed to read payment.", ex);
            }
        }
    }
}
