using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sure.Api.Persistence.Development
{
    public sealed class DevelopmentAuthDbContextFactory
        : IDesignTimeDbContextFactory<DevelopmentAuthDbContext>
    {
        public DevelopmentAuthDbContext CreateDbContext(string[] args)
        {
            string connectionString =
                Environment.GetEnvironmentVariable("ConnectionStrings__Sure")
                ?? "Host=localhost;Database=sure_design_only;Username=sure_design_only";
            DbContextOptions<DevelopmentAuthDbContext> options =
                new DbContextOptionsBuilder<DevelopmentAuthDbContext>()
                    .UseNpgsql(connectionString,
                        database => database.MigrationsHistoryTable(
                            "__EFMigrationsHistory", "sure_dev"))
                    .Options;
            return new DevelopmentAuthDbContext(options);
        }
    }
}
