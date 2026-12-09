using Sure.Mobile.Core;
using Sure.Mobile.Pages;

namespace Sure.Mobile
{
    public partial class App : Application
    {
        private MainPage? _rootPage;
        private string? _initialSharedDealLink;

        public void ReceiveSharedDealLink(string link)
        {
            if (_rootPage == null)
            {
                _initialSharedDealLink = link;
                return;
            }

            _rootPage.ReceiveSharedDealLink(link);
        }

        public App()
        {
            InitializeComponent();
            UserAppTheme = AppTheme.Light;
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            _rootPage = new MainPage();
            if (_initialSharedDealLink is string pending)
            {
                _initialSharedDealLink = null;
                _rootPage.ReceiveSharedDealLink(pending);
            }
            NavigationPage navigation = new NavigationPage(_rootPage)
            {
                BarBackgroundColor = Color.FromArgb("#3629B7"),
                BarTextColor = Colors.White
            };
            VisualTransition transition = new VisualTransition();
            navigation.Pushed += (sender, args) =>
            {
                if (args.Page is ContentPage page && page.Content != null)
                {
                    NativeMotion.Enter(page.Content, transition);
                }
            };
            navigation.Popped += (sender, args) =>
            {
                if (navigation.CurrentPage is ContentPage page && page.Content != null)
                {
                    NativeMotion.Enter(page.Content, transition);
                }
            };
            Window window = new Window(navigation);
            void ClearPrivateViews()
            {
                foreach (OrderDetailPage detail in navigation.Navigation.NavigationStack
                    .OfType<OrderDetailPage>())
                {
                    detail.ClearRevealedContent();
                }
                foreach (ProductEditorPage editor in navigation.Navigation.NavigationStack
                    .OfType<ProductEditorPage>())
                {
                    editor.ClearPrivateDraft();
                }
            }
            window.Deactivated += (sender, args) =>
            {
                ClearPrivateViews();
            };
            window.Stopped += (sender, args) =>
            {
                ClearPrivateViews();
            };
            return window;
        }
    }
}
