using System.Data.Common;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sure.Api.Features.Resolution
{
    public static class IssueResolutionRegistration
    {
        public const string PolicyName = "ResolveOrderIssues";

        // Register a separate, verified non-cookie staff authentication scheme and replace
        // both unavailable adapters before enabling this route in a deployed application.
        public static IServiceCollection AddIssueResolutionFeature(
            this IServiceCollection services, string? trustedStaffAuthenticationScheme = null)
        {
            if (trustedStaffAuthenticationScheme == CookieAuthenticationDefaults.AuthenticationScheme)
            {
                throw new ArgumentException(
                    "The member cookie cannot authenticate staff.",
                    nameof(trustedStaffAuthenticationScheme));
            }

            services.AddSingleton(new IssueResolutionStaffOptions(trustedStaffAuthenticationScheme));
            services.AddAuthorization(options =>
            {
                options.AddPolicy(PolicyName, policy =>
                {
                    if (!string.IsNullOrWhiteSpace(trustedStaffAuthenticationScheme))
                    {
                        policy.AuthenticationSchemes.Add(trustedStaffAuthenticationScheme);
                    }

                    policy.Requirements.Add(new VerifiedIssueResolverRequirement());
                });
            });
            services.AddScoped<IAuthorizationHandler, VerifiedIssueResolverHandler>();
            services.AddTransient<IStartupFilter, IssueResolutionCorrelationStartupFilter>();
            services.AddScoped<IStaffIssueResolutionIdentity, StaffIssueResolutionIdentity>();
            services.TryAddScoped<ITrustedIssueResolutionStaffProvider, UnavailableStaffProvider>();
            services.TryAddScoped<IIssueResolutionAudit, UnavailableIssueResolutionAudit>();
            services.AddScoped<IIssueResolutionService, IssueResolutionService>();
            return services;
        }
    }

    public sealed class IssueResolutionStaffOptions
    {
        public string? AuthenticationScheme { get; }

        public IssueResolutionStaffOptions(string? authenticationScheme)
        {
            AuthenticationScheme = authenticationScheme;
        }
    }

    public sealed class VerifiedIssueResolverRequirement : IAuthorizationRequirement
    {
    }

    public sealed class VerifiedIssueResolverHandler
        : AuthorizationHandler<VerifiedIssueResolverRequirement>
    {
        private readonly IStaffIssueResolutionIdentity _identity;

        public VerifiedIssueResolverHandler(IStaffIssueResolutionIdentity identity)
        {
            _identity = identity;
        }

        protected override async Task HandleRequirementAsync(
            AuthorizationHandlerContext context, VerifiedIssueResolverRequirement requirement)
        {
            if (context.Resource is HttpContext httpContext &&
                await _identity.GetActorIdAsync(httpContext, httpContext.RequestAborted) != null)
            {
                context.Succeed(requirement);
            }
        }
    }

    public sealed class StaffIssueResolutionIdentity : IStaffIssueResolutionIdentity
    {
        private readonly IssueResolutionStaffOptions _options;
        private readonly IAuthenticationService _authentication;
        private readonly IAuthenticationSchemeProvider _schemes;
        private readonly ITrustedIssueResolutionStaffProvider _staffProvider;

        public StaffIssueResolutionIdentity(
            IssueResolutionStaffOptions options, IAuthenticationService authentication,
            IAuthenticationSchemeProvider schemes, ITrustedIssueResolutionStaffProvider staffProvider)
        {
            _options = options;
            _authentication = authentication;
            _schemes = schemes;
            _staffProvider = staffProvider;
        }

        public async Task<string?> GetActorIdAsync(
            HttpContext context, CancellationToken cancellationToken)
        {
            string? schemeName = _options.AuthenticationScheme;
            if (string.IsNullOrWhiteSpace(schemeName) ||
                schemeName == CookieAuthenticationDefaults.AuthenticationScheme)
            {
                return null;
            }

            AuthenticationScheme? scheme = await _schemes.GetSchemeAsync(schemeName);
            if (scheme == null || typeof(CookieAuthenticationHandler).IsAssignableFrom(
                    scheme.HandlerType))
            {
                return null;
            }

            AuthenticateResult ticket = await _authentication.AuthenticateAsync(context, schemeName);
            if (!ticket.Succeeded || ticket.Principal == null ||
                ticket.Ticket?.AuthenticationScheme != schemeName)
            {
                return null;
            }

            string? actorId = await _staffProvider.GetActorIdAsync(
                ticket.Principal, cancellationToken);
            if (actorId == null ||
                !Regex.IsMatch(actorId, @"\A[A-Za-z0-9._:@-]{1,128}\z",
                    RegexOptions.CultureInvariant))
            {
                return null;
            }

            return actorId;
        }
    }

    public sealed class UnavailableStaffProvider : ITrustedIssueResolutionStaffProvider
    {
        public Task<string?> GetActorIdAsync(
            ClaimsPrincipal staffPrincipal, CancellationToken cancellationToken)
        {
            return Task.FromResult<string?>(null);
        }
    }

    public sealed class UnavailableIssueResolutionAudit : IIssueResolutionAudit
    {
        public Task RecordAsync(
            DbConnection connection, DbTransaction transaction, Guid orderId,
            string resolution, string actorId, Guid correlationId, DateTimeOffset decidedAt,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException(
                "A transactional, durable issue-resolution audit writer is required.");
        }
    }
}
