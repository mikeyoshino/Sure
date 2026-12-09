using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sure.Api.Persistence
{
    internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
    {
        public void Configure(EntityTypeBuilder<Product> builder)
        {
            builder.ToTable("products", table =>
            {
                table.HasCheckConstraint("ck_products_status",
                    "status IN ('draft', 'active', 'reserved', 'sold', 'archived')");
                table.HasCheckConstraint("ck_products_condition",
                    "condition IS NULL OR condition IN ('like_new', 'good', 'fair')");
                table.HasCheckConstraint("ck_products_currency", "currency = 'THB'");
                table.HasCheckConstraint("ck_products_item_price",
                    "item_price_minor IS NULL OR item_price_minor > 0");
                table.HasCheckConstraint("ck_products_shipping_fee",
                    "shipping_fee_minor IS NULL OR shipping_fee_minor >= 0");
                table.HasCheckConstraint("ck_products_inspection_hours", "inspection_hours > 0");
                table.HasCheckConstraint("ck_products_revision", "revision >= 0");
                table.HasCheckConstraint("ck_products_type_fields",
                    """
                    (product_type = 'physical' AND digital_category IS NULL AND game_id IS NULL AND digital_payload_id IS NULL)
                    OR (product_type = 'digital'
                        AND (digital_category IS NULL OR digital_category IN ('game_account', 'game_item', 'digital_code'))
                        AND condition IS NULL AND shipping_fee_minor IS NOT DISTINCT FROM 0
                        AND ((has_defects IS TRUE AND nullif(btrim(defects_description), '') IS NOT NULL)
                            OR (has_defects IS NOT TRUE AND defects_description IS NULL)))
                    """);
                table.HasCheckConstraint("ck_products_published_fields",
                    """
                    status = 'draft' OR (
                        share_token IS NOT NULL AND title IS NOT NULL AND description IS NOT NULL
                        AND has_defects IS NOT NULL AND item_price_minor IS NOT NULL AND shipping_fee_minor IS NOT NULL
                        AND (has_defects = false OR nullif(btrim(defects_description), '') IS NOT NULL)
                        AND ((product_type = 'physical' AND condition IS NOT NULL)
                            OR (product_type = 'digital' AND digital_payload_id IS NOT NULL
                                AND digital_category IS NOT NULL AND (digital_category = 'digital_code' OR game_id IS NOT NULL))))
                    """);
            });
            builder.HasKey(product => product.Id);
            builder.Property(product => product.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(product => product.SellerId).HasColumnName("seller_id");
            builder.Property(product => product.ShareToken).HasColumnName("share_token");
            builder.Property(product => product.Status).HasColumnName("status");
            builder.Property(product => product.ProductType).HasColumnName("product_type").HasDefaultValue("physical");
            builder.Property(product => product.DigitalCategory).HasColumnName("digital_category");
            builder.Property(product => product.GameId).HasColumnName("game_id");
            builder.Property(product => product.DigitalPayloadId).HasColumnName("digital_payload_id");
            builder.Property(product => product.Title).HasColumnName("title").HasMaxLength(100);
            builder.Property(product => product.Description).HasColumnName("description").HasMaxLength(1500);
            builder.Property(product => product.Condition).HasColumnName("condition");
            builder.Property(product => product.HasDefects).HasColumnName("has_defects");
            builder.Property(product => product.DefectsDescription).HasColumnName("defects_description").HasMaxLength(1000);
            builder.Property(product => product.ItemPriceMinor).HasColumnName("item_price_minor");
            builder.Property(product => product.ShippingFeeMinor).HasColumnName("shipping_fee_minor");
            builder.Property(product => product.Currency).HasColumnName("currency").HasColumnType("character(3)");
            builder.Property(product => product.InspectionHours).HasColumnName("inspection_hours");
            builder.Property(product => product.Revision).HasColumnName("revision");
            builder.Property(product => product.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(product => product.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasOne<User>().WithMany().HasForeignKey(product => product.SellerId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<Game>().WithMany().HasForeignKey(product => product.GameId)
                .HasConstraintName("fk_products_games_game_id").OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<DigitalDeliveryPayload>().WithMany()
                .HasForeignKey(product => new { product.DigitalPayloadId, ProductId = product.Id })
                .HasPrincipalKey(payload => new { payload.Id, payload.ProductId })
                .HasConstraintName("fk_products_current_draft_payload").OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(product => product.ShareToken).IsUnique().HasDatabaseName("ux_products_share_token");
        }
    }

    internal sealed class ProductPhotoConfiguration : IEntityTypeConfiguration<ProductPhoto>
    {
        public void Configure(EntityTypeBuilder<ProductPhoto> builder)
        {
            builder.ToTable("product_photos", table =>
            {
                table.HasCheckConstraint("ck_product_photos_sort_order", "sort_order BETWEEN 0 AND 5");
            });
            builder.HasKey(photo => photo.Id);
            builder.Property(photo => photo.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(photo => photo.ProductId).HasColumnName("product_id");
            builder.Property(photo => photo.StorageKey).HasColumnName("storage_key");
            builder.Property(photo => photo.SortOrder).HasColumnName("sort_order");
            builder.Property(photo => photo.Caption).HasColumnName("caption").HasMaxLength(100);
            builder.Property(photo => photo.IsDefect).HasColumnName("is_defect");
            builder.Property(photo => photo.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(photo => photo.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasOne<Product>().WithMany().HasForeignKey(photo => photo.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
