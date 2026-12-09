using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sure.Api.Persistence
{
    internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
    {
        public void Configure(EntityTypeBuilder<Order> builder)
        {
            builder.ToTable("orders", table =>
            {
                table.HasCheckConstraint("ck_orders_status",
                    "status IN ('awaiting_payment', 'awaiting_shipment', 'shipped', 'inspection', 'issue_open', 'completed', 'cancelled')");
                table.HasCheckConstraint("ck_orders_reservation",
                    "status <> 'awaiting_payment' OR reservation_expires_at IS NOT NULL");
            });
            builder.HasKey(order => order.Id);
            builder.HasAlternateKey(order => new { order.Id, order.ProductId }).HasName("ak_orders_id_product_id");
            builder.Property(order => order.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(order => order.OrderNumber).HasColumnName("order_number");
            builder.Property(order => order.ProductId).HasColumnName("product_id");
            builder.Property(order => order.BuyerId).HasColumnName("buyer_id");
            builder.Property(order => order.Status).HasColumnName("status");
            builder.Property(order => order.ReservationExpiresAt).HasColumnName("reservation_expires_at").HasColumnType("timestamp with time zone");
            builder.Property(order => order.BuyerConfirmedAt).HasColumnName("buyer_confirmed_at").HasColumnType("timestamp with time zone");
            builder.Property(order => order.ReleaseEligibleAt).HasColumnName("release_eligible_at").HasColumnType("timestamp with time zone");
            builder.Property(order => order.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(order => order.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasOne<Product>().WithMany().HasForeignKey(order => order.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<User>().WithMany().HasForeignKey(order => order.BuyerId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(order => order.OrderNumber).IsUnique()
                .HasDatabaseName("ux_orders_order_number");
            builder.HasIndex(order => order.ProductId).IsUnique()
                .HasFilter("status <> 'cancelled'")
                .HasDatabaseName("ux_orders_reserved_product");
            builder.HasIndex(order => new { order.BuyerId, order.CreatedAt, order.Id })
                .HasDatabaseName("ix_orders_buyer_created_at");
        }
    }

    internal sealed class OrderAgreementConfiguration : IEntityTypeConfiguration<OrderAgreement>
    {
        public void Configure(EntityTypeBuilder<OrderAgreement> builder)
        {
            builder.ToTable("order_agreements", table =>
            {
                table.HasCheckConstraint("ck_order_agreements_currency", "currency = 'THB'");
                table.HasCheckConstraint("ck_order_agreements_snapshot",
                    "jsonb_typeof(product_snapshot) = 'object'");
                table.HasCheckConstraint("ck_order_agreements_amounts",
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
                table.HasCheckConstraint("ck_order_agreements_inspection_hours",
                    "inspection_hours > 0 AND product_revision >= 0");
            });
            builder.HasKey(agreement => agreement.OrderId);
            builder.Property(agreement => agreement.OrderId).HasColumnName("order_id").ValueGeneratedNever();
            builder.Property(agreement => agreement.ProductRevision).HasColumnName("product_revision");
            builder.Property(agreement => agreement.ProductSnapshot).HasColumnName("product_snapshot").HasColumnType("jsonb");
            builder.Property(agreement => agreement.Currency).HasColumnName("currency").HasColumnType("character(3)");
            builder.Property(agreement => agreement.ItemPriceMinor).HasColumnName("item_price_minor");
            builder.Property(agreement => agreement.ShippingFeeMinor).HasColumnName("shipping_fee_minor");
            builder.Property(agreement => agreement.BuyerFeeMinor).HasColumnName("buyer_fee_minor");
            builder.Property(agreement => agreement.SellerFeeMinor).HasColumnName("seller_fee_minor");
            builder.Property(agreement => agreement.InspectionHours).HasColumnName("inspection_hours");
            builder.Property(agreement => agreement.TermsVersion).HasColumnName("terms_version");
            builder.Property(agreement => agreement.AgreedAt).HasColumnName("agreed_at").HasColumnType("timestamp with time zone");
            builder.HasOne<Order>().WithOne().HasForeignKey<OrderAgreement>(agreement => agreement.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    internal sealed class OrderShipmentConfiguration : IEntityTypeConfiguration<OrderShipment>
    {
        public void Configure(EntityTypeBuilder<OrderShipment> builder)
        {
            builder.ToTable("order_shipments", table =>
            {
                table.HasCheckConstraint("ck_order_shipments_tracking",
                    "(carrier IS NULL AND tracking_number IS NULL AND shipped_at IS NULL) OR (carrier IS NOT NULL AND tracking_number IS NOT NULL AND shipped_at IS NOT NULL)");
            });
            builder.HasKey(shipment => shipment.OrderId);
            builder.Property(shipment => shipment.OrderId).HasColumnName("order_id").ValueGeneratedNever();
            builder.Property(shipment => shipment.RecipientName).HasColumnName("recipient_name").HasMaxLength(120);
            builder.Property(shipment => shipment.RecipientPhoneE164).HasColumnName("recipient_phone_e164");
            builder.Property(shipment => shipment.RecipientAddress).HasColumnName("recipient_address").HasMaxLength(700);
            builder.Property(shipment => shipment.Carrier).HasColumnName("carrier");
            builder.Property(shipment => shipment.TrackingNumber).HasColumnName("tracking_number").HasMaxLength(60);
            builder.Property(shipment => shipment.ShippedAt).HasColumnName("shipped_at").HasColumnType("timestamp with time zone");
            builder.Property(shipment => shipment.DeliveredAt).HasColumnName("delivered_at").HasColumnType("timestamp with time zone");
            builder.Property(shipment => shipment.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(shipment => shipment.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasOne<Order>().WithOne().HasForeignKey<OrderShipment>(shipment => shipment.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    internal sealed class OrderIssueConfiguration : IEntityTypeConfiguration<OrderIssue>
    {
        public void Configure(EntityTypeBuilder<OrderIssue> builder)
        {
            builder.ToTable("order_issues", table =>
            {
                table.HasCheckConstraint("ck_order_issues_resolution",
                    "(resolution IS NULL AND resolved_at IS NULL) OR (resolution IS NOT NULL AND resolution IN ('release_seller', 'refund_buyer') AND resolved_at IS NOT NULL)");
            });
            builder.HasKey(issue => issue.OrderId);
            builder.Property(issue => issue.OrderId).HasColumnName("order_id").ValueGeneratedNever();
            builder.Property(issue => issue.Description).HasColumnName("description").HasMaxLength(1500);
            builder.Property(issue => issue.Resolution).HasColumnName("resolution");
            builder.Property(issue => issue.OpenedAt).HasColumnName("opened_at").HasColumnType("timestamp with time zone");
            builder.Property(issue => issue.ResolvedAt).HasColumnName("resolved_at").HasColumnType("timestamp with time zone");
            builder.HasOne<Order>().WithOne().HasForeignKey<OrderIssue>(issue => issue.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
