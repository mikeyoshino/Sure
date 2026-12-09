namespace Sure.Api.Features.Deals
{
    public sealed class QuoteAmounts
    {
        public string Currency { get; }
        public long ItemPriceMinor { get; }
        public long ShippingFeeMinor { get; }
        public long BuyerFeeMinor { get; }
        public long SellerFeeMinor { get; }
        public long BuyerTotalMinor { get; }
        public long SellerTotalMinor { get; }

        public QuoteAmounts(
            long itemPriceMinor,
            long shippingFeeMinor,
            long buyerFeeMinor,
            long sellerFeeMinor,
            long buyerTotalMinor,
            long sellerTotalMinor)
        {
            Currency = "THB";
            ItemPriceMinor = itemPriceMinor;
            ShippingFeeMinor = shippingFeeMinor;
            BuyerFeeMinor = buyerFeeMinor;
            SellerFeeMinor = sellerFeeMinor;
            BuyerTotalMinor = buyerTotalMinor;
            SellerTotalMinor = sellerTotalMinor;
        }
    }
}
