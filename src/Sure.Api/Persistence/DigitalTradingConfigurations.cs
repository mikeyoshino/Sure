using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sure.Api.Persistence
{
    internal sealed class GameConfiguration : IEntityTypeConfiguration<Game>
    {
        public void Configure(EntityTypeBuilder<Game> builder)
        {
            builder.ToTable("games", table =>
            {
                table.HasCheckConstraint("ck_games_status", "status IN ('active', 'blocked')");
                table.HasCheckConstraint("ck_games_name", "char_length(name) BETWEEN 1 AND 100 AND normalized_name <> ''");
            });
            builder.HasKey(game => game.Id);
            builder.Property(game => game.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(game => game.Name).HasColumnName("name");
            builder.Property(game => game.NormalizedName).HasColumnName("normalized_name").UseCollation("C");
            builder.Property(game => game.Status).HasColumnName("status");
            builder.Property(game => game.CreatedBy).HasColumnName("created_by");
            builder.Property(game => game.CreatedAt).HasColumnName("created_at");
            builder.HasOne<User>().WithMany().HasForeignKey(game => game.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(game => game.NormalizedName).IsUnique().HasDatabaseName("ux_games_normalized_name");
            builder.HasIndex(game => new { game.NormalizedName, game.Id }).HasFilter("status = 'active'")
                .HasDatabaseName("ix_games_active_order");
            builder.HasIndex(game => new { game.CreatedBy, game.CreatedAt }).HasDatabaseName("ix_games_member_created_at");
        }
    }

    internal sealed class DigitalDeliveryPayloadConfiguration : IEntityTypeConfiguration<DigitalDeliveryPayload>
    {
        public void Configure(EntityTypeBuilder<DigitalDeliveryPayload> builder)
        {
            builder.ToTable("digital_delivery_payloads", table =>
            {
                table.HasCheckConstraint("ck_digital_payload_versions", "payload_version > 0 AND crypto_version > 0");
                table.HasCheckConstraint("ck_digital_payload_envelope",
                    """
                    kms_key_version <> '' AND (
                        (purged_at IS NULL AND wrapped_dek IS NOT NULL AND octet_length(wrapped_dek) > 0
                            AND nonce IS NOT NULL AND octet_length(nonce) = 12
                            AND ciphertext IS NOT NULL AND octet_length(ciphertext) >= 16)
                        OR (purged_at IS NOT NULL AND purged_at >= created_at
                            AND wrapped_dek IS NULL AND nonce IS NULL AND ciphertext IS NULL))
                    """);
            });
            builder.HasKey(payload => payload.Id);
            builder.HasAlternateKey(payload => new { payload.Id, payload.ProductId }).HasName("ak_digital_payload_id_product_id");
            builder.Property(payload => payload.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(payload => payload.ProductId).HasColumnName("product_id");
            builder.Property(payload => payload.OrderId).HasColumnName("order_id");
            builder.Property(payload => payload.PayloadVersion).HasColumnName("payload_version");
            builder.Property(payload => payload.CryptoVersion).HasColumnName("crypto_version");
            builder.Property(payload => payload.KmsKeyVersion).HasColumnName("kms_key_version");
            builder.Property(payload => payload.WrappedDek).HasColumnName("wrapped_dek");
            builder.Property(payload => payload.Nonce).HasColumnName("nonce");
            builder.Property(payload => payload.Ciphertext).HasColumnName("ciphertext");
            builder.Property(payload => payload.CreatedAt).HasColumnName("created_at");
            builder.Property(payload => payload.PurgedAt).HasColumnName("purged_at");
            builder.HasOne<Product>().WithMany().HasForeignKey(payload => payload.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<Order>().WithMany().HasForeignKey(payload => new { payload.OrderId, payload.ProductId })
                .HasPrincipalKey(order => new { order.Id, order.ProductId })
                .HasConstraintName("fk_digital_payload_order_product").OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(payload => payload.OrderId).IsUnique().HasFilter("order_id IS NOT NULL")
                .HasDatabaseName("ux_digital_payload_order");
            builder.HasIndex(payload => new { payload.ProductId, payload.PayloadVersion }).IsUnique()
                .HasFilter("order_id IS NULL").HasDatabaseName("ux_digital_payload_draft_version");
        }
    }

    internal sealed class DigitalFulfillmentConfiguration : IEntityTypeConfiguration<DigitalFulfillment>
    {
        public void Configure(EntityTypeBuilder<DigitalFulfillment> builder)
        {
            builder.ToTable("digital_fulfillments", table =>
            {
                table.HasCheckConstraint("ck_digital_fulfillment_reveal",
                    """
                    (first_revealed_at IS NULL AND first_reveal_key IS NULL)
                    OR (first_revealed_at IS NOT NULL AND first_reveal_key IS NOT NULL
                        AND ready_at IS NOT NULL AND first_revealed_at >= ready_at)
                    """);
            });
            builder.HasKey(fulfillment => fulfillment.OrderId);
            builder.Property(fulfillment => fulfillment.OrderId).HasColumnName("order_id").ValueGeneratedNever();
            builder.Property(fulfillment => fulfillment.PayloadId).HasColumnName("payload_id");
            builder.Property(fulfillment => fulfillment.ReadyAt).HasColumnName("ready_at");
            builder.Property(fulfillment => fulfillment.FirstRevealedAt).HasColumnName("first_revealed_at");
            builder.Property(fulfillment => fulfillment.FirstRevealKey).HasColumnName("first_reveal_key");
            builder.Property(fulfillment => fulfillment.RetentionExpiresAt).HasColumnName("retention_expires_at");
            builder.HasOne<Order>().WithOne().HasForeignKey<DigitalFulfillment>(fulfillment => fulfillment.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<DigitalDeliveryPayload>().WithOne().HasForeignKey<DigitalFulfillment>(fulfillment => fulfillment.PayloadId)
                .HasConstraintName("fk_digital_fulfillment_payload").OnDelete(DeleteBehavior.Restrict);
        }
    }
}
