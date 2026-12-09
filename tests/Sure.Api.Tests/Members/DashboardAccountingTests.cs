using Sure.Api.Features.Members;

namespace Sure.Api.Tests.Members
{
    public sealed class DashboardAccountingTests
    {
        [Fact]
        public void Calculate_WhenReceiptsAndPayoutsVary_GroupsEachSellerAmountExactlyOnce()
        {
            DashboardOrderState[] orders =
            {
                new DashboardOrderState(101, true, false, false, null),
                new DashboardOrderState(202, true, false, true, null),
                new DashboardOrderState(303, true, false, false, "processing"),
                new DashboardOrderState(404, true, false, false, "succeeded"),
                new DashboardOrderState(505, false, false, false, null),
                new DashboardOrderState(606, true, true, false, null)
            };

            DashboardTotals totals = DashboardAccounting.Calculate(orders);

            Assert.Equal(101, totals.PendingAmountMinor);
            Assert.Equal(202, totals.HeldForIssueMinor);
            Assert.Equal(303, totals.PayoutProcessingMinor);
            Assert.Equal(1, totals.PendingOrderCount);
        }

        [Fact]
        public void Calculate_WhenTotalExceedsClientSafeInteger_RejectsRatherThanOverflowingJson()
        {
            DashboardOrderState[] orders =
            {
                new DashboardOrderState(9007199254740991, true, false, false, null),
                new DashboardOrderState(1, true, false, false, null)
            };

            Assert.Throws<InvalidOperationException>(() =>
            {
                DashboardAccounting.Calculate(orders);
            });
        }

        [Fact]
        public void Calculate_WhenRefundWasDecided_HoldsAmountUntilProviderConfirmsRefund()
        {
            DashboardOrderState[] orders =
            {
                new DashboardOrderState(125, true, false, true, "failed")
            };

            DashboardTotals totals = DashboardAccounting.Calculate(orders);

            Assert.Equal(125, totals.HeldForIssueMinor);
            Assert.Equal(0, totals.PendingAmountMinor);
        }

        [Theory]
        [InlineData("pending", "pending")]
        [InlineData("processing", "processing")]
        [InlineData("failed", "failed")]
        public void GetPayoutStatus_WhenOneAttemptExists_ReportsItsRealState(
            string status, string expected)
        {
            Assert.Equal(
                expected,
                DashboardAccounting.GetPayoutStatus(new[] { status }));
        }

        [Fact]
        public void GetPayoutStatus_WhenAnyAttemptSucceeded_ReportsConfirmedSuccess()
        {
            Assert.Equal("succeeded", DashboardAccounting.GetPayoutStatus(
                new[] { "pending", "succeeded" }));
        }

        [Theory]
        [InlineData("failed")]
        [InlineData("pending")]
        [InlineData("refunded")]
        public void IsConfirmedRefund_WhenAppliedReceiptStateIsAnomalous_RequiresReconciliation(
            string status)
        {
            Assert.Throws<InvalidOperationException>(() =>
            {
                DashboardAccounting.IsConfirmedRefund(status, null);
            });
        }

        [Fact]
        public void IsConfirmedRefund_WhenProviderConfirmedFullRefund_ExcludesOrder()
        {
            Assert.True(DashboardAccounting.IsConfirmedRefund(
                "refunded", DateTimeOffset.UtcNow));
            Assert.False(DashboardAccounting.IsConfirmedRefund("succeeded", null));
        }
    }
}
