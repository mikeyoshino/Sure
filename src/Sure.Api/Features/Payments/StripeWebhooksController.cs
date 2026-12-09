using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Payments
{
    [ApiController]
    [AllowAnonymous]
    [Route("api/v1/webhooks/stripe")]
    public sealed class StripeWebhooksController : ControllerBase
    {
        private readonly IStripeWebhookService _webhooks;
        private readonly ILogger<StripeWebhooksController> _logger;

        public StripeWebhooksController(
            IStripeWebhookService webhooks, ILogger<StripeWebhooksController> logger)
        {
            _webhooks = webhooks;
            _logger = logger;
        }

        [HttpPost]
        public async Task<IActionResult> ReceiveAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (Request.ContentLength > 1048576)
                {
                    throw new BusinessException(ApiErrorCode.RequestBodyTooLarge);
                }

                using MemoryStream buffer = new MemoryStream();
                byte[] chunk = new byte[16384];
                while (true)
                {
                    int remainingWithOverflowByte = (int)(1048576 - buffer.Length + 1);
                    int readSize = Math.Min(chunk.Length, remainingWithOverflowByte);
                    int read = await Request.Body.ReadAsync(
                        chunk.AsMemory(0, readSize), cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    if (buffer.Length + read > 1048576)
                    {
                        throw new BusinessException(ApiErrorCode.RequestBodyTooLarge);
                    }

                    buffer.Write(chunk, 0, read);
                }

                await _webhooks.ProcessAsync(
                    buffer.ToArray(), Request.Headers["Stripe-Signature"], cancellationToken);
                return Ok(new ApiSuccessResponse<WebhookReceiptResponse>(new WebhookReceiptResponse()));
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
                _logger.LogError(ex, "Stripe webhook processing failed.");
                throw new RequestProcessingException("Stripe webhook processing failed.", ex);
            }
        }
    }
}
