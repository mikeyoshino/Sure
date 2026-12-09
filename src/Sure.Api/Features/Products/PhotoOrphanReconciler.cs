using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Products
{
    public sealed class PhotoOrphanReconciler
    {
        private static readonly TimeSpan GracePeriod = TimeSpan.FromHours(24);
        private readonly SureDbContext _db;
        private readonly IProductPhotoStorage _storage;
        private readonly TimeProvider _clock;

        public PhotoOrphanReconciler(
            SureDbContext db, IProductPhotoStorage storage, TimeProvider clock)
        {
            _db = db;
            _storage = storage;
            _clock = clock;
        }

        public async Task<int> ReconcileAsync(CancellationToken cancellationToken)
        {
            if (_storage is not FileSystemProductPhotoStorage filesystem)
            {
                throw new InvalidOperationException(
                    "Filesystem photo storage must be configured for reconciliation.");
            }

            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            await PhotoStorageLock.AcquireAsync(_db, cancellationToken);
            int deleted = 0;
            List<Exception> failures = new List<Exception>();
            DateTimeOffset cutoff = _clock.GetUtcNow().Subtract(GracePeriod);
            foreach (string key in filesystem.GetStaleKeys(cutoff))
            {
                bool referenced = await _db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (
                        SELECT 1 FROM product_photos WHERE storage_key = {key}
                    ) OR EXISTS (
                        SELECT 1 FROM order_agreements
                        WHERE strpos(product_snapshot::text, {key}) > 0
                    ) AS "Value"
                    """).SingleAsync(cancellationToken);
                if (referenced)
                {
                    continue;
                }

                try
                {
                    await filesystem.DeleteOrphanAsync(key, cancellationToken);
                    deleted++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures.Add(ex);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            if (failures.Count > 0)
            {
                throw new AggregateException(
                    "One or more orphaned product photos could not be removed.",
                    failures);
            }

            return deleted;
        }
    }
}
