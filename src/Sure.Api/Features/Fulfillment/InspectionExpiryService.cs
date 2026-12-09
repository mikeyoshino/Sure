using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api.Contracts;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Fulfillment
{
    public interface IInspectionExpiryService
    {
        Task<bool> ExpireInspectionAsync(Guid orderId, CancellationToken cancellationToken);
        Task<int> ExpireDueAsync(CancellationToken cancellationToken);
    }

    public sealed class InspectionExpiryService : IInspectionExpiryService
    {
        private readonly SureDbContext _db;
        private readonly TimeProvider _clock;
        private readonly DigitalTradingGate? _digitalGate;
        private readonly ISettlementMoneyInspector? _money;

        public InspectionExpiryService(
            SureDbContext db, TimeProvider clock,
            DigitalTradingGate? digitalGate = null, ISettlementMoneyInspector? money = null)
        {
            _db = db;
            _clock = clock;
            _digitalGate = digitalGate;
            _money = money;
        }

        public async Task<bool> ExpireInspectionAsync(Guid orderId, CancellationToken cancellationToken)
        {
            IDbContextTransaction? ownedTransaction = null;
            if (_db.Database.CurrentTransaction == null)
            {
                ownedTransaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            }
            await using IDbContextTransaction? transaction = ownedTransaction;
            Order? order = await _db.Orders.FromSqlInterpolated(
                $"SELECT * FROM orders WHERE id = {orderId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (order == null || order.Status != "inspection" ||
                order.BuyerConfirmedAt != null || order.ReleaseEligibleAt != null)
            {
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return false;
            }

            DateTimeOffset now = _clock.GetUtcNow();
            DateTimeOffset? deadline = await FulfillmentEligibility.GetDeadlineAsync(
                _db, orderId, cancellationToken);
            if (deadline == null || now < deadline.Value)
            {
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return false;
            }

            bool issueOpen = await _db.OrderIssues.AsNoTracking().AnyAsync(
                item => item.OrderId == orderId && item.ResolvedAt == null, cancellationToken);
            if (issueOpen)
            {
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return false;
            }

            if (!await FulfillmentEligibility.HasAppliedPaymentAsync(
                    _db, orderId, cancellationToken) ||
                await _db.Payouts.AsNoTracking().AnyAsync(
                    item => item.OrderId == orderId, cancellationToken))
            {
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return false;
            }
            DigitalFulfillment? digital = await _db.DigitalFulfillments.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
            if (digital != null && !await DigitalReleaseSafety.IsSafeAsync(
                _db, order, digital, _digitalGate, _money, now, cancellationToken))
            {
                return false;
            }

            order.ReleaseEligibleAt = now;
            order.Status = "completed";
            order.UpdatedAt = now;
            await _db.SaveChangesAsync(cancellationToken);
            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return true;
        }

        public async Task<int> ExpireDueAsync(CancellationToken cancellationToken)
        {
            // Read only candidate IDs here; each transition rechecks state and deadline under its own row lock.
            Guid[] candidates = await (
                from order in _db.Orders.AsNoTracking()
                join shipment in _db.OrderShipments.AsNoTracking()
                    on order.Id equals shipment.OrderId
                where order.Status == "inspection" && shipment.DeliveredAt != null
                select order.Id)
                .ToArrayAsync(cancellationToken);
            Guid[] digital = await (
                from order in _db.Orders.AsNoTracking()
                join fulfillment in _db.DigitalFulfillments.AsNoTracking()
                    on order.Id equals fulfillment.OrderId
                where order.Status == "inspection" && fulfillment.FirstRevealedAt != null
                select order.Id).ToArrayAsync(cancellationToken);
            int expired = 0;
            foreach (Guid orderId in candidates.Concat(digital))
            {
                _db.ChangeTracker.Clear();
                if (await ExpireInspectionAsync(orderId, cancellationToken))
                {
                    expired++;
                }
            }

            return expired;
        }
    }

    public sealed class InspectionExpiryWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly TimeProvider _clock;
        private readonly ILogger<InspectionExpiryWorker> _logger;

        public InspectionExpiryWorker(
            IServiceScopeFactory scopes, TimeProvider clock, ILogger<InspectionExpiryWorker> logger)
        {
            _scopes = scopes;
            _clock = clock;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromMinutes(1), _clock);
            try
            {
                do
                {
                    await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
                    IInspectionExpiryService expiry =
                        scope.ServiceProvider.GetRequiredService<IInspectionExpiryService>();
                    await expiry.ExpireDueAsync(stoppingToken);
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Inspection expiry worker failed.");
                throw new RequestProcessingException("Inspection expiry worker failed.", ex);
            }
        }
    }
}
