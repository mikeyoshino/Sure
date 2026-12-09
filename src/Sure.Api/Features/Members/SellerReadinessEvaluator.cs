using Sure.Api.Contracts;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Members
{
    public sealed class SellerReadinessEvaluator
    {
        public SellerReadiness Evaluate(
            User seller,
            SellerBankAccount? candidateAccount)
        {
            ArgumentNullException.ThrowIfNull(seller);

            if (seller.AccountStatus != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            if (candidateAccount != null && candidateAccount.UserId != seller.Id)
            {
                throw new InvalidOperationException(
                    "The payout account does not belong to this seller.");
            }

            List<int> blockingCodes = new List<int>();

            if (seller.SellerStatus != "verified")
            {
                blockingCodes.Add((int)ApiErrorCode.SellerVerificationRequired);
            }

            if (candidateAccount == null)
            {
                blockingCodes.Add((int)ApiErrorCode.PayoutAccountRequired);
            }
            else if (candidateAccount.VerificationStatus != "verified")
            {
                blockingCodes.Add((int)ApiErrorCode.PayoutAccountNotVerified);
            }
            else if (!candidateAccount.IsActive)
            {
                blockingCodes.Add((int)ApiErrorCode.PayoutAccountRequired);
            }

            return new SellerReadiness(blockingCodes.ToArray());
        }
    }
}
