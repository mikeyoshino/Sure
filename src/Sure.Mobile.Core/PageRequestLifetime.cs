namespace Sure.Mobile.Core
{
    public sealed class PageRequestLease
    {
        public CancellationToken Token { get; }
        public long Version { get; }

        internal PageRequestLease(CancellationToken token, long version)
        {
            Token = token;
            Version = version;
        }
    }

    public sealed class PageRequestLifetime
    {
        private CancellationTokenSource? _active;
        private long _version;

        public PageRequestLease Activate()
        {
            Deactivate();
            _active = new CancellationTokenSource();
            _version++;
            return new PageRequestLease(_active.Token, _version);
        }

        public PageRequestLease Capture()
        {
            if (_active == null)
            {
                throw new InvalidOperationException("The page is not active.");
            }

            return new PageRequestLease(_active.Token, _version);
        }

        public bool IsCurrent(PageRequestLease lease)
        {
            return _active != null && lease.Version == _version &&
                !lease.Token.IsCancellationRequested;
        }

        public void Deactivate()
        {
            _active?.Cancel();
            _active?.Dispose();
            _active = null;
            _version++;
        }
    }
}
