using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class OrderActionAvailabilityTests
    {
        [Theory]
        [InlineData("confirm_receipt")]
        [InlineData("report_issue")]
        public void Buyer_WhenServerAllowsInspectionAction_DoesNotUsePhoneDeadline(string action)
        {
            OrderResponse order = MakeOrder("buyer", [action]);
            order.InspectionDeadlineAt = DateTimeOffset.UtcNow.AddDays(-30);
            order.Shipment.DeliveredAt = null;
            order.Issue = new OrderIssueResponse();

            Assert.True(OrderActionAvailability.IsAllowed(order, action));
        }

        [Theory]
        [InlineData("seller", "confirm_receipt")]
        [InlineData("buyer", "report_issue")]
        public void InspectionAction_WithoutBuyerAndServerPermission_IsDenied(
            string role, string action)
        {
            OrderResponse order = MakeOrder(role, ["pay"]);

            Assert.False(OrderActionAvailability.IsAllowed(order, action));
        }

        private static OrderResponse MakeOrder(string role, string[] actions)
        {
            return new OrderResponse
            {
                Id = Guid.NewGuid(),
                ViewerRole = role,
                Agreement = new OrderAgreementResponse
                {
                    Product = new ProductSnapshotResponse(),
                    Amounts = new AmountResponse()
                },
                Shipment = new OrderShipmentResponse(),
                AllowedActions = actions
            };
        }
    }
}
