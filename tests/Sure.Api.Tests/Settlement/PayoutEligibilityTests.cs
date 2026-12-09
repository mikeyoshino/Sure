using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Settlement
{
    public sealed class PayoutEligibilityTests
    {
        [Fact]
        public void AddSureSettlementJobs_WithoutSelectedProviders_DoesNotScheduleWorker()
        {
            ServiceCollection services = new ServiceCollection();

            services.AddSureSettlementJobs();

            Assert.DoesNotContain(services, descriptor =>
            {
                return descriptor.ServiceType == typeof(IHostedService) &&
                    descriptor.ImplementationType == typeof(SettlementJobWorker);
            });
        }

        [Fact]
        public void CanPrepare_WhenAppliedPaymentVerifiedAndOrderReleased_ReturnsTrue()
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot money) = Eligible();

            Assert.True(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment }, null, Array.Empty<Payout>(), money, DateTimeOffset.UtcNow,
                shipment));
        }

        [Fact]
        public void CanPrepare_WhenDeliveryUnverified_ReturnsFalse()
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot money) = Eligible();
            shipment.DeliveredAt = null;

            Assert.False(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment }, null, Array.Empty<Payout>(), money, DateTimeOffset.UtcNow,
                shipment));
        }

        [Fact]
        public void CanPrepare_WhenStaffReleasesIssueBeforeInspectionDeadline_ReturnsTrue()
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot money) = Eligible();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            shipment.ShippedAt = now.AddDays(-1);
            shipment.DeliveredAt = now.AddHours(-2);
            order.ReleaseEligibleAt = now.AddMinutes(-1);
            OrderIssue issue = new OrderIssue
            {
                OrderId = order.Id,
                Description = "Resolved by staff",
                OpenedAt = now.AddHours(-1),
                Resolution = "release_seller",
                ResolvedAt = now.AddMinutes(-1)
            };

            Assert.True(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment }, issue, Array.Empty<Payout>(), money, now, shipment));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("refund_buyer", 1)]
        public void CanPrepare_WhenIssueIsOpenOrRefundOrdered_ReturnsFalse(
            string? resolution, int? resolved)
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot money) = Eligible();
            OrderIssue issue = new OrderIssue
            {
                OrderId = order.Id,
                Description = "Issue",
                OpenedAt = DateTimeOffset.UtcNow,
                Resolution = resolution,
                ResolvedAt = resolved.HasValue ? DateTimeOffset.UtcNow : null
            };

            Assert.False(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment }, issue, Array.Empty<Payout>(), money, DateTimeOffset.UtcNow,
                shipment));
        }

        [Theory]
        [InlineData(false, false, 0)]
        [InlineData(true, true, 0)]
        [InlineData(true, false, 1)]
        public void CanPrepare_WhenMoneyUnknownHeldOrPartiallyRefunded_ReturnsFalse(
            bool authoritative, bool held, long refundedMinor)
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot _) = Eligible();
            SettlementMoneySnapshot money = new SettlementMoneySnapshot(
                authoritative, held, false, payment.Id, payment.AmountMinor,
                refundedMinor, "THB", false);

            Assert.False(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment }, null, Array.Empty<Payout>(), money, DateTimeOffset.UtcNow,
                shipment));
        }

        [Theory]
        [InlineData("pending")]
        [InlineData("processing")]
        [InlineData("succeeded")]
        public void CanPrepare_WhenPriorPayoutIsActive_ReturnsFalse(string status)
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot money) = Eligible();
            Payout payout = new Payout { OrderId = order.Id, Status = status };

            Assert.False(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment }, null, new[] { payout }, money, DateTimeOffset.UtcNow,
                shipment));
        }

        [Fact]
        public void CanPrepare_WhenExtraMoneyWasReceivedButNotApplied_ReturnsFalse()
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot money) = Eligible();
            Payment extra = new Payment
            {
                OrderId = order.Id,
                Status = "succeeded",
                PaidAt = DateTimeOffset.UtcNow,
                AmountMinor = payment.AmountMinor
            };

            Assert.False(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment, extra }, null, Array.Empty<Payout>(), money, DateTimeOffset.UtcNow,
                shipment));
        }

        [Fact]
        public void CanPrepare_WhenBankBelongsToOtherSeller_ReturnsFalse()
        {
            (Order order, OrderAgreement agreement, OrderShipment shipment,
                User seller, SellerBankAccount bank,
                Payment payment, SettlementMoneySnapshot money) = Eligible();
            bank.UserId = Guid.NewGuid();

            Assert.False(PayoutEligibility.CanPrepare(order, agreement, seller, bank,
                new[] { payment }, null, Array.Empty<Payout>(), money, DateTimeOffset.UtcNow,
                shipment));
        }

        private static (Order, OrderAgreement, OrderShipment, User, SellerBankAccount, Payment,
            SettlementMoneySnapshot) Eligible()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            Order order = new Order
            {
                Id = Guid.NewGuid(),
                Status = "completed",
                ReleaseEligibleAt = now.AddMinutes(-1)
            };
            OrderAgreement agreement = new OrderAgreement
            {
                OrderId = order.Id,
                Currency = "THB",
                ItemPriceMinor = 10000,
                ShippingFeeMinor = 500,
                BuyerFeeMinor = 200,
                SellerFeeMinor = 100,
                InspectionHours = 24
            };
            OrderShipment shipment = new OrderShipment
            {
                OrderId = order.Id,
                ShippedAt = now.AddDays(-3),
                DeliveredAt = now.AddDays(-2)
            };
            User seller = new User
            {
                Id = Guid.NewGuid(),
                AccountStatus = "active",
                SellerStatus = "verified"
            };
            SellerBankAccount bank = new SellerBankAccount
            {
                UserId = seller.Id,
                IsActive = true,
                VerificationStatus = "verified",
                VerifiedAt = now.AddDays(-1)
            };
            Payment payment = new Payment
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                Status = "succeeded",
                Currency = "THB",
                AmountMinor = 10700,
                PaidAt = now.AddDays(-1),
                AppliedAt = now.AddDays(-1)
            };
            SettlementMoneySnapshot money = new SettlementMoneySnapshot(
                true, false, false, payment.Id, 10700, 0, "THB", false);
            return (order, agreement, shipment, seller, bank, payment, money);
        }
    }
}
