namespace Sure.Mobile.Core
{
    public sealed class PaymentAttemptState
    {
        public Guid? Key { get; private set; }
        public string? Method { get; private set; }

        public Guid BeginNew(string method)
        {
            if (Key != null)
            {
                throw new InvalidOperationException("The existing payment attempt must be resolved first.");
            }

            Key = Guid.NewGuid();
            Method = method;
            return Key.Value;
        }

        public void ObserveFreshOrder(OrderResponse order)
        {
            if (Key == null || order.ViewerRole != "buyer" ||
                !order.AllowedActions.Contains("pay", StringComparer.Ordinal))
            {
                return;
            }
            if (order.Payment?.Status is "failed" or "cancelled")
            {
                Key = null;
                Method = null;
            }
        }
    }
}
