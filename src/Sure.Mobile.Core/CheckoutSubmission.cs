namespace Sure.Mobile.Core
{
    public static class CheckoutSubmission
    {
        public static bool CanAttempt(DealResponse? deal)
        {
            return deal?.CanCheckout == true && deal.Quote != null &&
                !string.IsNullOrWhiteSpace(deal.Quote.Token) &&
                deal.Quote.AvailablePaymentMethods?.Length > 0;
        }
    }
}
