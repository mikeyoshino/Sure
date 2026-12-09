using Sure.Api.Contracts;
using Sure.Api.Features.Deals;

namespace Sure.Api.Tests.Deals
{
    public sealed class QuoteAmountsCalculatorTests
    {
        [Theory]
        [InlineData(125, 0, 3, 128, 125)]
        [InlineData(100, 25, 2, 127, 125)]
        [InlineData(1, 0, 0, 1, 1)]
        [InlineData(24, 0, 0, 24, 24)]
        [InlineData(25, 0, 1, 26, 25)]
        public void Calculate_WhenAmountsAreValid_UsesHalfUpRoundingInMinorUnits(
            long itemPriceMinor,
            long shippingFeeMinor,
            long expectedBuyerFee,
            long expectedBuyerTotal,
            long expectedSellerTotal)
        {
            QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();

            QuoteAmounts amounts = calculator.Calculate(
                itemPriceMinor,
                shippingFeeMinor,
                200,
                0);

            Assert.Equal(expectedBuyerFee, amounts.BuyerFeeMinor);
            Assert.Equal(expectedBuyerTotal, amounts.BuyerTotalMinor);
            Assert.Equal(expectedSellerTotal, amounts.SellerTotalMinor);
            Assert.Equal("THB", amounts.Currency);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(-1, 0)]
        [InlineData(100, -1)]
        [InlineData(long.MaxValue, 0)]
        [InlineData(9007199254740991, 1)]
        public void Calculate_WhenValueIsInvalidOrUnsafe_ReturnsProductPriceInvalid(
            long itemPriceMinor,
            long shippingFeeMinor)
        {
            QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                calculator.Calculate(itemPriceMinor, shippingFeeMinor, 200, 0);
            });

            Assert.Equal(ApiErrorCode.ProductPriceInvalid, exception.Code);
        }

        [Fact]
        public void Calculate_WhenSellerFeeIsConfigured_ReturnsCorrectSellerTotal()
        {
            QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();

            QuoteAmounts amounts = calculator.Calculate(125, 50, 200, 200);

            Assert.Equal(3, amounts.SellerFeeMinor);
            Assert.Equal(172, amounts.SellerTotalMinor);
        }

        [Fact]
        public void Calculate_WhenTotalIsExactlyClientSafeLimit_AcceptsBoundary()
        {
            QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();

            QuoteAmounts amounts = calculator.Calculate(9007199254740991, 0, 0, 0);

            Assert.Equal(9007199254740991, amounts.BuyerTotalMinor);
        }

        [Fact]
        public void Calculate_WhenSellerTotalWouldBeZero_RejectsUnpayableQuote()
        {
            QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                calculator.Calculate(100, 0, 0, 10000);
            });

            Assert.Equal(ApiErrorCode.ProductPriceInvalid, exception.Code);
        }

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(0, 10001)]
        public void Calculate_WhenConfiguredBasisPointsAreInvalid_RejectsConfiguration(
            int buyerFeeBasisPoints,
            int sellerFeeBasisPoints)
        {
            QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                calculator.Calculate(100, 0, buyerFeeBasisPoints, sellerFeeBasisPoints);
            });
        }
    }
}
