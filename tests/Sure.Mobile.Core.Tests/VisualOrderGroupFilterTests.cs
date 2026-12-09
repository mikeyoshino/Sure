namespace Sure.Mobile.Core.Tests
{
    public sealed class VisualOrderGroupFilterTests
    {
        [Theory]
        [InlineData("awaiting_payment", OrderStatusGroup.Active, true)]
        [InlineData("awaiting_shipment", OrderStatusGroup.Active, true)]
        [InlineData("shipped", OrderStatusGroup.Active, true)]
        [InlineData("inspection", OrderStatusGroup.Active, true)]
        [InlineData("issue_open", OrderStatusGroup.Active, true)]
        [InlineData("completed", OrderStatusGroup.Active, false)]
        [InlineData("cancelled", OrderStatusGroup.Active, false)]
        [InlineData("completed", OrderStatusGroup.Completed, true)]
        [InlineData("cancelled", OrderStatusGroup.Completed, true)]
        [InlineData("refunded", OrderStatusGroup.Completed, true)]
        [InlineData("inspection", OrderStatusGroup.Completed, false)]
        [InlineData("unknown", OrderStatusGroup.Active, false)]
        [InlineData("unknown", OrderStatusGroup.All, true)]
        public void Matches_GroupsOrderStatusesWithoutInventingProgress(
            string status, OrderStatusGroup group, bool expected)
        {
            Assert.Equal(expected, VisualOrderGroupFilter.Matches(status, group));
        }
    }
}
