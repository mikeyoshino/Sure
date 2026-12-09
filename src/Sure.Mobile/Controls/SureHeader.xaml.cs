namespace Sure.Mobile.Controls
{
    public partial class SureHeader : ContentView
    {
        public event EventHandler? BackRequested;
        public event EventHandler? HelpRequested;
        public event EventHandler? ModeRequested;
        public event EventHandler? NotificationsRequested;

        public SureHeader()
        {
            InitializeComponent();
#if DEBUG
            DevBanner.IsVisible = true;
#endif
        }

        public void Present(string title, bool signedIn, bool showBack, bool showHelp = false)
        {
            HeaderTitle.Text = title;
            HeaderTitle.FontSize = 19;
            Avatar.IsVisible = signedIn && !showBack;
            BackButton.IsVisible = showBack;
            HelpButton.IsVisible = showHelp;
            BuyerControls.IsVisible = false;
            SellerControls.IsVisible = false;
        }

        public void PresentSeller(string title, bool canSwitch)
        {
            Present(title, true, false);
            HeaderTitle.FontSize = 12;
            SellerControls.IsVisible = true;
            SellerModeCard.IsVisible = canSwitch;
        }

        public void PresentBuyer(string title, bool canSwitch)
        {
            Present(title, true, false);
            HeaderTitle.FontSize = 12;
            BuyerControls.IsVisible = true;
            BuyerModeCard.IsVisible = canSwitch;
        }

        public void SetBuyerNotifications(int count)
        {
            BuyerNoticeBadge.IsVisible = count > 0;
            BuyerNoticeCount.Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private void OnBackClicked(object? sender, EventArgs e)
        {
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OnHelpClicked(object? sender, EventArgs e)
        {
            HelpRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OnModeClicked(object? sender, EventArgs e)
        {
            ModeRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OnNotificationsClicked(object? sender, EventArgs e)
        {
            NotificationsRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
