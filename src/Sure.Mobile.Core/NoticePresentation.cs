namespace Sure.Mobile.Core
{
    public static class NoticePresentation
    {
        public static bool IsRelevant(OrderListItemResponse order, string role)
        {
            ArgumentNullException.ThrowIfNull(order);

            if (role == "seller")
            {
                return order.Status == "awaiting_shipment" ||
                    order.Status == "inspection" || order.Status == "issue_open";
            }

            if (role == "buyer")
            {
                if (order.Status == "cancelled" || order.Status == "refunded" ||
                    order.ProductType != "digital")
                {
                    return false;
                }

                return order.DigitalDelivery?.Status == "ready" ||
                    order.DigitalDelivery?.Status == "revealed";
            }

            throw new ArgumentOutOfRangeException(nameof(role));
        }

        public static string Title(OrderListItemResponse order, string role)
        {
            if (!IsRelevant(order, role))
            {
                throw new ArgumentException("The order is not a notice in this mode.", nameof(order));
            }

            if (role == "buyer")
            {
                return "ข้อมูลส่งมอบพร้อมแล้ว";
            }

            if (order.Status == "inspection")
            {
                return "ผู้ซื้อกำลังตรวจรับ";
            }

            if (order.Status == "issue_open")
            {
                return "ผู้ซื้อแจ้งปัญหา";
            }

            return "ผู้ซื้อชำระแล้ว";
        }
    }
}
