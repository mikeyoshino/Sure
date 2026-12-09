namespace Sure.Mobile.Core
{
    public sealed class DashboardValueLoadState
    {
        public bool HasConfirmed { get; private set; }
        public bool IsLoading { get; private set; }

        public void Begin()
        {
            IsLoading = true;
        }

        public void Complete(bool success)
        {
            if (success)
            {
                HasConfirmed = true;
            }

            IsLoading = false;
        }

        public void Reset()
        {
            HasConfirmed = false;
            IsLoading = false;
        }
    }
}
