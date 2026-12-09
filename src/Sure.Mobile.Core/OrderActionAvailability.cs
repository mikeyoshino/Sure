namespace Sure.Mobile.Core
{
    public static class OrderActionAvailability
    {
        public static bool IsAllowed(OrderResponse? order, string action)
        {
            if (order?.ViewerRole != "buyer")
            {
                return false;
            }
            if (action != "confirm_receipt" && action != "report_issue")
            {
                return false;
            }
            return order.AllowedActions.Contains(action, StringComparer.Ordinal);
        }
    }
}
