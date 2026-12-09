namespace Sure.Mobile.Core
{
    public sealed class DealSelectionState
    {
        private long _version;

        public DealResponse? Deal { get; private set; }
        public string? ShareToken { get; private set; }

        public bool CanCheckout
        {
            get
            {
                return CheckoutSubmission.CanAttempt(Deal) && ShareToken != null;
            }
        }

        public long Invalidate()
        {
            _version++;
            Deal = null;
            ShareToken = null;
            return _version;
        }

        public bool IsCurrent(long version)
        {
            return version == _version;
        }

        public bool TrySelect(long version, string token, DealResponse deal)
        {
            if (!IsCurrent(version))
            {
                return false;
            }

            Deal = deal;
            ShareToken = token;
            return true;
        }
    }
}
