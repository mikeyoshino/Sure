using System.Numerics;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Deals
{
    public sealed class QuoteAmountsCalculator
    {
        private const long MaxClientSafeInteger = 9007199254740991;
        private const int BasisPointDenominator = 10000;

        public QuoteAmounts Calculate(
            long itemPriceMinor,
            long shippingFeeMinor,
            int buyerFeeBasisPoints,
            int sellerFeeBasisPoints)
        {
            if (buyerFeeBasisPoints < 0 || buyerFeeBasisPoints > BasisPointDenominator)
            {
                throw new ArgumentOutOfRangeException(nameof(buyerFeeBasisPoints));
            }

            if (sellerFeeBasisPoints < 0 || sellerFeeBasisPoints > BasisPointDenominator)
            {
                throw new ArgumentOutOfRangeException(nameof(sellerFeeBasisPoints));
            }

            if (itemPriceMinor <= 0 || shippingFeeMinor < 0)
            {
                throw new BusinessException(ApiErrorCode.ProductPriceInvalid);
            }

            BigInteger item = itemPriceMinor;
            BigInteger shipping = shippingFeeMinor;
            BigInteger buyerFee = (item * buyerFeeBasisPoints + 5000) / BasisPointDenominator;
            BigInteger sellerFee = (item * sellerFeeBasisPoints + 5000) / BasisPointDenominator;
            BigInteger buyerTotal = item + shipping + buyerFee;
            BigInteger sellerTotal = item + shipping - sellerFee;

            if (item > MaxClientSafeInteger ||
                shipping > MaxClientSafeInteger ||
                buyerFee > MaxClientSafeInteger ||
                sellerFee > MaxClientSafeInteger ||
                buyerTotal > MaxClientSafeInteger ||
                sellerTotal > MaxClientSafeInteger ||
                sellerTotal <= 0)
            {
                throw new BusinessException(ApiErrorCode.ProductPriceInvalid);
            }

            return new QuoteAmounts(
                itemPriceMinor,
                shippingFeeMinor,
                (long)buyerFee,
                (long)sellerFee,
                (long)buyerTotal,
                (long)sellerTotal);
        }
    }
}
