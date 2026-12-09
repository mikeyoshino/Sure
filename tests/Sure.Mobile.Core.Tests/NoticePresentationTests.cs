using Sure.Mobile.Core;
using Xunit;

namespace Sure.Mobile.Core.Tests
{
    public sealed class NoticePresentationTests
    {
        [Theory]
        [InlineData("seller", "awaiting_shipment", "physical", null, true)]
        [InlineData("seller", "inspection", "physical", null, true)]
        [InlineData("seller", "issue_open", "digital", null, true)]
        [InlineData("seller", "awaiting_payment", "physical", null, false)]
        [InlineData("seller", "refunded", "physical", null, false)]
        [InlineData("buyer", "awaiting_shipment", "digital", "ready", true)]
        [InlineData("buyer", "inspection", "digital", "received", false)]
        [InlineData("buyer", "inspection", "digital", "revealed", true)]
        [InlineData("buyer", "awaiting_shipment", "digital", "pending", false)]
        [InlineData("buyer", "inspection", "physical", null, false)]
        [InlineData("buyer", "refunded", "digital", "ready", false)]
        public void IsRelevant_OnlyIncludesOrdersWithActualNoticeState(
            string role, string status, string productType, string? deliveryStatus, bool expected)
        {
            OrderListItemResponse order = MakeOrder(status, productType, deliveryStatus);

            bool relevant = NoticePresentation.IsRelevant(order, role);

            Assert.Equal(expected, relevant);
        }

        [Theory]
        [InlineData("seller", "awaiting_shipment", "physical", "ผู้ซื้อชำระแล้ว")]
        [InlineData("seller", "inspection", "physical", "ผู้ซื้อกำลังตรวจรับ")]
        [InlineData("seller", "issue_open", "physical", "ผู้ซื้อแจ้งปัญหา")]
        [InlineData("buyer", "awaiting_shipment", "digital", "ข้อมูลส่งมอบพร้อมแล้ว")]
        public void Title_DescribesTheActualOrderState(
            string role, string status, string productType, string title)
        {
            OrderListItemResponse order = MakeOrder(status, productType,
                role == "buyer" ? "ready" : null);

            Assert.Equal(title, NoticePresentation.Title(order, role));
        }

        private static OrderListItemResponse MakeOrder(
            string status, string productType, string? deliveryStatus)
        {
            return new OrderListItemResponse
            {
                Id = Guid.NewGuid(),
                Status = status,
                ProductType = productType,
                DigitalDelivery = deliveryStatus == null
                    ? null : new DigitalDeliveryResponse { Status = deliveryStatus }
            };
        }
    }
}
