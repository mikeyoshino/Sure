namespace Sure.Mobile.Core
{
    public enum OrderStatusGroup
    {
        All,
        Active,
        Completed
    }

    public static class VisualOrderGroupFilter
    {
        public static bool Matches(string status, OrderStatusGroup group)
        {
            if (group == OrderStatusGroup.All)
            {
                return true;
            }

            bool completed = status == "completed" ||
                status == "cancelled" ||
                status == "refunded";
            if (group == OrderStatusGroup.Completed)
            {
                return completed;
            }

            return status == "awaiting_payment" ||
                status == "awaiting_shipment" ||
                status == "shipped" ||
                status == "inspection" ||
                status == "issue_open";
        }
    }
}
