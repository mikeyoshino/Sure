using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sure.Api.Migrations
{
    /// <inheritdoc />
    public partial class InitialSureSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    auth_subject = table.Column<string>(type: "text", nullable: false),
                    phone_e164 = table.Column<string>(type: "text", nullable: false),
                    phone_verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    display_name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    account_status = table.Column<string>(type: "text", nullable: false),
                    seller_status = table.Column<string>(type: "text", nullable: false),
                    verification_reference = table.Column<string>(type: "text", nullable: true),
                    terms_version = table.Column<string>(type: "text", nullable: false),
                    terms_accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    privacy_notice_version = table.Column<string>(type: "text", nullable: false),
                    privacy_notice_shown_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.CheckConstraint("ck_users_account_status", "account_status IN ('active', 'suspended', 'closed')");
                    table.CheckConstraint("ck_users_display_name", "char_length(display_name) BETWEEN 1 AND 40");
                    table.CheckConstraint("ck_users_seller_status", "seller_status IN ('not_started', 'pending', 'verified', 'rejected')");
                });

            migrationBuilder.CreateTable(
                name: "products",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    share_token = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    description = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: true),
                    condition = table.Column<string>(type: "text", nullable: true),
                    has_defects = table.Column<bool>(type: "boolean", nullable: true),
                    defects_description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    item_price_minor = table.Column<long>(type: "bigint", nullable: true),
                    shipping_fee_minor = table.Column<long>(type: "bigint", nullable: true),
                    currency = table.Column<string>(type: "character(3)", nullable: false),
                    inspection_hours = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_products", x => x.id);
                    table.CheckConstraint("ck_products_condition", "condition IS NULL OR condition IN ('like_new', 'good', 'fair')");
                    table.CheckConstraint("ck_products_currency", "currency = 'THB'");
                    table.CheckConstraint("ck_products_inspection_hours", "inspection_hours > 0");
                    table.CheckConstraint("ck_products_item_price", "item_price_minor IS NULL OR item_price_minor > 0");
                    table.CheckConstraint("ck_products_published_fields", "status = 'draft' OR (share_token IS NOT NULL AND title IS NOT NULL AND description IS NOT NULL AND condition IS NOT NULL AND has_defects IS NOT NULL AND item_price_minor IS NOT NULL AND shipping_fee_minor IS NOT NULL AND (has_defects = false OR nullif(btrim(defects_description), '') IS NOT NULL))");
                    table.CheckConstraint("ck_products_revision", "revision >= 0");
                    table.CheckConstraint("ck_products_shipping_fee", "shipping_fee_minor IS NULL OR shipping_fee_minor >= 0");
                    table.CheckConstraint("ck_products_status", "status IN ('draft', 'active', 'reserved', 'sold', 'archived')");
                    table.ForeignKey(
                        name: "FK_products_users_seller_id",
                        column: x => x.seller_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "seller_bank_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_code = table.Column<string>(type: "text", nullable: false),
                    account_holder_name = table.Column<string>(type: "text", nullable: false),
                    account_reference = table.Column<string>(type: "text", nullable: false),
                    account_last4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    verification_status = table.Column<string>(type: "text", nullable: false),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_seller_bank_accounts", x => x.id);
                    table.CheckConstraint("ck_seller_bank_accounts_active_verified", "NOT is_active OR (verification_status = 'verified' AND verified_at IS NOT NULL)");
                    table.CheckConstraint("ck_seller_bank_accounts_last4", "account_last4 ~ '^[0-9]{4}$'");
                    table.CheckConstraint("ck_seller_bank_accounts_verification_status", "verification_status IN ('pending', 'verified', 'rejected')");
                    table.ForeignKey(
                        name: "FK_seller_bank_accounts_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_number = table.Column<string>(type: "text", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    reservation_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    buyer_confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    release_eligible_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_orders", x => x.id);
                    table.CheckConstraint("ck_orders_reservation", "status <> 'awaiting_payment' OR reservation_expires_at IS NOT NULL");
                    table.CheckConstraint("ck_orders_status", "status IN ('awaiting_payment', 'awaiting_shipment', 'shipped', 'inspection', 'issue_open', 'completed', 'cancelled')");
                    table.ForeignKey(
                        name: "FK_orders_products_product_id",
                        column: x => x.product_id,
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_orders_users_buyer_id",
                        column: x => x.buyer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "product_photos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    storage_key = table.Column<string>(type: "text", nullable: false),
                    sort_order = table.Column<short>(type: "smallint", nullable: false),
                    caption = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    is_defect = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_photos", x => x.id);
                    table.CheckConstraint("ck_product_photos_sort_order", "sort_order BETWEEN 0 AND 5");
                    table.ForeignKey(
                        name: "FK_product_photos_products_product_id",
                        column: x => x.product_id,
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_agreements",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_revision = table.Column<int>(type: "integer", nullable: false),
                    product_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    currency = table.Column<string>(type: "character(3)", nullable: false),
                    item_price_minor = table.Column<long>(type: "bigint", nullable: false),
                    shipping_fee_minor = table.Column<long>(type: "bigint", nullable: false),
                    buyer_fee_minor = table.Column<long>(type: "bigint", nullable: false),
                    seller_fee_minor = table.Column<long>(type: "bigint", nullable: false),
                    inspection_hours = table.Column<int>(type: "integer", nullable: false),
                    terms_version = table.Column<string>(type: "text", nullable: false),
                    agreed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_agreements", x => x.order_id);
                    table.CheckConstraint("ck_order_agreements_amounts",
                        """
                        item_price_minor BETWEEN 1 AND 9007199254740991
                        AND shipping_fee_minor BETWEEN 0 AND 9007199254740991
                        AND buyer_fee_minor BETWEEN 0 AND 9007199254740991
                        AND seller_fee_minor BETWEEN 0 AND 9007199254740991
                        AND seller_fee_minor <= item_price_minor::numeric + shipping_fee_minor::numeric
                        AND item_price_minor::numeric + shipping_fee_minor::numeric + buyer_fee_minor::numeric <= 9007199254740991
                        AND item_price_minor::numeric + shipping_fee_minor::numeric - seller_fee_minor::numeric > 0
                        AND item_price_minor::numeric + shipping_fee_minor::numeric - seller_fee_minor::numeric <= 9007199254740991
                        """);
                    table.CheckConstraint("ck_order_agreements_currency", "currency = 'THB'");
                    table.CheckConstraint("ck_order_agreements_inspection_hours", "inspection_hours > 0 AND product_revision >= 0");
                    table.CheckConstraint("ck_order_agreements_snapshot", "jsonb_typeof(product_snapshot) = 'object'");
                    table.ForeignKey(
                        name: "FK_order_agreements_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_issues",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: false),
                    resolution = table.Column<string>(type: "text", nullable: true),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_issues", x => x.order_id);
                    table.CheckConstraint("ck_order_issues_resolution", "(resolution IS NULL AND resolved_at IS NULL) OR (resolution IS NOT NULL AND resolution IN ('release_seller', 'refund_buyer') AND resolved_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_order_issues_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_shipments",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    recipient_phone_e164 = table.Column<string>(type: "text", nullable: false),
                    recipient_address = table.Column<string>(type: "character varying(700)", maxLength: 700, nullable: false),
                    carrier = table.Column<string>(type: "text", nullable: true),
                    tracking_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    shipped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_shipments", x => x.order_id);
                    table.CheckConstraint("ck_order_shipments_tracking", "(carrier IS NULL AND tracking_number IS NULL AND shipped_at IS NULL) OR (carrier IS NOT NULL AND tracking_number IS NOT NULL AND shipped_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_order_shipments_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    provider_payment_id = table.Column<string>(type: "text", nullable: true),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    method = table.Column<string>(type: "text", nullable: false),
                    amount_minor = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character(3)", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    refunded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments", x => x.id);
                    table.CheckConstraint("ck_payments_amount", "amount_minor > 0");
                    table.CheckConstraint("ck_payments_applied_paid", "applied_at IS NULL OR paid_at IS NOT NULL");
                    table.CheckConstraint("ck_payments_currency", "currency = 'THB'");
                    table.CheckConstraint("ck_payments_method", "method IN ('promptpay', 'card')");
                    table.CheckConstraint("ck_payments_paid_status", "status <> 'succeeded' OR paid_at IS NOT NULL");
                    table.CheckConstraint("ck_payments_refunded_paid", "refunded_at IS NULL OR paid_at IS NOT NULL");
                    table.CheckConstraint("ck_payments_refunded_status", "status <> 'refunded' OR refunded_at IS NOT NULL");
                    table.CheckConstraint("ck_payments_status", "status IN ('pending', 'succeeded', 'failed', 'cancelled', 'refunded')");
                    table.ForeignKey(
                        name: "FK_payments_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payouts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    amount_minor = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character(3)", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    provider_transfer_id = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failure_reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payouts", x => x.id);
                    table.CheckConstraint("ck_payouts_amount", "amount_minor > 0");
                    table.CheckConstraint("ck_payouts_currency", "currency = 'THB'");
                    table.CheckConstraint("ck_payouts_paid", "(status = 'succeeded') = (paid_at IS NOT NULL)");
                    table.CheckConstraint("ck_payouts_status", "status IN ('pending', 'processing', 'succeeded', 'failed')");
                    table.ForeignKey(
                        name: "FK_payouts_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payouts_seller_bank_accounts_seller_bank_account_id",
                        column: x => x.seller_bank_account_id,
                        principalTable: "seller_bank_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_orders_buyer_created_at",
                table: "orders",
                columns: new[] { "buyer_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_orders_order_number",
                table: "orders",
                column: "order_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_orders_reserved_product",
                table: "orders",
                column: "product_id",
                unique: true,
                filter: "status <> 'cancelled'");

            migrationBuilder.CreateIndex(
                name: "ux_payments_applied_order",
                table: "payments",
                column: "order_id",
                unique: true,
                filter: "applied_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_payments_idempotency_key",
                table: "payments",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_payments_provider_payment_id",
                table: "payments",
                columns: new[] { "provider", "provider_payment_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payouts_seller_bank_account_id",
                table: "payouts",
                column: "seller_bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ux_payouts_active_order",
                table: "payouts",
                column: "order_id",
                unique: true,
                filter: "status IN ('pending', 'processing', 'succeeded')");

            migrationBuilder.CreateIndex(
                name: "ux_payouts_idempotency_key",
                table: "payouts",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_payouts_provider_transfer_id",
                table: "payouts",
                columns: new[] { "provider", "provider_transfer_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_product_photos_product_id",
                table: "product_photos",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_products_seller_id",
                table: "products",
                column: "seller_id");

            migrationBuilder.CreateIndex(
                name: "ux_products_share_token",
                table: "products",
                column: "share_token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_seller_bank_accounts_active_user",
                table: "seller_bank_accounts",
                column: "user_id",
                unique: true,
                filter: "is_active");

            migrationBuilder.CreateIndex(
                name: "ux_users_auth_subject",
                table: "users",
                column: "auth_subject",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_users_phone_e164",
                table: "users",
                column: "phone_e164",
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE product_photos
                    ADD CONSTRAINT uq_product_photos_product_sort
                    UNIQUE (product_id, sort_order) DEFERRABLE INITIALLY DEFERRED;

                CREATE FUNCTION sure_reject_agreement_change()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'order agreement cannot change' USING ERRCODE = '23514';
                END;
                $$;
                CREATE TRIGGER trg_order_agreements_immutable
                    BEFORE UPDATE OR DELETE ON order_agreements
                    FOR EACH ROW EXECUTE FUNCTION sure_reject_agreement_change();

                CREATE FUNCTION sure_keep_bank_identity()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF ROW(NEW.user_id, NEW.bank_code, NEW.account_holder_name,
                           NEW.account_reference, NEW.account_last4)
                       IS DISTINCT FROM
                       ROW(OLD.user_id, OLD.bank_code, OLD.account_holder_name,
                           OLD.account_reference, OLD.account_last4) THEN
                        RAISE EXCEPTION 'bank account identity cannot change' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_seller_bank_accounts_identity_immutable
                    BEFORE UPDATE ON seller_bank_accounts
                    FOR EACH ROW EXECUTE FUNCTION sure_keep_bank_identity();

                CREATE FUNCTION sure_keep_product_seller()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.seller_id IS DISTINCT FROM OLD.seller_id THEN
                        RAISE EXCEPTION 'product seller cannot change' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_products_seller_immutable
                    BEFORE UPDATE ON products
                    FOR EACH ROW EXECUTE FUNCTION sure_keep_product_seller();

                CREATE FUNCTION sure_keep_order_identity()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF ROW(NEW.product_id, NEW.buyer_id, NEW.order_number)
                       IS DISTINCT FROM
                       ROW(OLD.product_id, OLD.buyer_id, OLD.order_number) THEN
                        RAISE EXCEPTION 'order identity cannot change' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_orders_identity_immutable
                    BEFORE UPDATE ON orders
                    FOR EACH ROW EXECUTE FUNCTION sure_keep_order_identity();

                CREATE FUNCTION sure_keep_shipment_evidence()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF ROW(NEW.recipient_name, NEW.recipient_phone_e164, NEW.recipient_address)
                       IS DISTINCT FROM
                       ROW(OLD.recipient_name, OLD.recipient_phone_e164, OLD.recipient_address)
                       OR ((OLD.carrier IS NOT NULL OR OLD.tracking_number IS NOT NULL OR OLD.shipped_at IS NOT NULL)
                           AND ROW(NEW.carrier, NEW.tracking_number, NEW.shipped_at)
                               IS DISTINCT FROM ROW(OLD.carrier, OLD.tracking_number, OLD.shipped_at))
                       OR (OLD.delivered_at IS NOT NULL
                           AND NEW.delivered_at IS DISTINCT FROM OLD.delivered_at) THEN
                        RAISE EXCEPTION 'shipment evidence cannot change' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_order_shipments_evidence_immutable
                    BEFORE UPDATE ON order_shipments
                    FOR EACH ROW EXECUTE FUNCTION sure_keep_shipment_evidence();

                CREATE FUNCTION sure_keep_applied_payment()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF ROW(NEW.order_id, NEW.provider, NEW.idempotency_key,
                           NEW.amount_minor, NEW.currency)
                       IS DISTINCT FROM
                       ROW(OLD.order_id, OLD.provider, OLD.idempotency_key,
                           OLD.amount_minor, OLD.currency)
                       OR NEW.method IS DISTINCT FROM OLD.method
                       OR (OLD.provider_payment_id IS NOT NULL
                           AND NEW.provider_payment_id IS DISTINCT FROM OLD.provider_payment_id)
                       OR (OLD.paid_at IS NOT NULL AND NEW.paid_at IS DISTINCT FROM OLD.paid_at)
                       OR (OLD.applied_at IS NOT NULL
                           AND NEW.applied_at IS DISTINCT FROM OLD.applied_at)
                       OR (OLD.refunded_at IS NOT NULL
                           AND NEW.refunded_at IS DISTINCT FROM OLD.refunded_at) THEN
                        RAISE EXCEPTION 'payment attempt identity or evidence cannot change'
                            USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_payments_applied_immutable
                    BEFORE UPDATE ON payments
                    FOR EACH ROW EXECUTE FUNCTION sure_keep_applied_payment();

                CREATE FUNCTION sure_keep_issue_evidence()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'order issue evidence cannot be deleted' USING ERRCODE = '23514';
                    END IF;
                    IF ROW(NEW.order_id, NEW.description, NEW.opened_at)
                       IS DISTINCT FROM ROW(OLD.order_id, OLD.description, OLD.opened_at)
                       OR (OLD.resolved_at IS NOT NULL
                           AND ROW(NEW.resolution, NEW.resolved_at)
                               IS DISTINCT FROM ROW(OLD.resolution, OLD.resolved_at)) THEN
                        RAISE EXCEPTION 'order issue evidence cannot change' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_order_issues_resolution_immutable
                    BEFORE UPDATE OR DELETE ON order_issues
                    FOR EACH ROW EXECUTE FUNCTION sure_keep_issue_evidence();

                CREATE FUNCTION sure_keep_photo_key()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.storage_key IS DISTINCT FROM OLD.storage_key THEN
                        RAISE EXCEPTION 'photo storage key cannot change' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_product_photos_key_immutable
                    BEFORE UPDATE ON product_photos
                    FOR EACH ROW EXECUTE FUNCTION sure_keep_photo_key();

                CREATE FUNCTION sure_guard_payout_destination()
                RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    seller_user_id uuid;
                    payout_user_id uuid;
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF ROW(NEW.order_id, NEW.seller_bank_account_id, NEW.provider,
                               NEW.idempotency_key, NEW.amount_minor, NEW.currency)
                           IS DISTINCT FROM
                           ROW(OLD.order_id, OLD.seller_bank_account_id, OLD.provider,
                               OLD.idempotency_key, OLD.amount_minor, OLD.currency)
                           OR (OLD.provider_transfer_id IS NOT NULL
                               AND NEW.provider_transfer_id IS DISTINCT FROM OLD.provider_transfer_id)
                           OR (OLD.paid_at IS NOT NULL AND NEW.paid_at IS DISTINCT FROM OLD.paid_at) THEN
                            RAISE EXCEPTION 'payout attempt identity or evidence cannot change'
                                USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    SELECT product.seller_id, account.user_id
                        INTO seller_user_id, payout_user_id
                        FROM orders AS sale
                        JOIN products AS product ON product.id = sale.product_id
                        JOIN seller_bank_accounts AS account ON account.id = NEW.seller_bank_account_id
                        WHERE sale.id = NEW.order_id;
                    IF payout_user_id IS NULL OR payout_user_id <> seller_user_id THEN
                        RAISE EXCEPTION 'payout destination must belong to product seller'
                            USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_payouts_destination_guard
                    BEFORE INSERT OR UPDATE ON payouts
                    FOR EACH ROW EXECUTE FUNCTION sure_guard_payout_destination();

                CREATE SCHEMA IF NOT EXISTS sure;
                CREATE VIEW sure.order_amounts_and_deadline AS
                SELECT agreement.order_id,
                       agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric + agreement.buyer_fee_minor::numeric AS buyer_total_minor,
                       agreement.item_price_minor::numeric + agreement.shipping_fee_minor::numeric - agreement.seller_fee_minor::numeric AS seller_total_minor,
                       shipment.delivered_at + agreement.inspection_hours * INTERVAL '1 hour' AS inspection_deadline_at
                FROM order_agreements AS agreement
                LEFT JOIN order_shipments AS shipment ON shipment.order_id = agreement.order_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW sure.order_amounts_and_deadline;");

            migrationBuilder.DropTable(
                name: "order_agreements");

            migrationBuilder.DropTable(
                name: "order_issues");

            migrationBuilder.DropTable(
                name: "order_shipments");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropTable(
                name: "payouts");

            migrationBuilder.DropTable(
                name: "product_photos");

            migrationBuilder.DropTable(
                name: "orders");

            migrationBuilder.DropTable(
                name: "seller_bank_accounts");

            migrationBuilder.DropTable(
                name: "products");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.Sql("""
                DROP FUNCTION sure_reject_agreement_change();
                DROP FUNCTION sure_keep_bank_identity();
                DROP FUNCTION sure_keep_product_seller();
                DROP FUNCTION sure_keep_order_identity();
                DROP FUNCTION sure_keep_shipment_evidence();
                DROP FUNCTION sure_keep_applied_payment();
                DROP FUNCTION sure_keep_issue_evidence();
                DROP FUNCTION sure_keep_photo_key();
                DROP FUNCTION sure_guard_payout_destination();
                """);
        }
    }
}
