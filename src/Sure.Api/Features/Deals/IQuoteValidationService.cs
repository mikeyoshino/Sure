namespace Sure.Api.Features.Deals
{
    public interface IQuoteValidationService
    {
        QuoteTokenPayload Validate(string quoteToken);

        QuoteTokenPayload VerifyForCheckout(string quoteToken);
    }
}
