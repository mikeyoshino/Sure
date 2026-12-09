using System.Globalization;
using Microsoft.AspNetCore.Diagnostics;
using Sure.Api.Contracts;

namespace Sure.Api.Middleware
{
    public sealed class ApiExceptionHandler : IExceptionHandler
    {
        private readonly ILogger<ApiExceptionHandler> _logger;

        public ApiExceptionHandler(ILogger<ApiExceptionHandler> logger)
        {
            _logger = logger;
        }

        public async ValueTask<bool> TryHandleAsync(
            HttpContext context,
            Exception exception,
            CancellationToken cancellationToken)
        {
            if (context.Response.HasStarted || context.RequestAborted.IsCancellationRequested)
            {
                return false;
            }

            ApiErrorCode code;
            int status;

            if (exception is BusinessException businessException)
            {
                code = businessException.Code;
                status = BusinessErrorHttpStatus.Get(code);

                if (businessException.RetryAfter.HasValue)
                {
                    long seconds = (long)Math.Ceiling(
                        businessException.RetryAfter.Value.TotalSeconds);

                    context.Response.Headers.RetryAfter =
                        seconds.ToString(CultureInfo.InvariantCulture);
                }
            }
            else if (exception is BadHttpRequestException badRequest &&
                badRequest.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                code = ApiErrorCode.RequestBodyTooLarge;
                status = StatusCodes.Status413PayloadTooLarge;
            }
            else
            {
                if (exception is not RequestProcessingException)
                {
                    _logger.LogError(exception, "Unhandled API request failed.");
                }

                code = ApiErrorCode.UnexpectedSystemError;
                status = StatusCodes.Status500InternalServerError;
            }

            context.Response.StatusCode = status;
            await context.Response.WriteAsJsonAsync(
                new ApiFailureResponse(code),
                cancellationToken);

            return true;
        }
    }
}
