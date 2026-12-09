using Sure.Api.Contracts;

namespace Sure.Api.Features.Members
{
    public sealed class SellerReadiness
    {
        public bool CanAcceptPayment { get; }
        public int[] BlockingCodes { get; }

        public SellerReadiness(int[] blockingCodes)
        {
            ArgumentNullException.ThrowIfNull(blockingCodes);

            BlockingCodes = blockingCodes;
            CanAcceptPayment = blockingCodes.Length == 0;
        }

        public void ThrowIfNotReady()
        {
            if (BlockingCodes.Length > 0)
            {
                throw new BusinessException((ApiErrorCode)BlockingCodes[0]);
            }
        }
    }
}
