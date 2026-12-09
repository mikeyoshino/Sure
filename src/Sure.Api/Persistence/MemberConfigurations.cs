using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sure.Api.Persistence
{
    internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
    {
        public void Configure(EntityTypeBuilder<User> builder)
        {
            builder.ToTable("users", table =>
            {
                table.HasCheckConstraint("ck_users_account_status",
                    "account_status IN ('active', 'suspended', 'closed')");
                table.HasCheckConstraint("ck_users_seller_status",
                    "seller_status IN ('not_started', 'pending', 'verified', 'rejected')");
                table.HasCheckConstraint("ck_users_display_name",
                    "char_length(display_name) BETWEEN 1 AND 40");
            });
            builder.HasKey(user => user.Id);
            builder.Property(user => user.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(user => user.AuthSubject).HasColumnName("auth_subject");
            builder.Property(user => user.PhoneE164).HasColumnName("phone_e164");
            builder.Property(user => user.PhoneVerifiedAt).HasColumnName("phone_verified_at").HasColumnType("timestamp with time zone");
            builder.Property(user => user.DisplayName).HasColumnName("display_name").HasMaxLength(40);
            builder.Property(user => user.AccountStatus).HasColumnName("account_status");
            builder.Property(user => user.SellerStatus).HasColumnName("seller_status");
            builder.Property(user => user.VerificationReference).HasColumnName("verification_reference");
            builder.Property(user => user.TermsVersion).HasColumnName("terms_version");
            builder.Property(user => user.TermsAcceptedAt).HasColumnName("terms_accepted_at").HasColumnType("timestamp with time zone");
            builder.Property(user => user.PrivacyNoticeVersion).HasColumnName("privacy_notice_version");
            builder.Property(user => user.PrivacyNoticeShownAt).HasColumnName("privacy_notice_shown_at").HasColumnType("timestamp with time zone");
            builder.Property(user => user.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(user => user.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasIndex(user => user.AuthSubject).IsUnique().HasDatabaseName("ux_users_auth_subject");
            builder.HasIndex(user => user.PhoneE164).IsUnique().HasDatabaseName("ux_users_phone_e164");
        }
    }

    internal sealed class SellerBankAccountConfiguration : IEntityTypeConfiguration<SellerBankAccount>
    {
        public void Configure(EntityTypeBuilder<SellerBankAccount> builder)
        {
            builder.ToTable("seller_bank_accounts", table =>
            {
                table.HasCheckConstraint("ck_seller_bank_accounts_verification_status",
                    "verification_status IN ('pending', 'verified', 'rejected')");
                table.HasCheckConstraint("ck_seller_bank_accounts_active_verified",
                    "NOT is_active OR (verification_status = 'verified' AND verified_at IS NOT NULL)");
                table.HasCheckConstraint("ck_seller_bank_accounts_last4",
                    "account_last4 ~ '^[0-9]{4}$'");
            });
            builder.HasKey(account => account.Id);
            builder.Property(account => account.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(account => account.UserId).HasColumnName("user_id");
            builder.Property(account => account.BankCode).HasColumnName("bank_code");
            builder.Property(account => account.AccountHolderName).HasColumnName("account_holder_name");
            builder.Property(account => account.AccountReference).HasColumnName("account_reference");
            builder.Property(account => account.AccountLast4).HasColumnName("account_last4").HasMaxLength(4);
            builder.Property(account => account.VerificationStatus).HasColumnName("verification_status");
            builder.Property(account => account.VerifiedAt).HasColumnName("verified_at").HasColumnType("timestamp with time zone");
            builder.Property(account => account.IsActive).HasColumnName("is_active");
            builder.Property(account => account.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            builder.Property(account => account.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
            builder.HasOne<User>().WithMany().HasForeignKey(account => account.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(account => account.UserId)
                .IsUnique().HasFilter("is_active")
                .HasDatabaseName("ux_seller_bank_accounts_active_user");
        }
    }
}
