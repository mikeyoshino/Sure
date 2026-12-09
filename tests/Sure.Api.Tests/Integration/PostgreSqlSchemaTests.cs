using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sure.Api.Persistence;
using Xunit;

namespace Sure.Api.Tests.Integration
{
    public sealed class PostgreSqlSchemaTests
    {
        [PostgreSqlFact]
        public async Task InitialMigration_WhenApplied_HasTenBusinessTablesAndCalculatedView()
        {
            await using NpgsqlConnection connection = CreateConnection();
            await connection.OpenAsync();

            await using NpgsqlCommand tableCount = new NpgsqlCommand(
                """
                SELECT count(*)
                FROM information_schema.tables
                WHERE table_schema = 'public'
                  AND table_name IN (
                      'users', 'seller_bank_accounts', 'products', 'product_photos',
                      'orders', 'order_agreements', 'order_shipments', 'order_issues',
                      'payments', 'payouts')
                """,
                connection);
            Assert.Equal(10L, await tableCount.ExecuteScalarAsync());

            await using NpgsqlCommand view = new NpgsqlCommand(
                "SELECT to_regclass('sure.order_amounts_and_deadline') IS NOT NULL",
                connection);
            Assert.Equal(true, await view.ExecuteScalarAsync());
        }

        [PostgreSqlFact]
        public async Task InitialMigration_WhenSureSchemaExists_ReadsPublicMigrationHistory()
        {
            await using SureDbContext context =
                new SureDbContextFactory().CreateDbContext(Array.Empty<string>());

            IEnumerable<string> applied = await context.Database.GetAppliedMigrationsAsync();

            Assert.Contains("20261201174159_InitialSureSchema", applied);
        }

        [PostgreSqlFact]
        public async Task BankAccount_WhenActivatedWithoutVerification_PostgreSqlRejectsIt()
        {
            await using NpgsqlConnection connection = CreateConnection();
            await connection.OpenAsync();
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
            Guid userId = Guid.NewGuid();

            await using NpgsqlCommand user = new NpgsqlCommand(
                """
                INSERT INTO users
                    (id, auth_subject, phone_e164, phone_verified_at, display_name,
                     account_status, seller_status, terms_version, terms_accepted_at,
                     privacy_notice_version, privacy_notice_shown_at, created_at, updated_at)
                VALUES
                    (@id, @subject, @phone, now(), 'Test seller', 'active', 'not_started',
                     'v1', now(), 'v1', now(), now(), now())
                """,
                connection,
                transaction);
            user.Parameters.AddWithValue("id", userId);
            user.Parameters.AddWithValue("subject", userId.ToString());
            user.Parameters.AddWithValue(
                "phone",
                $"+66{RandomNumberGenerator.GetInt32(100000000, 1000000000)}");
            await user.ExecuteNonQueryAsync();

            await using NpgsqlCommand account = new NpgsqlCommand(
                """
                INSERT INTO seller_bank_accounts
                    (id, user_id, bank_code, account_holder_name, account_reference,
                     account_last4, verification_status, is_active, created_at, updated_at)
                VALUES
                    (@id, @userId, 'test', 'Test seller', @reference,
                     '1234', 'pending', true, now(), now())
                """,
                connection,
                transaction);
            account.Parameters.AddWithValue("id", Guid.NewGuid());
            account.Parameters.AddWithValue("userId", userId);
            account.Parameters.AddWithValue("reference", Guid.NewGuid().ToString());

            PostgresException exception = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await account.ExecuteNonQueryAsync();
            });

            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            Assert.Equal("ck_seller_bank_accounts_active_verified", exception.ConstraintName);
            await transaction.RollbackAsync();
        }

        private static NpgsqlConnection CreateConnection()
        {
            string connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")
                ?? throw new InvalidOperationException(
                    "ConnectionStrings__Sure is required for PostgreSQL integration tests.");

            return new NpgsqlConnection(connectionString);
        }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class PostgreSqlFactAttribute : FactAttribute
    {
        public PostgreSqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(
                    Environment.GetEnvironmentVariable("ConnectionStrings__Sure")))
            {
                Skip = "Set ConnectionStrings__Sure to run PostgreSQL integration tests.";
            }
        }
    }
}
