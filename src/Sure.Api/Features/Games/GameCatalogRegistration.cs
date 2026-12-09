using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Sure.Api.Features.Games
{
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class GameCatalogEndpointAttribute : Attribute
    {
    }

    internal sealed class GameCatalogLimits
    {
        public int CreationsPerMemberPerHour { get; }
        public int RequestsPerMinutePerMember { get; }
        public int RequestsPerMinutePerIp { get; }

        public GameCatalogLimits(IConfiguration configuration)
        {
            CreationsPerMemberPerHour = ReadPositive(configuration, "CreationsPerMemberPerHour", 10);
            RequestsPerMinutePerMember = ReadPositive(configuration, "RequestsPerMinutePerMember", 120);
            RequestsPerMinutePerIp = ReadPositive(configuration, "RequestsPerMinutePerIp", 300);
        }

        private static int ReadPositive(IConfiguration configuration, string name, int fallback)
        {
            int value = configuration.GetValue<int?>($"Sure:Games:{name}") ?? fallback;
            if (value < 1)
            {
                throw new InvalidOperationException($"Sure:Games:{name} must be positive.");
            }

            return value;
        }
    }

    internal static class GameCatalogRegistration
    {
        public static void AddGameCatalog(this IServiceCollection services)
        {
            services.AddSingleton<GameCatalogLimits>();
            services.AddSingleton<GameCursorCodec>();
            services.AddScoped<IGameCatalogService, GameCatalogService>();
            services.AddRateLimiter(options => { });
            services.AddOptions<RateLimiterOptions>().Configure<GameCatalogLimits>((options, limits) =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = (context, cancellationToken) =>
                {
                    TimeSpan delay = TimeSpan.FromMinutes(1);
                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
                    {
                        delay = retryAfter;
                    }

                    context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(delay.TotalSeconds))
                        .ToString(CultureInfo.InvariantCulture);
                    return ValueTask.CompletedTask;
                };
                options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                    PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    {
                        if (!IsCatalog(context))
                        {
                            return RateLimitPartition.GetNoLimiter("excluded");
                        }

                        // Only the connection IP (or a trusted proxy's normalized address), never a raw forwarding header.
                        var address = context.Connection.RemoteIpAddress;
                        if (address?.IsIPv4MappedToIPv6 == true)
                        {
                            address = address.MapToIPv4();
                        }

                        return RequestsFor(address?.ToString() ?? "unknown-ip", limits.RequestsPerMinutePerIp);
                    }),
                    PartitionedRateLimiter.Create<HttpContext, Guid>(context =>
                    {
                        if (!IsCatalog(context) || context.User.Identity?.IsAuthenticated != true ||
                            !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid member) ||
                            member == Guid.Empty)
                        {
                            return RateLimitPartition.GetNoLimiter(Guid.Empty);
                        }

                        return RequestsFor(member, limits.RequestsPerMinutePerMember);
                    }));
            });
        }

        private static bool IsCatalog(HttpContext context)
        {
            return context.GetEndpoint()?.Metadata.GetMetadata<GameCatalogEndpointAttribute>() != null;
        }

        private static RateLimitPartition<TKey> RequestsFor<TKey>(TKey key, int limit)
            where TKey : notnull
        {
            return RateLimitPartition.GetFixedWindowLimiter(key, _ =>
            {
                return new FixedWindowRateLimiterOptions
                {
                    AutoReplenishment = true,
                    PermitLimit = limit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                };
            });
        }
    }
}
