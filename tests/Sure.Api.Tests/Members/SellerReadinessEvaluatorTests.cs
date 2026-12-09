using Sure.Api.Contracts;
using Sure.Api.Features.Members;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Members
{
    public sealed class SellerReadinessEvaluatorTests
    {
        [Fact]
        public void Evaluate_WhenSellerAndAccountAreVerified_AllowsCheckout()
        {
            User seller = CreateSeller("verified");
            SellerBankAccount account = CreateBankAccount(seller, "verified", true);
            SellerReadinessEvaluator evaluator = new SellerReadinessEvaluator();

            SellerReadiness readiness = evaluator.Evaluate(seller, account);

            Assert.True(readiness.CanAcceptPayment);
            Assert.Empty(readiness.BlockingCodes);
        }

        [Fact]
        public void Evaluate_WhenSellerHasNotStartedAndHasNoAccount_ReturnsBothBlocks()
        {
            User seller = CreateSeller("not_started");
            SellerReadinessEvaluator evaluator = new SellerReadinessEvaluator();

            SellerReadiness readiness = evaluator.Evaluate(seller, null);

            Assert.False(readiness.CanAcceptPayment);
            Assert.Equal(
                new[]
                {
                    (int)ApiErrorCode.SellerVerificationRequired,
                    (int)ApiErrorCode.PayoutAccountRequired
                },
                readiness.BlockingCodes);
        }

        [Fact]
        public void Evaluate_WhenBankVerificationIsPending_ReturnsNotVerified()
        {
            User seller = CreateSeller("verified");
            SellerBankAccount account = CreateBankAccount(seller, "pending", false);
            SellerReadinessEvaluator evaluator = new SellerReadinessEvaluator();

            SellerReadiness readiness = evaluator.Evaluate(seller, account);

            Assert.Equal(
                new[] { (int)ApiErrorCode.PayoutAccountNotVerified },
                readiness.BlockingCodes);
        }

        [Fact]
        public void Evaluate_WhenBankIsVerifiedButInactive_RequiresActiveAccount()
        {
            User seller = CreateSeller("verified");
            SellerBankAccount account = CreateBankAccount(seller, "verified", false);
            SellerReadinessEvaluator evaluator = new SellerReadinessEvaluator();

            SellerReadiness readiness = evaluator.Evaluate(seller, account);

            Assert.Equal(
                new[] { (int)ApiErrorCode.PayoutAccountRequired },
                readiness.BlockingCodes);
        }

        [Fact]
        public void Evaluate_WhenBankBelongsToAnotherUser_RejectsInvalidOwnership()
        {
            User seller = CreateSeller("verified");
            SellerBankAccount account = CreateBankAccount(seller, "verified", true);
            account.UserId = Guid.NewGuid();
            SellerReadinessEvaluator evaluator = new SellerReadinessEvaluator();

            Assert.Throws<InvalidOperationException>(() =>
            {
                evaluator.Evaluate(seller, account);
            });
        }

        [Fact]
        public void Evaluate_WhenAccountIsSuspended_ReturnsAccountUnavailable()
        {
            User seller = CreateSeller("verified");
            seller.AccountStatus = "suspended";
            SellerReadinessEvaluator evaluator = new SellerReadinessEvaluator();

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                evaluator.Evaluate(seller, null);
            });

            Assert.Equal(ApiErrorCode.AccountUnavailable, exception.Code);
        }

        [Fact]
        public void ThrowIfNotReady_WhenSellerIsUnverified_ReturnsFirstBlockingBusinessCode()
        {
            SellerReadiness readiness = new SellerReadiness(
                new[] { (int)ApiErrorCode.SellerVerificationRequired,
                    (int)ApiErrorCode.PayoutAccountRequired });

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                readiness.ThrowIfNotReady();
            });

            Assert.Equal(ApiErrorCode.SellerVerificationRequired, exception.Code);
        }

        private static User CreateSeller(string status)
        {
            return new User
            {
                Id = Guid.NewGuid(),
                SellerStatus = status,
                AccountStatus = "active"
            };
        }

        private static SellerBankAccount CreateBankAccount(
            User seller,
            string status,
            bool isActive)
        {
            return new SellerBankAccount
            {
                UserId = seller.Id,
                VerificationStatus = status,
                IsActive = isActive
            };
        }
    }
}
