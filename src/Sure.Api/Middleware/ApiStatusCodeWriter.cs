using Microsoft.AspNetCore.Diagnostics;
using Sure.Api.Contracts;

namespace Sure.Api.Middleware
{
    public static class ApiStatusCodeWriter
    {
        public static async Task WriteAsync(StatusCodeContext statusContext)
        {
            HttpContext context = statusContext.HttpContext;
            ApiErrorCode? code = null;

            switch (context.Response.StatusCode)
            {
                case StatusCodes.Status400BadRequest:
                    code = ApiErrorCode.RequestValidationFailed;
                    break;
                case StatusCodes.Status401Unauthorized:
                    code = ApiErrorCode.AuthenticationRequired;
                    break;
                case StatusCodes.Status403Forbidden:
                    code = ApiErrorCode.AccessDenied;
                    break;
                case StatusCodes.Status404NotFound:
                    code = ApiErrorCode.RouteNotFound;
                    break;
                case StatusCodes.Status405MethodNotAllowed:
                    code = ApiErrorCode.HttpMethodNotAllowed;
                    break;
                case StatusCodes.Status413PayloadTooLarge:
                    code = ApiErrorCode.RequestBodyTooLarge;
                    break;
                case StatusCodes.Status415UnsupportedMediaType:
                    code = ApiErrorCode.UnsupportedMediaType;
                    break;
                case StatusCodes.Status429TooManyRequests:
                    code = ApiErrorCode.RateLimitExceeded;
                    break;
            }

            if (code.HasValue)
            {
                await context.Response.WriteAsJsonAsync(new ApiFailureResponse(code.Value));
            }
        }
    }
}
