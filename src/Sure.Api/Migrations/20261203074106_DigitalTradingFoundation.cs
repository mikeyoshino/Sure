using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sure.Api.Migrations
{
    /// <inheritdoc />
    public partial class DigitalTradingFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_products_published_fields",
                table: "products");

            migrationBuilder.AddColumn<string>(
                name: "digital_category",
                table: "products",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "digital_payload_id",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "game_id",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "product_type",
                table: "products",
                type: "text",
                nullable: false,
                defaultValue: "physical");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_orders_id_product_id",
                table: "orders",
                columns: new[] { "id", "product_id" });

            migrationBuilder.CreateTable(
                name: "digital_delivery_payloads",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payload_version = table.Column<int>(type: "integer", nullable: false),
                    crypto_version = table.Column<short>(type: "smallint", nullable: false),
                    kms_key_version = table.Column<string>(type: "text", nullable: false),
                    wrapped_dek = table.Column<byte[]>(type: "bytea", nullable: true),
                    nonce = table.Column<byte[]>(type: "bytea", nullable: true),
                    ciphertext = table.Column<byte[]>(type: "bytea", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    purged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_digital_delivery_payloads", x => x.id);
                    table.UniqueConstraint("ak_digital_payload_id_product_id", x => new { x.id, x.product_id });
                    table.CheckConstraint("ck_digital_payload_envelope", "kms_key_version <> '' AND (\r\n    (purged_at IS NULL AND wrapped_dek IS NOT NULL AND octet_length(wrapped_dek) > 0\r\n        AND nonce IS NOT NULL AND octet_length(nonce) = 12\r\n        AND ciphertext IS NOT NULL AND octet_length(ciphertext) >= 16)\r\n    OR (purged_at IS NOT NULL AND purged_at >= created_at\r\n        AND wrapped_dek IS NULL AND nonce IS NULL AND ciphertext IS NULL))");
                    table.CheckConstraint("ck_digital_payload_versions", "payload_version > 0 AND crypto_version > 0");
                    table.ForeignKey(
                        name: "FK_digital_delivery_payloads_products_product_id",
                        column: x => x.product_id,
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_digital_payload_order_product",
                        columns: x => new { x.order_id, x.product_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "games",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    normalized_name = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_games", x => x.id);
                    table.CheckConstraint("ck_games_name", "char_length(name) BETWEEN 1 AND 100 AND normalized_name <> ''");
                    table.CheckConstraint("ck_games_status", "status IN ('active', 'blocked')");
                    table.ForeignKey(
                        name: "FK_games_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "digital_fulfillments",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    first_revealed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    first_reveal_key = table.Column<Guid>(type: "uuid", nullable: true),
                    retention_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_digital_fulfillments", x => x.order_id);
                    table.CheckConstraint("ck_digital_fulfillment_reveal", "(first_revealed_at IS NULL AND first_reveal_key IS NULL)\r\nOR (first_revealed_at IS NOT NULL AND first_reveal_key IS NOT NULL\r\n    AND ready_at IS NOT NULL AND first_revealed_at >= ready_at)");
                    table.ForeignKey(
                        name: "FK_digital_fulfillments_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_digital_fulfillment_payload",
                        column: x => x.payload_id,
                        principalTable: "digital_delivery_payloads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_products_digital_payload_id_id",
                table: "products",
                columns: new[] { "digital_payload_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_products_game_id",
                table: "products",
                column: "game_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_published_fields",
                table: "products",
                sql: "status = 'draft' OR (\r\n    share_token IS NOT NULL AND title IS NOT NULL AND description IS NOT NULL\r\n    AND has_defects IS NOT NULL AND item_price_minor IS NOT NULL AND shipping_fee_minor IS NOT NULL\r\n    AND (has_defects = false OR nullif(btrim(defects_description), '') IS NOT NULL)\r\n    AND ((product_type = 'physical' AND condition IS NOT NULL)\r\n        OR (product_type = 'digital' AND digital_payload_id IS NOT NULL\r\n            AND digital_category IS NOT NULL AND (digital_category = 'digital_code' OR game_id IS NOT NULL))))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_type_fields",
                table: "products",
                sql: "(product_type = 'physical' AND digital_category IS NULL AND game_id IS NULL AND digital_payload_id IS NULL)\r\nOR (product_type = 'digital'\r\n    AND (digital_category IS NULL OR digital_category IN ('game_account', 'game_item', 'digital_code'))\r\n    AND condition IS NULL AND shipping_fee_minor IS NOT DISTINCT FROM 0\r\n    AND ((has_defects IS TRUE AND nullif(btrim(defects_description), '') IS NOT NULL)\r\n        OR (has_defects IS NOT TRUE AND defects_description IS NULL)))");

            migrationBuilder.CreateIndex(
                name: "IX_digital_delivery_payloads_order_id_product_id",
                table: "digital_delivery_payloads",
                columns: new[] { "order_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "ux_digital_payload_draft_version",
                table: "digital_delivery_payloads",
                columns: new[] { "product_id", "payload_version" },
                unique: true,
                filter: "order_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_digital_payload_order",
                table: "digital_delivery_payloads",
                column: "order_id",
                unique: true,
                filter: "order_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_digital_fulfillments_payload_id",
                table: "digital_fulfillments",
                column: "payload_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_games_active_order",
                table: "games",
                columns: new[] { "normalized_name", "id" },
                filter: "status = 'active'");

            migrationBuilder.CreateIndex(
                name: "ix_games_member_created_at",
                table: "games",
                columns: new[] { "created_by", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_games_normalized_name",
                table: "games",
                column: "normalized_name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_products_current_draft_payload",
                table: "products",
                columns: new[] { "digital_payload_id", "id" },
                principalTable: "digital_delivery_payloads",
                principalColumns: new[] { "id", "product_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_products_games_game_id",
                table: "products",
                column: "game_id",
                principalTable: "games",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(
                """
                -- EF alternate keys cannot contain nullable properties; preserve null draft order_id.
                ALTER TABLE digital_delivery_payloads
                    ADD CONSTRAINT ak_digital_payload_id_order_id UNIQUE (id, order_id);
                ALTER TABLE digital_fulfillments
                    ADD CONSTRAINT fk_digital_fulfillment_payload_order
                    FOREIGN KEY (payload_id, order_id) REFERENCES digital_delivery_payloads (id, order_id) ON DELETE RESTRICT;

                CREATE FUNCTION sure.guard_digital_product() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF (NEW.product_type, NEW.digital_category, NEW.game_id, NEW.digital_payload_id)
                            IS DISTINCT FROM (OLD.product_type, OLD.digital_category, OLD.game_id, OLD.digital_payload_id)
                            AND NEW.revision <= OLD.revision THEN
                            RAISE EXCEPTION 'Digital metadata changes require a new product revision' USING ERRCODE = '23514';
                        END IF;
                        IF NEW.product_type <> OLD.product_type AND (
                            OLD.status <> 'draft' OR NEW.status <> 'draft'
                            OR EXISTS (SELECT 1 FROM orders WHERE product_id = OLD.id)
                            OR (NEW.product_type = 'digital'
                                AND EXISTS (SELECT 1 FROM product_photos WHERE product_id = OLD.id))) THEN
                            RAISE EXCEPTION 'Product cannot change type' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    IF NEW.digital_payload_id IS NOT NULL THEN
                        PERFORM 1 FROM digital_delivery_payloads
                            WHERE id = NEW.digital_payload_id AND product_id = NEW.id AND order_id IS NULL
                                AND (NEW.status <> 'active' OR purged_at IS NULL)
                            FOR SHARE;
                        IF NOT FOUND THEN
                            RAISE EXCEPTION 'Current payload must be a draft for the same product and unpurged at publish'
                                USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_products_digital_guard
                    BEFORE INSERT OR UPDATE OF product_type, digital_category, game_id, digital_payload_id, status ON products
                    FOR EACH ROW EXECUTE FUNCTION sure.guard_digital_product();

                CREATE FUNCTION sure.guard_physical_photo() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    -- A parent write also serializes with a type change under repeatable read.
                    UPDATE products SET product_type = 'physical'
                        WHERE id = NEW.product_id AND product_type = 'physical';
                    IF NOT FOUND THEN
                        RAISE EXCEPTION 'Photos require a physical product' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_product_photos_physical_guard
                    BEFORE INSERT OR UPDATE OF product_id ON product_photos
                    FOR EACH ROW EXECUTE FUNCTION sure.guard_physical_photo();

                CREATE FUNCTION sure.guard_digital_payload() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        PERFORM 1 FROM products WHERE id = NEW.product_id AND product_type = 'digital' FOR SHARE;
                        IF NOT FOUND THEN
                            RAISE EXCEPTION 'Payloads require a digital product' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        IF (NEW.id, NEW.product_id, NEW.order_id, NEW.payload_version, NEW.crypto_version, NEW.created_at)
                            IS DISTINCT FROM (OLD.id, OLD.product_id, OLD.order_id, OLD.payload_version, OLD.crypto_version, OLD.created_at)
                            OR (OLD.purged_at IS NOT NULL AND NEW.purged_at IS DISTINCT FROM OLD.purged_at)
                            OR (NEW.purged_at IS NULL AND (NEW.nonce, NEW.ciphertext) IS DISTINCT FROM (OLD.nonce, OLD.ciphertext)) THEN
                            RAISE EXCEPTION 'Payload identity and encrypted content are immutable' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_digital_payload_guard
                    BEFORE INSERT OR UPDATE ON digital_delivery_payloads
                    FOR EACH ROW EXECUTE FUNCTION sure.guard_digital_payload();

                CREATE FUNCTION sure.guard_digital_fulfillment() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (NEW.order_id, NEW.payload_id) IS DISTINCT FROM (OLD.order_id, OLD.payload_id)
                        OR (OLD.ready_at IS NOT NULL AND NEW.ready_at IS DISTINCT FROM OLD.ready_at)
                        OR (OLD.first_revealed_at IS NOT NULL AND
                            (NEW.first_revealed_at, NEW.first_reveal_key)
                            IS DISTINCT FROM (OLD.first_revealed_at, OLD.first_reveal_key)) THEN
                        RAISE EXCEPTION 'Digital fulfillment evidence is immutable once set' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_digital_fulfillments_evidence_guard
                    BEFORE UPDATE ON digital_fulfillments
                    FOR EACH ROW EXECUTE FUNCTION sure.guard_digital_fulfillment();

                CREATE FUNCTION sure.guard_physical_shipment() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    PERFORM 1 FROM orders JOIN products ON products.id = orders.product_id
                        WHERE orders.id = NEW.order_id AND products.product_type = 'physical' FOR SHARE OF products;
                    IF NOT FOUND THEN
                        RAISE EXCEPTION 'Shipments require a physical product' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_order_shipments_physical_guard
                    BEFORE INSERT OR UPDATE OF order_id ON order_shipments
                    FOR EACH ROW EXECUTE FUNCTION sure.guard_physical_shipment();

                CREATE OR REPLACE VIEW sure.order_amounts_and_deadline AS
                SELECT agreement.order_id,
                       agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric + agreement.buyer_fee_minor::numeric AS buyer_total_minor,
                       agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric - agreement.seller_fee_minor::numeric AS seller_total_minor,
                       coalesce(fulfillment.first_revealed_at, shipment.delivered_at) + agreement.inspection_hours * INTERVAL '1 hour' AS inspection_deadline_at
                FROM order_agreements AS agreement
                LEFT JOIN order_shipments AS shipment ON shipment.order_id = agreement.order_id
                LEFT JOIN digital_fulfillments AS fulfillment ON fulfillment.order_id = agreement.order_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM products WHERE product_type = 'digital')
                        OR EXISTS (SELECT 1 FROM games) OR EXISTS (SELECT 1 FROM digital_delivery_payloads)
                        OR EXISTS (SELECT 1 FROM digital_fulfillments) THEN
                        RAISE EXCEPTION 'Refusing to downgrade while v1.3 data exists';
                    END IF;
                END;
                $$;

                CREATE OR REPLACE VIEW sure.order_amounts_and_deadline AS
                SELECT agreement.order_id,
                       agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric + agreement.buyer_fee_minor::numeric AS buyer_total_minor,
                       agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric - agreement.seller_fee_minor::numeric AS seller_total_minor,
                       shipment.delivered_at + agreement.inspection_hours * INTERVAL '1 hour' AS inspection_deadline_at
                FROM order_agreements AS agreement
                LEFT JOIN order_shipments AS shipment ON shipment.order_id = agreement.order_id;

                DROP TRIGGER trg_order_shipments_physical_guard ON order_shipments;
                DROP TRIGGER trg_digital_fulfillments_evidence_guard ON digital_fulfillments;
                DROP TRIGGER trg_digital_payload_guard ON digital_delivery_payloads;
                DROP TRIGGER trg_product_photos_physical_guard ON product_photos;
                DROP TRIGGER trg_products_digital_guard ON products;
                DROP FUNCTION sure.guard_physical_shipment();
                DROP FUNCTION sure.guard_digital_fulfillment();
                DROP FUNCTION sure.guard_digital_payload();
                DROP FUNCTION sure.guard_physical_photo();
                DROP FUNCTION sure.guard_digital_product();
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_products_current_draft_payload",
                table: "products");

            migrationBuilder.DropForeignKey(
                name: "fk_products_games_game_id",
                table: "products");

            migrationBuilder.DropTable(
                name: "digital_fulfillments");

            migrationBuilder.DropTable(
                name: "games");

            migrationBuilder.DropTable(
                name: "digital_delivery_payloads");

            migrationBuilder.DropIndex(
                name: "IX_products_digital_payload_id_id",
                table: "products");

            migrationBuilder.DropIndex(
                name: "IX_products_game_id",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_published_fields",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_type_fields",
                table: "products");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_orders_id_product_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "digital_category",
                table: "products");

            migrationBuilder.DropColumn(
                name: "digital_payload_id",
                table: "products");

            migrationBuilder.DropColumn(
                name: "game_id",
                table: "products");

            migrationBuilder.DropColumn(
                name: "product_type",
                table: "products");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_published_fields",
                table: "products",
                sql: "status = 'draft' OR (share_token IS NOT NULL AND title IS NOT NULL AND description IS NOT NULL AND condition IS NOT NULL AND has_defects IS NOT NULL AND item_price_minor IS NOT NULL AND shipping_fee_minor IS NOT NULL AND (has_defects = false OR nullif(btrim(defects_description), '') IS NOT NULL))");
        }
    }
}
