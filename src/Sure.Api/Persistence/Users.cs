namespace Sure.Api.Persistence
{
    public sealed class User
    {
        public Guid Id { get; set; }
        public string AuthSubject { get; set; } = null!;
        public string PhoneE164 { get; set; } = null!;
        public DateTimeOffset PhoneVerifiedAt { get; set; }
        public string DisplayName { get; set; } = null!;
        public string AccountStatus { get; set; } = null!;
        public string SellerStatus { get; set; } = null!;
        public string? VerificationReference { get; set; }
        public string TermsVersion { get; set; } = null!;
        public DateTimeOffset TermsAcceptedAt { get; set; }
        public string PrivacyNoticeVersion { get; set; } = null!;
        public DateTimeOffset PrivacyNoticeShownAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class SellerBankAccount
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public string BankCode { get; set; } = null!;
        public string AccountHolderName { get; set; } = null!;
        public string AccountReference { get; set; } = null!;
        public string AccountLast4 { get; set; } = null!;
        public string VerificationStatus { get; set; } = null!;
        public DateTimeOffset? VerifiedAt { get; set; }
        public bool IsActive { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }
}
