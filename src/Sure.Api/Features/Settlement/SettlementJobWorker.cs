using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Settlement
{
    public sealed class SettlementJobBatch
    {
        private readonly SureDbContext _database;
        private readonly ISettlementOperations _operations;
        private readonly TimeProvider _clock;
        private readonly ILogger<SettlementJobBatch> _logger;

        public SettlementJobBatch(
            SureDbContext database, ISettlementOperations operations,
            TimeProvider clock, ILogger<SettlementJobBatch> logger)
        {
            _database = database;
            _operations = operations;
            _clock = clock;
            _logger = logger;
        }

        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            Guid cursor = Guid.Empty;
            while (true)
            {
                Guid[] ids = await _database.Database.SqlQueryRaw<Guid>(
                    """
                    SELECT id AS "Value" FROM orders
                    WHERE id > {0} AND status IN
                        ('awaiting_payment', 'completed', 'issue_open')
                    ORDER BY id LIMIT 100
                    """, cursor).ToArrayAsync(cancellationToken);
                if (ids.Length == 0)
                {
                    return;
                }

                foreach (Guid orderId in ids)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        await RunOrderAsync(orderId, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (RequestProcessingException)
                    {
                        // Next scan reclaims the durable order/payment/payout state.
                    }
                    finally
                    {
                        _database.ChangeTracker.Clear();
                    }
                }

                cursor = ids[^1];
            }
        }

        private async Task RunOrderAsync(Guid orderId, CancellationToken cancellationToken)
        {
            try
            {
                Order? order = await _database.Orders.AsNoTracking()
                    .SingleOrDefaultAsync(candidate => candidate.Id == orderId,
                        cancellationToken);
                if (order == null)
                {
                    return;
                }

                if (order.Status == "awaiting_payment")
                {
                    await _operations.RecoverPendingPaymentAsync(orderId, cancellationToken);
                    if (order.ReservationExpiresAt <= _clock.GetUtcNow())
                    {
                        await _operations.ExpireReservationAsync(orderId, cancellationToken);
                    }
                }
                else if (order.Status == "completed")
                {
                    await _operations.ProcessPayoutAsync(orderId, cancellationToken);
                    Payout? prepared = await _operations.PreparePayoutAsync(
                        orderId, cancellationToken);
                    if (prepared != null)
                    {
                        await _operations.ProcessPayoutAsync(orderId, cancellationToken);
                    }
                }
                else if (order.Status == "issue_open")
                {
                    await _operations.ProcessFullRefundAsync(orderId, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Provider exception text can contain account data; log only safe metadata.
                _logger.LogError("Settlement job failed for {OrderId}; {ErrorType}.",
                    orderId, ex.GetType().Name);
                throw new RequestProcessingException("Settlement job failed.", ex);
            }
        }
    }

    public sealed class SettlementJobWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly TimeProvider _clock;
        private readonly ILogger<SettlementJobWorker> _logger;

        public SettlementJobWorker(
            IServiceScopeFactory scopes, TimeProvider clock, ILogger<SettlementJobWorker> logger)
        {
            _scopes = scopes;
            _clock = clock;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
                    SettlementJobBatch batch = scope.ServiceProvider
                        .GetRequiredService<SettlementJobBatch>();
                    await batch.RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError("Settlement scan failed; {ErrorType}.",
                        ex.GetType().Name);
                }

                await Task.Delay(TimeSpan.FromSeconds(30), _clock, stoppingToken);
            }
        }
    }
}
