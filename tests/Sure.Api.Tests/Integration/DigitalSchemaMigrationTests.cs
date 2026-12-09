using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Integration
{
    public sealed class DigitalSchemaMigrationTests
    {
        [Fact]
        public void DigitalMigration_IsDiscoveredByEf()
        {
            using SureDbContext context = new SureDbContext(
                new DbContextOptionsBuilder<SureDbContext>().UseNpgsql(
                    "Host=127.0.0.1;Database=unused;Username=unused").Options);
            Assert.Contains("20261203074106_DigitalTradingFoundation",
                context.Database.GetMigrations());
        }

        [PostgreSqlFact]
        public async Task ForwardMigration_PreservesPhysicalEvidenceAndConstrainsDigitalReferences()
        {
            NpgsqlConnectionStringBuilder settings = new NpgsqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("ConnectionStrings__Sure"));
            await using NpgsqlConnection admin = new NpgsqlConnection(settings.ConnectionString);
            await admin.OpenAsync();
            string databaseName = $"sure_migration_{Guid.NewGuid():N}";
            await ExecuteAsync(admin, $"CREATE DATABASE {databaseName}");
            settings.Database = databaseName;
            settings.Pooling = false;
            try
            {
                await AssertMigrationAsync(settings.ConnectionString);
            }
            finally
            {
                await ExecuteAsync(admin, $"DROP DATABASE {databaseName} WITH (FORCE)");
            }
        }

        private static async Task AssertMigrationAsync(string connectionString)
        {
            await using SureDbContext context = new SureDbContext(
                new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(connectionString, database =>
                        database.MigrationsHistoryTable("__EFMigrationsHistory", "public")).Options);
            IMigrator migrator = context.GetService<IMigrator>();
            const string initial = "20261201174159_InitialSureSchema";
            await migrator.MigrateAsync(initial);
            await using NpgsqlConnection connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await ExecuteAsync(connection,
                """
                INSERT INTO users (id, auth_subject, phone_e164, phone_verified_at, display_name,
                    account_status, seller_status, terms_version, terms_accepted_at, privacy_notice_version,
                    privacy_notice_shown_at, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000001', 'schema-seller', '+66812345678', now(),
                    'Seller', 'active', 'not_started', 'v1', now(), 'v1', now(), now(), now()),
                    ('00000000-0000-0000-0000-000000000002', 'schema-buyer', '+66812345679', now(),
                    'Buyer', 'active', 'not_started', 'v1', now(), 'v1', now(), now(), now());
                INSERT INTO products (id, seller_id, status, share_token, title, description, condition,
                    has_defects, item_price_minor, shipping_fee_minor, currency, inspection_hours,
                    revision, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000001',
                    'active', 'old-link', 'Old item', 'Old description', 'good', false, 100, 5, 'THB', 24, 4, now(), now());
                INSERT INTO product_photos (id, product_id, storage_key, sort_order, is_defect, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000020', '00000000-0000-0000-0000-000000000010',
                    'original-photo', 0, false, now(), now());
                INSERT INTO orders (id, product_id, buyer_id, order_number, status, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000030', '00000000-0000-0000-0000-000000000010',
                    '00000000-0000-0000-0000-000000000002', 'OLD-1', 'completed', now(), now());
                INSERT INTO order_agreements (order_id, product_revision, product_snapshot, currency,
                    item_price_minor, shipping_fee_minor, buyer_fee_minor, seller_fee_minor, inspection_hours, terms_version, agreed_at)
                VALUES ('00000000-0000-0000-0000-000000000030', 4, '{"title":"Old item"}', 'THB', 100, 5, 0, 0, 24, 'v1', now());
                """);

            await migrator.MigrateAsync();
            Assert.Contains("20261203074106_DigitalTradingFoundation",
                await context.Database.GetAppliedMigrationsAsync());
            Assert.False(context.Database.HasPendingModelChanges());
            Assert.Equal(13L, await ScalarAsync(connection,
                "SELECT count(*) FROM pg_tables WHERE schemaname IN ('public','sure') AND tablename <> '__EFMigrationsHistory'"));
            Assert.Equal("physical|old-link|good|5|4|original-photo|{\"title\": \"Old item\"}",
                await ScalarAsync(connection,
                    """
                    SELECT product_type || '|' || share_token || '|' || condition || '|' || products.shipping_fee_minor ||
                        '|' || revision || '|' || storage_key || '|' || product_snapshot::text
                    FROM products JOIN product_photos ON products.id=product_photos.product_id
                    JOIN orders ON orders.product_id=products.id JOIN order_agreements ON orders.id=order_id
                    """));

            await ExecuteAsync(connection,
                """
                INSERT INTO products (id, seller_id, status, product_type, currency, shipping_fee_minor, inspection_hours, revision, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000001',
                    'draft', 'digital', 'THB', 0, 24, 1, now(), now()),
                    ('00000000-0000-0000-0000-000000000012', '00000000-0000-0000-0000-000000000001',
                    'draft', 'digital', 'THB', 0, 24, 1, now(), now());
                INSERT INTO orders (id, product_id, buyer_id, order_number, status, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000031', '00000000-0000-0000-0000-000000000011',
                    '00000000-0000-0000-0000-000000000002', 'DIG-1', 'awaiting_shipment', now(), now());
                INSERT INTO digital_delivery_payloads (id, product_id, order_id, payload_version, crypto_version,
                    kms_key_version, wrapped_dek, nonce, ciphertext, created_at)
                VALUES ('00000000-0000-0000-0000-000000000040','00000000-0000-0000-0000-000000000011',
                    NULL, 1, 1, 'key-v1', decode('aa','hex'), decode(repeat('00',12),'hex'), decode(repeat('aa',17),'hex'), now()),
                    ('00000000-0000-0000-0000-000000000041','00000000-0000-0000-0000-000000000011',
                    '00000000-0000-0000-0000-000000000031', 1, 1, 'key-v1', decode('aa','hex'),
                    decode(repeat('00',12),'hex'), decode(repeat('aa',17),'hex'), now());
                UPDATE products SET digital_payload_id='00000000-0000-0000-0000-000000000040', revision=2
                    WHERE id='00000000-0000-0000-0000-000000000011';
                INSERT INTO digital_fulfillments (order_id,payload_id)
                VALUES ('00000000-0000-0000-0000-000000000031','00000000-0000-0000-0000-000000000041');
                """);

            await RejectAsync(connection, """
                UPDATE products SET digital_payload_id='00000000-0000-0000-0000-000000000040', revision=2
                WHERE id='00000000-0000-0000-0000-000000000012'
                """);
            await RejectAsync(connection, """
                UPDATE products SET digital_payload_id='00000000-0000-0000-0000-000000000041', revision=3
                WHERE id='00000000-0000-0000-0000-000000000011'
                """);
            await RejectAsync(connection, """
                UPDATE digital_delivery_payloads SET nonce=NULL WHERE id='00000000-0000-0000-0000-000000000040'
                """);
            await RejectAsync(connection, """
                UPDATE digital_fulfillments SET first_revealed_at=now(), first_reveal_key=gen_random_uuid()
                """);
            await RejectAsync(connection, """
                UPDATE digital_fulfillments SET payload_id='00000000-0000-0000-0000-000000000040'
                """);
            await RejectAsync(connection, """
                UPDATE product_photos SET product_id='00000000-0000-0000-0000-000000000011'
                """);
            await RejectAsync(connection, """
                UPDATE products SET product_type='digital', condition=NULL, shipping_fee_minor=0,
                    status='draft', revision=5 WHERE id='00000000-0000-0000-0000-000000000010'
                """);
            await RejectAsync(connection, """
                INSERT INTO order_shipments (order_id, recipient_name, recipient_phone_e164,
                    recipient_address, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000031', 'Buyer', '+66812345679', 'Address', now(), now())
                """);
            await ExecuteAsync(connection, """
                INSERT INTO order_agreements (order_id, product_revision, product_snapshot, currency, item_price_minor,
                    shipping_fee_minor, buyer_fee_minor, seller_fee_minor, inspection_hours, terms_version, agreed_at)
                VALUES ('00000000-0000-0000-0000-000000000031', 2, '{"productType":"digital"}', 'THB', 100, 0, 0, 0, 24, 'v1', now())
                """);
            Assert.Equal(DBNull.Value, await ScalarAsync(connection, """
                SELECT inspection_deadline_at FROM sure.order_amounts_and_deadline
                WHERE order_id='00000000-0000-0000-0000-000000000031'
                """));
            await ExecuteAsync(connection, """
                UPDATE digital_fulfillments SET ready_at='2026-12-03T03:00:00Z',
                    first_revealed_at='2026-12-03T04:00:00Z', first_reveal_key=gen_random_uuid()
                """);
            Assert.Equal(new DateTime(2026, 12, 4, 4, 0, 0, DateTimeKind.Utc), await ScalarAsync(connection, """
                SELECT inspection_deadline_at FROM sure.order_amounts_and_deadline
                WHERE order_id='00000000-0000-0000-0000-000000000031'
                """));
            await RejectAsync(connection, """
                UPDATE digital_fulfillments SET first_revealed_at='2026-12-03T05:00:00Z'
                """);
            await ExecuteAsync(connection, """
                UPDATE digital_delivery_payloads SET wrapped_dek=NULL, nonce=NULL, ciphertext=NULL, purged_at=now()
                WHERE id='00000000-0000-0000-0000-000000000040'
                """);
            await RejectAsync(connection, """
                UPDATE products SET status='active', share_token='new-digital-link', title='New item', description='Digital',
                    has_defects=false, digital_category='digital_code', item_price_minor=100, revision=3
                WHERE id='00000000-0000-0000-0000-000000000011'
                """);
        }

        private static async Task RejectAsync(NpgsqlConnection connection, string sql)
        {
            PostgresException exception = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await ExecuteAsync(connection, sql);
            });
            Assert.Contains(exception.SqlState, new[] { PostgresErrorCodes.CheckViolation, PostgresErrorCodes.ForeignKeyViolation });
        }

        private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
        {
            await using NpgsqlCommand command = new NpgsqlCommand(sql, connection);
            return await command.ExecuteScalarAsync();
        }

        private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
        {
            await using NpgsqlCommand command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
