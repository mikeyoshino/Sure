using Sure.Api.Contracts;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Orders
{
    public sealed class DigitalRevealRulesTests
    {
        [Fact]
        public void Validate_WhenBuyerIsNotOwner_HidesOrder()
        {
            (Order order, OrderAgreement agreement, DigitalFulfillment fulfillment,
                Payment payment, SettlementMoneySnapshot money) = ReadyOrder();
            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                DigitalRevealRules.Validate(order, Guid.NewGuid(), Guid.NewGuid(), agreement,
                    fulfillment, [payment], null, money, DateTimeOffset.UtcNow, true);
            });
            Assert.Equal(ApiErrorCode.OrderNotFound, exception.Code);
        }

        [Fact]
        public void Validate_WhenPaymentIsHeld_RejectsEvenIfReadyAtExists()
        {
            (Order order, OrderAgreement agreement, DigitalFulfillment fulfillment,
                Payment payment, SettlementMoneySnapshot money) = ReadyOrder();
            money = money with { HasHoldOrUnknownOutcome = true };
            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                DigitalRevealRules.Validate(order, order.BuyerId, Guid.NewGuid(), agreement,
                    fulfillment, [payment], null, money, DateTimeOffset.UtcNow, true);
            });
            Assert.Equal(ApiErrorCode.OrderStateConflict, exception.Code);
        }

        private static (Order, OrderAgreement, DigitalFulfillment, Payment, SettlementMoneySnapshot)
            ReadyOrder()
        {
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            Order order = new Order { Id = orderId, BuyerId = Guid.NewGuid(), Status = "awaiting_shipment" };
            OrderAgreement agreement = new OrderAgreement
            {
                OrderId = orderId, Currency = "THB", ItemPriceMinor = 10000,
                ShippingFeeMinor = 0, BuyerFeeMinor = 200, InspectionHours = 24
            };
            DigitalFulfillment fulfillment = new DigitalFulfillment
            {
                OrderId = orderId, ReadyAt = DateTimeOffset.UtcNow.AddMinutes(-1)
            };
            Payment payment = new Payment
            {
                Id = paymentId, OrderId = orderId, AmountMinor = 10200,
                Currency = "THB", Status = "succeeded", PaidAt = DateTimeOffset.UtcNow,
                AppliedAt = DateTimeOffset.UtcNow
            };
            SettlementMoneySnapshot money = new SettlementMoneySnapshot(true, false,
                false, paymentId, 10200, 0, "THB", false);
            return (order, agreement, fulfillment, payment, money);
        }
    }
}
