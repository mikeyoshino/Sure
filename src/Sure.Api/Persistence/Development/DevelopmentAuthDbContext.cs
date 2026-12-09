using Microsoft.EntityFrameworkCore;

namespace Sure.Api.Persistence.Development
{
    public sealed class OtpChallenge
    {
        public string Id { get; set; } = null!;
        public string PhoneE164 { get; set; } = null!;
        public string BrowserHash { get; set; } = null!;
        public string CodeHash { get; set; } = null!;
        public string CodeSalt { get; set; } = null!;
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset ResendAvailableAt { get; set; }
        public DateTimeOffset PrivacyNoticeShownAt { get; set; }
        public string PrivacyNoticeVersion { get; set; } = null!;
        public int WrongAttempts { get; set; }
        public DateTimeOffset? ConsumedAt { get; set; }
        public string? ContinuationHash { get; set; }
        public DateTimeOffset? ContinuationExpiresAt { get; set; }
        public DateTimeOffset? RegisteredAt { get; set; }
    }

    public sealed class DevelopmentSession
    {
        public string IdHash { get; set; } = null!;
        public Guid MemberId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
    }

    public sealed class AuthRateState
    {
        public string KeyHash { get; set; } = null!;
        public DateTimeOffset WindowStartedAt { get; set; }
        public int Count { get; set; }
    }

    public sealed class DevelopmentAuthDbContext : DbContext
    {
        public DevelopmentAuthDbContext(DbContextOptions<DevelopmentAuthDbContext> options)
            : base(options)
        {
        }

        public DbSet<OtpChallenge> Challenges { get; set; } = null!;
        public DbSet<DevelopmentSession> Sessions { get; set; } = null!;
        public DbSet<AuthRateState> RateStates { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("sure_dev");
            modelBuilder.Entity<OtpChallenge>(builder =>
            {
                builder.ToTable("otp_challenges");
                builder.HasKey(challenge => challenge.Id);
                builder.Property(challenge => challenge.Id).HasColumnName("id").HasMaxLength(64);
                builder.Property(challenge => challenge.PhoneE164).HasColumnName("phone_e164").HasMaxLength(16);
                builder.Property(challenge => challenge.BrowserHash).HasColumnName("browser_hash").HasMaxLength(64);
                builder.Property(challenge => challenge.CodeHash).HasColumnName("code_hash").HasMaxLength(128);
                builder.Property(challenge => challenge.CodeSalt).HasColumnName("code_salt").HasMaxLength(64);
                builder.Property(challenge => challenge.CreatedAt).HasColumnName("created_at");
                builder.Property(challenge => challenge.ExpiresAt).HasColumnName("expires_at");
                builder.Property(challenge => challenge.ResendAvailableAt).HasColumnName("resend_available_at");
                builder.Property(challenge => challenge.PrivacyNoticeShownAt).HasColumnName("privacy_notice_shown_at");
                builder.Property(challenge => challenge.PrivacyNoticeVersion).HasColumnName("privacy_notice_version").HasMaxLength(80);
                builder.Property(challenge => challenge.WrongAttempts).HasColumnName("wrong_attempts");
                builder.Property(challenge => challenge.ConsumedAt).HasColumnName("consumed_at");
                builder.Property(challenge => challenge.ContinuationHash).HasColumnName("continuation_hash").HasMaxLength(64);
                builder.Property(challenge => challenge.ContinuationExpiresAt).HasColumnName("continuation_expires_at");
                builder.Property(challenge => challenge.RegisteredAt).HasColumnName("registered_at");
                builder.HasIndex(challenge => new { challenge.PhoneE164, challenge.CreatedAt });
                builder.HasIndex(challenge => challenge.ContinuationHash).IsUnique();
            });
            modelBuilder.Entity<DevelopmentSession>(builder =>
            {
                builder.ToTable("sessions");
                builder.HasKey(session => session.IdHash);
                builder.Property(session => session.IdHash).HasColumnName("id_hash").HasMaxLength(64);
                builder.Property(session => session.MemberId).HasColumnName("member_id");
                builder.Property(session => session.CreatedAt).HasColumnName("created_at");
                builder.Property(session => session.ExpiresAt).HasColumnName("expires_at");
                builder.Property(session => session.RevokedAt).HasColumnName("revoked_at");
                builder.HasIndex(session => session.MemberId);
            });
            modelBuilder.Entity<AuthRateState>(builder =>
            {
                builder.ToTable("rate_states");
                builder.HasKey(state => state.KeyHash);
                builder.Property(state => state.KeyHash).HasColumnName("key_hash").HasMaxLength(64);
                builder.Property(state => state.WindowStartedAt).HasColumnName("window_started_at");
                builder.Property(state => state.Count).HasColumnName("count");
            });
        }
    }
}
