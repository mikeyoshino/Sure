using Microsoft.AspNetCore.Antiforgery;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Auth
{
    public sealed class BrowserAntiforgeryMiddleware
    {
        private readonly RequestDelegate _next;

        public BrowserAntiforgeryMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery)
        {
            HttpRequest request = context.Request;
            bool mutation = HttpMethods.IsPost(request.Method) ||
                HttpMethods.IsPut(request.Method) ||
                HttpMethods.IsDelete(request.Method) ||
                HttpMethods.IsPatch(request.Method);

            if (!mutation ||
                !request.Path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase) ||
                (HttpMethods.IsPost(request.Method) &&
                 request.Path.Equals("/api/v1/webhooks/stripe", StringComparison.OrdinalIgnoreCase)))
            {
                await _next(context);
                return;
            }

            bool valid = await antiforgery.IsRequestValidAsync(context);
            if (!valid)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.Headers.CacheControl = "no-store";
                await context.Response.WriteAsJsonAsync(
                    new ApiFailureResponse(ApiErrorCode.CsrfValidationFailed));
                return;
            }

            await _next(context);
        }
    }
}
