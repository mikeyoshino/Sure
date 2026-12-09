namespace Sure.Api.Features.Members
{
    public sealed class MemberResponse
    {
        public Guid Id { get; }
        public string DisplayName { get; }
        public string PhoneE164 { get; }
        public DateTimeOffset PhoneVerifiedAt { get; }
        public string AccountStatus { get; }
        public string SellerStatus { get; }
        public string[] AvailableModes { get; } = ["buyer", "seller"];
        public SellerReadinessResponse SellerReadiness { get; }
        public MaskedBankAccountResponse? ActiveBankAccount { get; }

        public MemberResponse(
            Guid id,
            string displayName,
            string phoneE164,
            DateTimeOffset phoneVerifiedAt,
            string accountStatus,
            string sellerStatus,
            SellerReadinessResponse sellerReadiness,
            MaskedBankAccountResponse? activeBankAccount)
        {
            Id = id;
            DisplayName = displayName;
            PhoneE164 = phoneE164;
            PhoneVerifiedAt = phoneVerifiedAt;
            AccountStatus = accountStatus;
            SellerStatus = sellerStatus;
            SellerReadiness = sellerReadiness;
            ActiveBankAccount = activeBankAccount;
        }
    }

    public sealed class SellerReadinessResponse
    {
        public bool CanAcceptPayment { get; }
        public int[] BlockingCodes { get; }

        public SellerReadinessResponse(bool canAcceptPayment, int[] blockingCodes)
        {
            CanAcceptPayment = canAcceptPayment;
            BlockingCodes = blockingCodes;
        }
    }

    public sealed class MaskedBankAccountResponse
    {
        public Guid Id { get; }
        public string BankCode { get; }
        public string AccountLast4 { get; }
        public string VerificationStatus { get; }
        public bool IsActive { get; }

        public MaskedBankAccountResponse(
            Guid id,
            string bankCode,
            string accountLast4,
            string verificationStatus,
            bool isActive)
        {
            Id = id;
            BankCode = bankCode;
            AccountLast4 = accountLast4;
            VerificationStatus = verificationStatus;
            IsActive = isActive;
        }
    }
}
