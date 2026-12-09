using Microsoft.EntityFrameworkCore;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Products
{
    internal static class PhotoStorageLock
    {
        private const long AdvisoryKey = 7381150376638L;

        public static async Task AcquireAsync(
            SureDbContext database, CancellationToken cancellationToken)
        {
            await database.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({AdvisoryKey})", cancellationToken);
        }
    }
}
