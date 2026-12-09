namespace Sure.Mobile.Core
{
    public sealed class ProductListLoad
    {
        public string? Filter { get; }
        public string? Cursor { get; }
        public CancellationToken Token { get; }

        internal ProductListLoad(string? filter, string? cursor, CancellationToken token)
        {
            Filter = filter;
            Cursor = cursor;
            Token = token;
        }
    }

    public sealed class ProductListLoadState
    {
        private CancellationTokenSource? _inFlight;
        private ProductListLoad? _current;
        private bool _active;

        public bool IsBusy { get; private set; }
        public string? Cursor { get; private set; }
        public string? Filter { get; private set; }

        public void Activate()
        {
            Deactivate();
            _active = true;
        }

        public void Deactivate()
        {
            _active = false;
            _inFlight?.Cancel();
            _inFlight?.Dispose();
            _inFlight = null;
            _current = null;
            IsBusy = false;
            Cursor = null;
            Filter = null;
        }

        public ProductListLoad Begin(string? filter, bool more, CancellationToken pageToken)
        {
            if (!_active)
            {
                throw new InvalidOperationException("The product list is not active.");
            }
            if (more && (Filter != filter || Cursor == null))
            {
                throw new InvalidOperationException("No cursor for the selected filter.");
            }

            _inFlight?.Cancel();
            _inFlight?.Dispose();
            _inFlight = CancellationTokenSource.CreateLinkedTokenSource(pageToken);
            if (!more)
            {
                Cursor = null;
            }
            Filter = filter;
            _current = new ProductListLoad(filter, Cursor, _inFlight.Token);
            IsBusy = true;
            return _current;
        }

        public bool IsCurrent(ProductListLoad load)
        {
            return _active && ReferenceEquals(_current, load) &&
                Filter == load.Filter && !load.Token.IsCancellationRequested;
        }

        public bool Finish(ProductListLoad load, string? nextCursor, bool succeeded)
        {
            if (!IsCurrent(load))
            {
                return false;
            }
            if (succeeded)
            {
                Cursor = nextCursor;
            }
            IsBusy = false;
            _current = null;
            _inFlight?.Dispose();
            _inFlight = null;
            return true;
        }
    }
}
