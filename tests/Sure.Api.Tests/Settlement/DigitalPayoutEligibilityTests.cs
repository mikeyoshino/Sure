using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Settlement
{
    public sealed class DigitalPayoutEligibilityTests
    {
        [Fact]
        public void CanPrepare_DigitalWithoutReveal_NeverPaysSeller()
        {
            Guid orderId = Guid.NewGuid();
            Order order = new Order
            {
                Id = orderId, Status = "completed",
                ReleaseEligibleAt = DateTimeOffset.UtcNow
            };
            OrderAgreement agreement = new OrderAgreement
            {
                OrderId = orderId, Currency = "THB", ItemPriceMinor = 10000,
                InspectionHours = 24
            };
            User seller = new User { AccountStatus = "active", SellerStatus = "verified" };
            SellerBankAccount bank = new SellerBankAccount
            {
                UserId = seller.Id, IsActive = true, VerificationStatus = "verified",
                VerifiedAt = DateTimeOffset.UtcNow
            };
            DigitalFulfillment fulfillment = new DigitalFulfillment
            {
                OrderId = orderId, ReadyAt = DateTimeOffset.UtcNow.AddDays(-2)
            };
            Assert.False(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                Array.Empty<Payment>(), null, Array.Empty<Payout>(),
                new SettlementMoneySnapshot(true, false, false, null, 0, 0, "THB", false),
                DateTimeOffset.UtcNow, null, fulfillment, true));
        }
    }
}
