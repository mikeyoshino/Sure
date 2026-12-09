using Sure.Mobile.Core;

namespace Sure.Mobile.Pages
{
    public partial class ProductTypeChooserPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private bool _busy;
        private bool _creationUncertain;

        public ProductTypeChooserPage(SureApiClient client)
        {
            _client = client;
            InitializeComponent();
#if DEBUG
            DevBanner.IsVisible = true;
#endif
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            OrderDetailPage.SetLightStatusBar(true);
            _requests.Activate();
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            ModeControl.IsVisible = mainPage?.CanSwitchMode == true;
        }

        protected override void OnDisappearing()
        {
            OrderDetailPage.SetLightStatusBar(false);
            _requests.Deactivate();
            Loading.IsRunning = false;
            Loading.IsVisible = false;
            base.OnDisappearing();
        }

        protected override bool OnBackButtonPressed()
        {
            if (_busy)
            {
                return true;
            }

            return base.OnBackButtonPressed();
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            if (!_busy)
            {
                await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
            }
        }

        private async void OnModeClicked(object? sender, EventArgs e)
        {
            if (_busy || _creationUncertain)
            {
                return;
            }

            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            if (mainPage == null || !mainPage.CanSwitchMode)
            {
                Message.Text = "กลับสู่หน้าหลักเพื่อสลับโหมด";
                Message.IsVisible = true;
                return;
            }

            _busy = true;
            try
            {
                await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
                await mainPage.SwitchModeFromNavigationAsync();
            }
            finally
            {
                _busy = false;
            }
        }

        private async void OnPhysicalClicked(object? sender, EventArgs e)
        {
            await CreateDraftAsync("physical");
        }

        private async void OnDigitalClicked(object? sender, EventArgs e)
        {
            if (_busy || _creationUncertain)
            {
                return;
            }

            if (_client.Bootstrap?.Capabilities.DigitalTradingEnabled != true)
            {
                Message.Text = "การขายสินค้าดิจิทัลยังไม่เปิดใช้งาน (4012)";
                Message.IsVisible = true;
                return;
            }

            await CreateDraftAsync("digital");
        }

        private async Task CreateDraftAsync(string productType)
        {
            if (_busy || _creationUncertain)
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            _busy = true;
            PhysicalTypeCard.IsEnabled = false;
            DigitalTypeCard.IsEnabled = false;
            ModeControl.IsEnabled = false;
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = "กำลังสร้างฉบับร่าง...";
            Message.IsVisible = true;
            try
            {
                ApiResult<ProductResponse> result =
                    await _client.CreateProductAsync(productType, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    _creationUncertain = true;
                    Message.Text =
                        "ยังไม่ทราบว่าระบบสร้างฉบับร่างแล้วหรือไม่ กรุณากลับไปโหลดรายการก่อนสร้างใหม่";
                    return;
                }

                if (result.IsSuccess && result.Data != null)
                {
                    Navigation.InsertPageBefore(
                        new ProductEditorPage(_client, result.Data.Id), this);
                    await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
                }
                else
                {
                    _creationUncertain =
                        result.FailureKind == ApiFailureKind.Network ||
                        result.FailureKind == ApiFailureKind.Protocol ||
                        (int?)result.StatusCode >= 500;
                    if (_creationUncertain)
                    {
                        Message.Text =
                            "ยังไม่ทราบว่าระบบสร้างฉบับร่างแล้วหรือไม่ กรุณากลับไปโหลดรายการก่อนสร้างใหม่";
                    }
                    else
                    {
                        Message.Text = FlowUi.Error(result);
                        await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
                _creationUncertain = true;
                Message.Text =
                    "ยังไม่ทราบว่าระบบสร้างฉบับร่างแล้วหรือไม่ กรุณากลับไปโหลดรายการก่อนสร้างใหม่";
            }
            finally
            {
                _busy = false;
                PhysicalTypeCard.IsEnabled = !_creationUncertain;
                DigitalTypeCard.IsEnabled = !_creationUncertain;
                ModeControl.IsEnabled = !_creationUncertain;
                Loading.IsVisible = false;
                Loading.IsRunning = false;
            }
        }
    }
}
