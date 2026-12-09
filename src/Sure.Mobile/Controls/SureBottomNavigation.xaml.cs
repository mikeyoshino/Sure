using Sure.Mobile.Core;

namespace Sure.Mobile.Controls
{
    public enum MainTab
    {
        Home,
        Create,
        Orders,
        Account
    }

    public partial class SureBottomNavigation : ContentView
    {
        public event EventHandler<MainTab>? TabRequested;

        public SureBottomNavigation()
        {
            InitializeComponent();
            Select(MainTab.Home);
        }

        public void SetMode(string? mode)
        {
            if (mode != "buyer" && mode != "seller")
            {
                throw new ArgumentOutOfRangeException(nameof(mode));
            }

            BuyerTabs.IsVisible = mode == "buyer";
            SellerTabs.IsVisible = mode == "seller";
        }

        public void Select(MainTab? tab)
        {
            Border[] sellerBackgrounds = [HomeBackground, OrdersBackground, AccountBackground];
            Image[] sellerIcons = [HomeIcon, OrdersIcon, AccountIcon];
            Label[] sellerLabels = [HomeText, OrdersText, AccountText];
            Button[] sellerButtons = [HomeButton, OrdersButton, AccountButton];
            string[] sellerIconNames = ["nav_house", "icon_package_filter", "nav_account"];
            string[] sellerSelectedIcons = ["nav_house_buyer_active", "icon_package_nav_active",
                "nav_account_buyer_active"];
            string[] sellerDescriptions = ["หน้าหลัก", "รายการขาย", "บัญชี"];
            MainTab[] sellerTabs = [MainTab.Home, MainTab.Orders, MainTab.Account];
            for (int index = 0; index < sellerTabs.Length; index++)
            {
                bool selected = tab == sellerTabs[index];
                sellerBackgrounds[index].BackgroundColor = selected
                    ? Color.FromArgb("#F0ECFB") : Colors.Transparent;
                sellerIcons[index].Source = selected
                    ? $"{sellerSelectedIcons[index]}.png" : $"{sellerIconNames[index]}.png";
                sellerLabels[index].TextColor = selected
                    ? Color.FromArgb("#3629B7") : Color.FromArgb("#8D8B97");
                SemanticProperties.SetDescription(
                    sellerButtons[index],
                    selected ? $"{sellerDescriptions[index]} · หน้าปัจจุบัน" : sellerDescriptions[index]);
            }

            Border[] buyerBackgrounds =
                [BuyerHomeBackground, BuyerOrdersBackground, BuyerAccountBackground];
            Image[] buyerIcons = [BuyerHomeIcon, BuyerOrdersIcon, BuyerAccountIcon];
            Label[] buyerLabels = [BuyerHomeText, BuyerOrdersText, BuyerAccountText];
            string[] buyerIconNames = ["nav_house", "nav_orders", "nav_account"];
            MainTab[] buyerTabs = [MainTab.Home, MainTab.Orders, MainTab.Account];
            for (int index = 0; index < buyerTabs.Length; index++)
            {
                bool selected = tab == buyerTabs[index];
                buyerBackgrounds[index].BackgroundColor = selected
                    ? Color.FromArgb("#F0ECFB") : Colors.Transparent;
                buyerIcons[index].Source = selected
                    ? $"{buyerIconNames[index]}_buyer_active.png" : $"{buyerIconNames[index]}.png";
                buyerLabels[index].TextColor = selected
                    ? Color.FromArgb("#3629B7") : Color.FromArgb("#8D8B97");
            }
        }

        private void OnTabPressed(object? sender, EventArgs e)
        {
            if (sender is Button button && button.Parent is VisualElement pill)
            {
                NativeMotion.Press(pill, true);
            }
        }

        private void OnTabReleased(object? sender, EventArgs e)
        {
            if (sender is Button button && button.Parent is VisualElement pill)
            {
                NativeMotion.Press(pill, false);
            }
        }

        private void OnHomeClicked(object? sender, EventArgs e)
        {
            TabRequested?.Invoke(this, MainTab.Home);
        }

        private void OnOrdersClicked(object? sender, EventArgs e)
        {
            TabRequested?.Invoke(this, MainTab.Orders);
        }

        private void OnAccountClicked(object? sender, EventArgs e)
        {
            TabRequested?.Invoke(this, MainTab.Account);
        }
    }
}
