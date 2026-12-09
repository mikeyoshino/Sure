using Sure.Mobile.Core;

namespace Sure.Mobile.Pages
{
    public partial class DealTermsPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly PolicyDocument _terms;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private bool _busy;

        public DealTermsPage(SureApiClient client, PolicyDocument terms)
        {
            _client = client;
            _terms = terms;
            InitializeComponent();
#if DEBUG
            DevBanner.IsVisible = true;
#endif
            VersionLabel.Text = $"เวอร์ชัน {terms.Version}";
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            _requests.Activate();
            _busy = false;
            await LoadAsync();
        }

        protected override void OnDisappearing()
        {
            _requests.Deactivate();
            _busy = false;
            base.OnDisappearing();
        }

        private async void OnRetryClicked(object? sender, EventArgs e)
        {
            await LoadAsync();
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
        }

        private async Task LoadAsync()
        {
            if (_busy)
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            _busy = true;
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            RetryButton.IsVisible = false;
            PolicyText.Text = "";
            Message.Text = "";
            try
            {
                ApiResult<PolicyTextResponse> result = await _client.GetDealTermsAsync(
                    _terms, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = FlowUi.Error(result);
                    RetryButton.IsVisible = true;
                    return;
                }
                VersionLabel.Text = $"เวอร์ชัน {result.Data.Version}";
                PolicyText.Text = result.Data.Text;
                Message.Text = "";
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    Message.Text = "โหลดข้อตกลงไม่สำเร็จ กรุณาลองอีกครั้ง";
                    RetryButton.IsVisible = true;
                }
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    _busy = false;
                    Loading.IsVisible = false;
                    Loading.IsRunning = false;
                }
            }
        }
    }
}
