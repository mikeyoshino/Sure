namespace Sure.Api.Features.Resolution
{
    // Runs ahead of the application's correlation middleware so both audit and
    // response use the same validated identifier, even when the caller supplied none.
    public sealed class IssueResolutionCorrelationStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return application =>
            {
                application.Use(async (context, nextMiddleware) =>
                {
                    if (HttpMethods.IsPost(context.Request.Method) &&
                        context.Request.Path.StartsWithSegments(
                            "/api/v1/internal/orders", StringComparison.OrdinalIgnoreCase) &&
                        context.Request.Path.Value!.EndsWith(
                            "/issue-resolution", StringComparison.OrdinalIgnoreCase) &&
                        !Guid.TryParseExact(context.Request.Headers["X-Correlation-Id"],
                            "D", out _))
                    {
                        context.Request.Headers["X-Correlation-Id"] = Guid.NewGuid().ToString("D");
                    }

                    await nextMiddleware(context);
                });
                next(application);
            };
        }
    }
}
