using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sure.Api.Persistence
{
    public sealed class SureDbContextFactory : IDesignTimeDbContextFactory<SureDbContext>
    {
        public SureDbContext CreateDbContext(string[] args)
        {
            string connectionString =
                Environment.GetEnvironmentVariable("ConnectionStrings__Sure")
                ?? "Host=localhost;Database=sure_design_only;Username=sure_design_only";

            DbContextOptions<SureDbContext> options =
                new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(connectionString,
                        database => database.MigrationsHistoryTable(
                            "__EFMigrationsHistory", "public"))
                    .Options;

            return new SureDbContext(options);
        }
    }
}
