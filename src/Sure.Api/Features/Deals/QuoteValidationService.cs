using System.Numerics;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Deals
{
    public sealed class QuoteValidationService : IQuoteValidationService
    {
        private const long MaxClientSafeInteger = 9007199254740991;
        private readonly IConfiguration _configuration;
        private readonly TimeProvider _clock;

        public QuoteValidationService(IConfiguration configuration, TimeProvider clock)
        {
            _configuration = configuration;
            _clock = clock;
        }

        public QuoteTokenPayload Validate(string quoteToken)
        {
            QuoteTokenPayload quote = VerifyForCheckout(quoteToken);
            if (quote.ExpiresAt <= _clock.GetUtcNow())
            {
                throw new BusinessException(ApiErrorCode.QuoteExpired);
            }

            return quote;
        }

        public QuoteTokenPayload VerifyForCheckout(string quoteToken)
        {
            string key = _configuration["Sure:QuoteSigningKey"]
                ?? throw new InvalidOperationException("The quote signing key is not configured.");
            QuoteTokenPayload quote = new QuoteTokenSigner(key).VerifySignature(quoteToken);
            ValidatePayload(quote);
            return quote;
        }

        private static void ValidatePayload(QuoteTokenPayload quote)
        {
            BigInteger item = quote.ItemPriceMinor;
            BigInteger shipping = quote.ShippingFeeMinor;
            BigInteger buyerFee = quote.BuyerFeeMinor;
            BigInteger sellerFee = quote.SellerFeeMinor;
            BigInteger buyerTotal = quote.BuyerTotalMinor;
            BigInteger sellerTotal = quote.SellerTotalMinor;
            if (quote.ProductId == Guid.Empty || quote.Revision <= 0 ||
                quote.Currency != "THB" || quote.InspectionHours <= 0 ||
                string.IsNullOrWhiteSpace(quote.TermsVersion) ||
                item <= 0 || shipping < 0 || buyerFee < 0 || sellerFee < 0 ||
                sellerFee > item || buyerTotal <= 0 || sellerTotal <= 0 ||
                item > MaxClientSafeInteger || shipping > MaxClientSafeInteger ||
                buyerFee > MaxClientSafeInteger || sellerFee > MaxClientSafeInteger ||
                buyerTotal > MaxClientSafeInteger || sellerTotal > MaxClientSafeInteger ||
                buyerTotal != item + shipping + buyerFee ||
                sellerTotal != item + shipping - sellerFee)
            {
                throw new BusinessException(ApiErrorCode.QuoteInvalid);
            }
        }
    }
}
