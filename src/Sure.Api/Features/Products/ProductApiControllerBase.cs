using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Products
{
    public abstract class ProductApiControllerBase : ControllerBase
    {
        protected Guid CurrentMemberId()
        {
            string? value = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(value, out Guid memberId) || memberId == Guid.Empty)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            return memberId;
        }

        protected async Task<IActionResult> RespondAsync<T>(
            Func<Task<T>> operation,
            int successStatus,
            ILogger logger,
            string operationName,
            CancellationToken cancellationToken) where T : class
        {
            try
            {
                T data = await operation();
                if (successStatus == StatusCodes.Status200OK)
                {
                    return Ok(new ApiSuccessResponse<T>(data));
                }

                return StatusCode(successStatus, new ApiSuccessResponse<T>(data));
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
                logger.LogError(ex, "Product request failed: {Operation}.", operationName);
                throw new RequestProcessingException("Product request failed.", ex);
            }
        }
    }
}
