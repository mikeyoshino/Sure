using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sure.Api.Persistence
{
    internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
    {
        public void Configure(EntityTypeBuilder<Payment> builder)
        {
            builder.ToTable("payments", table =>
            {
                table.HasCheckConstraint("ck_payments_currency", "currency = 'THB'");
                table.HasCheckConstraint("ck_payments_method", "method IN ('promptpay', 'card')");
                table.HasCheckConstraint("ck_payments_status",
                    "status IN ('pending', 'succeeded', 'failed', 'cancelled', 'refunded')");
                table.HasCheckConstraint("ck_payments_amount", "amount_minor > 0");
                table.HasCheckConstraint("ck_payments_applied_paid",
                    "applied_at IS NULL OR paid_at IS NOT NULL");
                table.HasCheckConstraint("ck_payments_refunded_paid",
                    "refunded_at IS NULL OR paid_at IS NOT NULL");
                table.HasCheckConstraint("ck_payments_paid_status",
                    "status <> 'succeeded' OR paid_at IS NOT NULL");
                table.HasCheckConstraint("ck_payments_refunded_status",
                    "status <> 'refunded' OR refunded_at IS NOT NULL");
            });
            builder.HasKey(payment => payment.Id);
            builder.Property(payment => payment.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(payment => payment.OrderId).HasColumnName("order_id");
            builder.Property(payment => payment.Provider).HasColumnName("provider");
            builder.Property(payment => payment.ProviderPaymentId).HasColumnName("provider_payment_id");
            builder.Property(payment => payment.IdempotencyKey).HasColumnName("idempotency_key");
            builder.Property(payment => payment.Method).HasColumnName("method");
            builder.Property(payment => payment.AmountMinor).HasColumnName("amount_minor");
            builder.Property(payment => payment.Currency).HasColumnName("currency").HasColumnType("character(3)");
            builder.Property(payment => payment.Status).HasColumnName("status");
            builder.Property(payment => payment.PaidAt).HasColumnName("paid_at").HasColumnType("timestamp with time zone");
            builder.Property(payment => payment.RefundedAt).HasColumnName("refunded_at").HasColumnType("timestamp with time zone");
            builder.Property(payment => payment.AppliedAt).HasColumnName("applied_at").HasColumnType("timestamp with time zone");
            builder.Property(payment => payment.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(payment => payment.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasOne<Order>().WithMany().HasForeignKey(payment => payment.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(payment => payment.IdempotencyKey).IsUnique()
                .HasDatabaseName("ux_payments_idempotency_key");
            builder.HasIndex(payment => new { payment.Provider, payment.ProviderPaymentId }).IsUnique()
                .HasDatabaseName("ux_payments_provider_payment_id");
            builder.HasIndex(payment => payment.OrderId).IsUnique()
                .HasFilter("applied_at IS NOT NULL")
                .HasDatabaseName("ux_payments_applied_order");
        }
    }

    internal sealed class PayoutConfiguration : IEntityTypeConfiguration<Payout>
    {
        public void Configure(EntityTypeBuilder<Payout> builder)
        {
            builder.ToTable("payouts", table =>
            {
                table.HasCheckConstraint("ck_payouts_currency", "currency = 'THB'");
                table.HasCheckConstraint("ck_payouts_status",
                    "status IN ('pending', 'processing', 'succeeded', 'failed')");
                table.HasCheckConstraint("ck_payouts_amount", "amount_minor > 0");
                table.HasCheckConstraint("ck_payouts_paid",
                    "(status = 'succeeded') = (paid_at IS NOT NULL)");
            });
            builder.HasKey(payout => payout.Id);
            builder.Property(payout => payout.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(payout => payout.OrderId).HasColumnName("order_id");
            builder.Property(payout => payout.SellerBankAccountId).HasColumnName("seller_bank_account_id");
            builder.Property(payout => payout.Provider).HasColumnName("provider");
            builder.Property(payout => payout.AmountMinor).HasColumnName("amount_minor");
            builder.Property(payout => payout.Currency).HasColumnName("currency").HasColumnType("character(3)");
            builder.Property(payout => payout.IdempotencyKey).HasColumnName("idempotency_key");
            builder.Property(payout => payout.ProviderTransferId).HasColumnName("provider_transfer_id");
            builder.Property(payout => payout.Status).HasColumnName("status");
            builder.Property(payout => payout.PaidAt).HasColumnName("paid_at").HasColumnType("timestamp with time zone");
            builder.Property(payout => payout.FailureReason).HasColumnName("failure_reason");
            builder.Property(payout => payout.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(payout => payout.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasOne<Order>().WithMany().HasForeignKey(payout => payout.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<SellerBankAccount>().WithMany()
                .HasForeignKey(payout => payout.SellerBankAccountId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(payout => payout.IdempotencyKey).IsUnique()
                .HasDatabaseName("ux_payouts_idempotency_key");
            builder.HasIndex(payout => new { payout.Provider, payout.ProviderTransferId }).IsUnique()
                .HasDatabaseName("ux_payouts_provider_transfer_id");
            builder.HasIndex(payout => payout.OrderId).IsUnique()
                .HasFilter("status IN ('pending', 'processing', 'succeeded')")
                .HasDatabaseName("ux_payouts_active_order");
        }
    }
}
