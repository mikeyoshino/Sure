using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Persistence
{
    public sealed class SureDbContextModelTests
    {
        private static IModel GetModel()
        {
            using DbContext context = CreateContext();
            return context.GetService<IDesignTimeModel>().Model;
        }

        private static DbContext CreateContext()
        {
            SureDbContextFactory factory = new SureDbContextFactory();

            return factory.CreateDbContext(Array.Empty<string>());
        }

        [Fact]
        public void Model_ContainsExactlyThirteenDocumentedTables()
        {
            IModel model = GetModel();

            string[] tables = model.GetEntityTypes()
                .Select(entity => entity.GetTableName()!)
                .OrderBy(name => name)
                .ToArray();

            Assert.Equal(
                new[]
                {
                    "digital_delivery_payloads", "digital_fulfillments", "games",
                    "order_agreements", "order_issues", "order_shipments", "orders",
                    "payments", "payouts", "product_photos", "products",
                    "seller_bank_accounts", "users"
                },
                tables);
        }

        [Theory]
        [InlineData("users", "id,auth_subject,phone_e164,phone_verified_at,display_name,account_status,seller_status,verification_reference,terms_version,terms_accepted_at,privacy_notice_version,privacy_notice_shown_at,created_at,updated_at")]
        [InlineData("seller_bank_accounts", "id,user_id,bank_code,account_holder_name,account_reference,account_last4,verification_status,verified_at,is_active,created_at,updated_at")]
        [InlineData("products", "id,seller_id,share_token,status,title,description,condition,has_defects,defects_description,item_price_minor,shipping_fee_minor,currency,inspection_hours,revision,created_at,updated_at,product_type,digital_category,game_id,digital_payload_id")]
        [InlineData("product_photos", "id,product_id,storage_key,sort_order,caption,is_defect,created_at,updated_at")]
        [InlineData("orders", "id,order_number,product_id,buyer_id,status,reservation_expires_at,buyer_confirmed_at,release_eligible_at,created_at,updated_at")]
        [InlineData("order_agreements", "order_id,product_revision,product_snapshot,currency,item_price_minor,shipping_fee_minor,buyer_fee_minor,seller_fee_minor,inspection_hours,terms_version,agreed_at")]
        [InlineData("order_shipments", "order_id,recipient_name,recipient_phone_e164,recipient_address,carrier,tracking_number,shipped_at,delivered_at,created_at,updated_at")]
        [InlineData("order_issues", "order_id,description,resolution,opened_at,resolved_at")]
        [InlineData("payments", "id,order_id,provider,provider_payment_id,idempotency_key,method,amount_minor,currency,status,paid_at,refunded_at,applied_at,created_at,updated_at")]
        [InlineData("payouts", "id,order_id,seller_bank_account_id,provider,amount_minor,currency,idempotency_key,provider_transfer_id,status,paid_at,failure_reason,created_at,updated_at")]
        [InlineData("games", "id,name,normalized_name,status,created_by,created_at")]
        [InlineData("digital_delivery_payloads", "id,product_id,order_id,payload_version,crypto_version,kms_key_version,wrapped_dek,nonce,ciphertext,created_at,purged_at")]
        [InlineData("digital_fulfillments", "order_id,payload_id,ready_at,first_revealed_at,first_reveal_key,retention_expires_at")]
        public void Model_MapsExactlyTheDocumentedColumns(string table, string columnList)
        {
            IModel model = GetModel();
            IEntityType entity = Assert.Single(
                model.GetEntityTypes(),
                mapped => mapped.GetTableName() == table);
            StoreObjectIdentifier store = StoreObjectIdentifier.Table(table, entity.GetSchema());

            string[] columns = entity.GetProperties()
                .Select(property => property.GetColumnName(store)!)
                .OrderBy(column => column)
                .ToArray();
            Assert.Equal(columnList.Split(',').OrderBy(column => column), columns);
        }

        [Fact]
        public void Model_MapsCurrencySnapshotAndInstantsToPostgreSqlTypes()
        {
            IModel model = GetModel();
            foreach (string table in new[] { "products", "order_agreements", "payments", "payouts" })
            {
                IEntityType entity = Assert.Single(
                    model.GetEntityTypes(),
                    mapped => mapped.GetTableName() == table);
                Assert.Equal("character(3)", entity.FindProperty("Currency")!.GetColumnType());
            }

            IEntityType agreement = Assert.Single(
                model.GetEntityTypes(),
                mapped => mapped.GetTableName() == "order_agreements");
            Assert.Equal("jsonb", agreement.FindProperty("ProductSnapshot")!.GetColumnType());

            foreach (IEntityType entity in model.GetEntityTypes())
            {
                foreach (IProperty property in entity.GetProperties())
                {
                    if (property.ClrType == typeof(DateTimeOffset) ||
                        property.ClrType == typeof(DateTimeOffset?))
                    {
                        Assert.Equal("timestamp with time zone", property.GetColumnType());
                    }
                }
            }
        }

        [Theory]
        [InlineData("seller_bank_accounts", "UserId", "is_active")]
        [InlineData("orders", "ProductId", "status")]
        [InlineData("payments", "OrderId", "applied_at")]
        [InlineData("payouts", "OrderId", "status")]
        public void Model_ProvidesPartialUniqueIndexes(string table, string property, string predicate)
        {
            IEntityType entity = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == table);

            Assert.Contains(
                entity.GetIndexes(),
                index => index.IsUnique &&
                    index.Properties.Select(indexProperty => indexProperty.Name)
                        .SequenceEqual(new[] { property }) &&
                    index.GetFilter()!.Contains(predicate, StringComparison.Ordinal));
        }

        [Fact]
        public void Model_MapsSharedOrderPrimaryKeysAndRequiredForeignKeys()
        {
            IModel model = GetModel();
            foreach (string table in new[] { "order_agreements", "order_shipments", "order_issues" })
            {
                IEntityType entity = Assert.Single(
                    model.GetEntityTypes(),
                    mapped => mapped.GetTableName() == table);
                Assert.Equal("order_id", Assert.Single(entity.FindPrimaryKey()!.Properties).GetColumnName());
                Assert.Single(entity.GetForeignKeys());
                Assert.True(Assert.Single(entity.GetForeignKeys()).IsRequired);
            }
        }

        [Theory]
        [InlineData("seller_bank_accounts", "UserId", "users")]
        [InlineData("products", "SellerId", "users")]
        [InlineData("product_photos", "ProductId", "products")]
        [InlineData("orders", "ProductId", "products")]
        [InlineData("orders", "BuyerId", "users")]
        [InlineData("order_agreements", "OrderId", "orders")]
        [InlineData("order_shipments", "OrderId", "orders")]
        [InlineData("order_issues", "OrderId", "orders")]
        [InlineData("payments", "OrderId", "orders")]
        [InlineData("payouts", "OrderId", "orders")]
        [InlineData("payouts", "SellerBankAccountId", "seller_bank_accounts")]
        public void Model_RequiresDocumentedForeignKeys(
            string table, string foreignKeyProperty, string principalTable)
        {
            IEntityType entity = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == table);

            Assert.Contains(
                entity.GetForeignKeys(),
                foreignKey => foreignKey.IsRequired &&
                    foreignKey.Properties.Select(property => property.Name)
                        .SequenceEqual(new[] { foreignKeyProperty }) &&
                    foreignKey.PrincipalEntityType.GetTableName() == principalTable);
        }

        [Theory]
        [InlineData("users", "ux_users_auth_subject")]
        [InlineData("users", "ux_users_phone_e164")]
        [InlineData("products", "ux_products_share_token")]
        [InlineData("orders", "ux_orders_order_number")]
        [InlineData("payments", "ux_payments_idempotency_key")]
        [InlineData("payments", "ux_payments_provider_payment_id")]
        [InlineData("payouts", "ux_payouts_idempotency_key")]
        [InlineData("payouts", "ux_payouts_provider_transfer_id")]
        public void Model_MapsDocumentedUniqueKeys(string table, string indexName)
        {
            IEntityType entity = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == table);

            Assert.Contains(entity.GetIndexes(), index => index.IsUnique &&
                index.GetDatabaseName() == indexName);
        }

        [Theory]
        [InlineData("users", "DisplayName", 40)]
        [InlineData("products", "Title", 100)]
        [InlineData("products", "Description", 1500)]
        [InlineData("products", "DefectsDescription", 1000)]
        [InlineData("product_photos", "Caption", 100)]
        [InlineData("seller_bank_accounts", "AccountLast4", 4)]
        [InlineData("order_shipments", "RecipientName", 120)]
        [InlineData("order_shipments", "RecipientAddress", 700)]
        [InlineData("order_shipments", "TrackingNumber", 60)]
        [InlineData("order_issues", "Description", 1500)]
        public void Model_MapsDocumentedLengthLimits(string table, string property, int length)
        {
            IEntityType entity = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == table);

            Assert.Equal(length, entity.FindProperty(property)!.GetMaxLength());
        }

        [Fact]
        public void Model_DeclaresStateAndMoneyCheckConstraints()
        {
            IModel model = GetModel();
            foreach (string table in new[]
            {
                "users", "seller_bank_accounts", "products", "product_photos",
                "orders", "order_agreements", "order_issues", "payments", "payouts"
            })
            {
                IEntityType entity = Assert.Single(
                    model.GetEntityTypes(),
                    mapped => mapped.GetTableName() == table);
                Assert.NotEmpty(entity.GetCheckConstraints());
            }
        }

        [Fact]
        public void AgreementAmountCheck_UsesNumericForPotentiallyLargeBigintSum()
        {
            IEntityType agreement = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == "order_agreements");
            string sql = Assert.Single(
                agreement.GetCheckConstraints(),
                check => check.Name == "ck_order_agreements_amounts").Sql;

            Assert.Contains("item_price_minor::numeric + shipping_fee_minor::numeric", sql);
        }

        [Fact]
        public void AgreementAmountCheck_RejectsUnsafeBuyerTotalAndZeroSellerTotal()
        {
            IEntityType agreement = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == "order_agreements");
            string sql = Assert.Single(
                agreement.GetCheckConstraints(),
                check => check.Name == "ck_order_agreements_amounts").Sql;

            Assert.Contains(
                "item_price_minor::numeric + shipping_fee_minor::numeric + buyer_fee_minor::numeric <= 9007199254740991",
                sql);
            Assert.Contains(
                "item_price_minor::numeric + shipping_fee_minor::numeric - seller_fee_minor::numeric > 0",
                sql);
            Assert.Contains("item_price_minor BETWEEN 1 AND 9007199254740991", sql);
            Assert.Contains("shipping_fee_minor BETWEEN 0 AND 9007199254740991", sql);
            Assert.Contains("buyer_fee_minor BETWEEN 0 AND 9007199254740991", sql);
            Assert.Contains("seller_fee_minor BETWEEN 0 AND 9007199254740991", sql);
            Assert.Contains(
                "item_price_minor::numeric + shipping_fee_minor::numeric - seller_fee_minor::numeric <= 9007199254740991",
                sql);
        }

        [Fact]
        public void PaymentEvidence_RequiresProviderTimestampsForSucceededAndRefunded()
        {
            IEntityType payment = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == "payments");

            Assert.Contains(
                payment.GetCheckConstraints(),
                check => check.Sql.Contains("status <> 'succeeded' OR paid_at IS NOT NULL"));
            Assert.Contains(
                payment.GetCheckConstraints(),
                check => check.Sql.Contains("status <> 'refunded' OR refunded_at IS NOT NULL"));
        }

        [Fact]
        public void PayoutSuccess_RequiresProviderConfirmedPaymentTimestamp()
        {
            IEntityType payout = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == "payouts");
            string sql = Assert.Single(
                payout.GetCheckConstraints(),
                check => check.Name == "ck_payouts_paid").Sql;

            Assert.Contains("(status = 'succeeded') = (paid_at IS NOT NULL)", sql);
        }

        [Fact]
        public void IssueResolution_RequiresBothResolutionAndResolvedTimestamp()
        {
            IEntityType issue = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == "order_issues");
            string sql = Assert.Single(
                issue.GetCheckConstraints(),
                check => check.Name == "ck_order_issues_resolution").Sql;

            Assert.Contains("resolution IS NOT NULL AND resolution IN", sql);
        }

        [Fact]
        public void ShipmentSubmission_RequiresCarrierTrackingAndShippedTimeTogether()
        {
            IEntityType shipment = Assert.Single(
                GetModel().GetEntityTypes(),
                mapped => mapped.GetTableName() == "order_shipments");
            string sql = Assert.Single(
                shipment.GetCheckConstraints(),
                check => check.Name == "ck_order_shipments_tracking").Sql;

            Assert.Contains("carrier IS NULL AND tracking_number IS NULL AND shipped_at IS NULL", sql);
            Assert.Contains("carrier IS NOT NULL AND tracking_number IS NOT NULL AND shipped_at IS NOT NULL", sql);
        }

        [Fact]
        public void Migration_CreatesTenTablesAndDatabaseEnforcedInvariants()
        {
            using DbContext context = CreateContext();
            string sql = context.GetService<IMigrator>().GenerateScript();

            foreach (string table in new[]
            {
                "users", "seller_bank_accounts", "products", "product_photos",
                "orders", "order_agreements", "order_shipments", "order_issues",
                "payments", "payouts"
            })
            {
                Assert.Contains($"CREATE TABLE {table}", sql);
            }

            Assert.Contains("DEFERRABLE INITIALLY DEFERRED", sql);
            Assert.Contains("CREATE TRIGGER trg_order_agreements_immutable", sql);
            Assert.Contains("CREATE TRIGGER trg_seller_bank_accounts_identity_immutable", sql);
            Assert.Contains("CREATE TRIGGER trg_products_seller_immutable", sql);
            Assert.Contains("CREATE TRIGGER trg_orders_identity_immutable", sql);
            Assert.Contains("CREATE TRIGGER trg_order_shipments_evidence_immutable", sql);
            Assert.Contains("ROW(NEW.carrier, NEW.tracking_number, NEW.shipped_at)", sql);
            Assert.Contains("OLD.carrier IS NOT NULL OR OLD.tracking_number IS NOT NULL OR OLD.shipped_at IS NOT NULL", sql);
            Assert.Contains("CREATE TRIGGER trg_payments_applied_immutable", sql);
            Assert.Contains("NEW.method IS DISTINCT FROM OLD.method", sql);
            Assert.Contains("CREATE TRIGGER trg_order_issues_resolution_immutable", sql);
            Assert.Contains("ROW(NEW.order_id, NEW.description, NEW.opened_at)", sql);
            Assert.Contains("OLD.resolved_at IS NOT NULL", sql);
            Assert.Contains("BEFORE UPDATE OR DELETE ON order_issues", sql);
            Assert.Contains("CREATE TRIGGER trg_product_photos_key_immutable", sql);
            Assert.Contains("CREATE TRIGGER trg_payouts_destination_guard", sql);
            Assert.Contains("payout_user_id <> seller_user_id", sql);
            Assert.Contains("CREATE VIEW sure.order_amounts_and_deadline", sql);
            Assert.Contains("agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric + agreement.buyer_fee_minor::numeric AS buyer_total_minor", sql);
            Assert.Contains("agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric - agreement.seller_fee_minor::numeric AS seller_total_minor", sql);
            Assert.Contains("shipment.delivered_at + agreement.inspection_hours * INTERVAL '1 hour' AS inspection_deadline_at", sql);
            Assert.Contains("DROP VIEW sure.order_amounts_and_deadline", context.GetService<IMigrator>().GenerateScript(
                fromMigration: "20261201174159_InitialSureSchema",
                toMigration: "0"));
        }
    }
}
