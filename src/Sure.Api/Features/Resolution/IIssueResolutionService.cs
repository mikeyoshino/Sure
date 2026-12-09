using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Sure.Api.Features.Orders;

namespace Sure.Api.Features.Resolution
{
    public interface IIssueResolutionService
    {
        Task<OrderResponse> ResolveAsync(
            Guid orderId, string resolution, string actorId, Guid correlationId,
            CancellationToken cancellationToken);
    }

    // The provider must verify the actor using the dedicated staff authentication ticket,
    // not any self-asserted member claim or seller status.
    public interface ITrustedIssueResolutionStaffProvider
    {
        Task<string?> GetActorIdAsync(
            ClaimsPrincipal staffPrincipal, CancellationToken cancellationToken);
    }

    public interface IStaffIssueResolutionIdentity
    {
        Task<string?> GetActorIdAsync(
            HttpContext context, CancellationToken cancellationToken);
    }

    // The implementation must persist the decision with the supplied PostgreSQL transaction.
    // A logger or an in-memory queue is not an audit implementation.
    public interface IIssueResolutionAudit
    {
        Task RecordAsync(
            DbConnection connection, DbTransaction transaction, Guid orderId,
            string resolution, string actorId, Guid correlationId, DateTimeOffset decidedAt,
            CancellationToken cancellationToken);
    }
}
