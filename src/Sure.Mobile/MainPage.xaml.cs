using System.Globalization;
using System.Net;
using Sure.Mobile.Core;
using Sure.Mobile.Controls;
using Sure.Mobile.Pages;

namespace Sure.Mobile
{
    public partial class MainPage : ContentPage
    {
        private readonly IDispatcherTimer _countdown;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private readonly VisualTransition _screenTransition = new VisualTransition();
        private readonly DashboardValueLoadState _sellerBalanceLoad = new DashboardValueLoadState();
        private readonly DashboardValueLoadState _buyerCountsLoad = new DashboardValueLoadState();
        private SureApiClient? _apiClient;
        private OtpChallengeResponse? _challenge;
        private string? _registrationToken;
        private DateTimeOffset? _registrationExpiresAt;
        private DateTimeOffset? _resendThrottleUntil;
        private string? _phoneNumber;
        private bool _started;
        private bool _busy;
        private Task _startupTask = Task.CompletedTask;
        private bool _accountTabRequested;
        private bool _createNavigationPending;
        private bool _signupMode;
        private MemberResponse? _member;
        private string? _activeMode;
        private Guid? _previewOrderId;
        private Guid? _reauthOrderId;
        private Guid? _reauthMemberId;
        private ProductShareLink? _pendingDealLink;

        private enum Screen
        {
            Startup,
            Unavailable,
            ModeChoice,
            Phone,
            Otp,
            Registration,
            Success,
            Policy,
            Home,
            Account
        }
        private Screen _activeScreen = Screen.Startup;
        private Screen _previousScreen = Screen.Phone;

        public MainPage()
        {
            InitializeComponent();
            NavigationPage.SetHasNavigationBar(this, false);
            PageHeader.BackRequested += OnHeaderBackRequested;
            PageHeader.HelpRequested += OnHelpRequested;
            PageHeader.ModeRequested += OnSwitchModeClicked;
            PageHeader.NotificationsRequested += OnNotificationsRequested;
            BottomNavigation.TabRequested += OnTabRequested;
            AccountView.TermsRequested += OnOpenTermsClicked;
            AccountView.PrivacyRequested += OnOpenPrivacyClicked;
            AccountView.HelpRequested += OnHelpRequested;
            AccountView.LogoutRequested += OnLogoutClicked;
            _countdown = Dispatcher.CreateTimer();
            _countdown.Interval = TimeSpan.FromSeconds(1);
            _countdown.Tick += OnCountdownTick;
            ShowScreen(Screen.Startup);
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (_started)
            {
                return;
            }

            _started = true;
            _requests.Activate();
            _startupTask = StartAsync();
            await _startupTask;
            if (_accountTabRequested)
            {
                await OpenAccountTabAsync();
            }
        }

        protected override void OnDisappearing()
        {
            _countdown.Stop();
            _requests.Deactivate();
            _started = false;
            base.OnDisappearing();
        }

        private async Task StartAsync()
        {
            PageRequestLease operation = _requests.Capture();
            ShowScreen(Screen.Startup);
            SetBusy(true);
            try
            {
                if (_apiClient == null)
                {
                    SureApiClient created = await CreateClientAsync(operation.Token);
                    if (!_requests.IsCurrent(operation))
                    {
                        created.Dispose();
                        return;
                    }

                    _apiClient = created;
                }

                ApiResult<BootstrapResponse> bootstrap = await _apiClient.BootstrapAsync(operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!bootstrap.IsSuccess)
                {
                    ShowUnavailable(DescribeError(bootstrap));
                    return;
                }

                RenderPolicies();
                ApiResult<MemberResponse> me = await _apiClient.GetMeAsync(operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (me.IsSuccess && me.Data != null)
                {
                    if (_reauthOrderId != null && me.Data.Id != _reauthMemberId)
                    {
                        _reauthOrderId = null;
                        _reauthMemberId = null;
                        ShowUnavailable("บัญชีที่เข้าสู่ระบบเปลี่ยนไป ไม่สามารถเปิดข้อมูลของผู้ซื้อเดิม");
                        return;
                    }
                    ShowMember(me.Data);
                    if (_reauthOrderId != null)
                    {
                        _phoneNumber = me.Data.PhoneE164;
                        PhoneEntry.Text = _phoneNumber;
                        ShowScreen(Screen.Phone);
                    }
                    else if (_activeMode != null)
                    {
                        await LoadDashboardAsync();
                    }
                    await OpenPendingDealAsync();
                }
                else if (me.StatusCode == HttpStatusCode.Unauthorized && me.ErrorCode == 1010)
                {
                    _member = null;
                    ResetSellerBalance();
                    ResetBuyerDashboard();
                    if (_registrationToken != null &&
                        _registrationExpiresAt > DateTimeOffset.UtcNow)
                    {
                        ShowScreen(Screen.Registration);
                    }
                    else if (_challenge != null &&
                             _challenge.ExpiresAt > DateTimeOffset.UtcNow)
                    {
                        ShowScreen(Screen.Otp);
                        _countdown.Start();
                    }
                    else
                    {
                        _registrationToken = null;
                        _challenge = null;
                        _resendThrottleUntil = null;
                        if (_pendingDealLink != null)
                        {
                            _activeMode = "buyer";
                        }
                        ShowScreen(_activeMode == null ? Screen.ModeChoice : Screen.Phone);
                    }
                }
                else
                {
                    ShowUnavailable(DescribeError(me));
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (HttpRequestException)
            {
                if (_requests.IsCurrent(operation))
                {
                    ShowUnavailable("เครือข่ายไม่พร้อมใช้งานหรือตรวจสอบใบรับรอง HTTPS ไม่สำเร็จ กรุณาตรวจสอบการเชื่อมต่อแล้วลองใหม่");
                }
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    ShowUnavailable("ไม่สามารถเริ่มแอปได้ กรุณาตรวจสอบการตั้งค่าบริการแล้วลองใหม่");
                }
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    SetBusy(false);
                }
            }
        }

        private static async Task<SureApiClient> CreateClientAsync(CancellationToken cancellationToken)
        {
#if DEBUG
            string? fingerprint = await ReadOptionalAssetAsync("dev-cert.sha256", cancellationToken);
            if (string.IsNullOrWhiteSpace(fingerprint))
            {
                throw new HttpRequestException("The development certificate pin is missing.");
            }

            HttpClientHandler handler = new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false
            };
            handler.ServerCertificateCustomValidationCallback = (request, certificate, chain, errors) =>
            {
                return DevelopmentCertificatePin.Matches(
                    certificate, fingerprint, request.RequestUri);
            };
            return new SureApiClient(new Uri("https://localhost:7285/"), handler);
#else
            string? endpointText = await ReadOptionalAssetAsync("api-url.txt", cancellationToken);
            if (!Uri.TryCreate(endpointText?.Trim(), UriKind.Absolute, out Uri? endpoint) ||
                endpoint.Scheme != Uri.UriSchemeHttps ||
                endpoint.IsLoopback)
            {
                throw new InvalidOperationException("The production HTTPS endpoint is not configured.");
            }

            return new SureApiClient(endpoint, isProduction: true);
#endif
        }

        private static async Task<string?> ReadOptionalAssetAsync(
            string fileName, CancellationToken cancellationToken)
        {
            try
            {
                await using Stream stream = await FileSystem.OpenAppPackageFileAsync(fileName);
                using StreamReader reader = new StreamReader(stream);
                return await reader.ReadToEndAsync(cancellationToken);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }

        private void ShowScreen(Screen screen)
        {
            bool changed = _activeScreen != screen;
            StartupPanel.IsVisible = screen == Screen.Startup;
            UnavailablePanel.IsVisible = screen == Screen.Unavailable;
            ModeChoicePanel.IsVisible = screen == Screen.ModeChoice;
            PageHeader.IsVisible = screen != Screen.ModeChoice;
            ContentFrame.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
            {
                CornerRadius = screen == Screen.ModeChoice
                    ? new CornerRadius(0) : new CornerRadius(23, 23, 0, 0)
            };
            PhonePanel.IsVisible = screen == Screen.Phone;
            OtpPanel.IsVisible = screen == Screen.Otp;
            RegistrationPanel.IsVisible = screen == Screen.Registration;
            SuccessPanel.IsVisible = screen == Screen.Success;
            PolicyPanel.IsVisible = screen == Screen.Policy;
            HomePanel.IsVisible = screen == Screen.Home && _activeMode == "seller";
            BuyerHomePanel.IsVisible = screen == Screen.Home && _activeMode == "buyer";
            AccountView.IsVisible = screen == Screen.Account;
            AccountAvatar.IsVisible = screen == Screen.Account;
            BottomNavigation.IsVisible = screen == Screen.Home || screen == Screen.Account;
            if (BottomNavigation.IsVisible)
            {
                BottomNavigation.SetMode(_activeMode);
            }

            if (screen == Screen.Home)
            {
                string greeting = $"สวัสดี {_member?.DisplayName ?? "สมาชิก Sure"}";
                if (_activeMode == "buyer")
                {
                    bool canSwitch = _member?.AvailableModes.Contains("seller") == true;
                    PageHeader.PresentBuyer(greeting, canSwitch);
                }
                else
                {
                    bool canSwitch = _member?.AvailableModes.Contains("buyer") == true;
                    PageHeader.PresentSeller(greeting, canSwitch);
                }

                BottomNavigation.Select(MainTab.Home);
                PageHeader.HeightRequest = 58;
            }
            else if (screen == Screen.Account)
            {
                PageHeader.Present("บัญชีของคุณ", false, true, true);
                BottomNavigation.Select(MainTab.Account);
                PageHeader.HeightRequest = 65;
            }
            else
            {
                string title = screen switch
                {
                    Screen.Otp => "ยืนยันเบอร์โทร",
                    Screen.Registration => "สมัครสมาชิก",
                    Screen.Success => "สำเร็จ",
                    Screen.Policy => "เอกสาร",
                    Screen.ModeChoice => "Sure.",
                    _ => _signupMode ? "สมัครสมาชิก" : "เข้าสู่ระบบ"
                };
                PageHeader.Present(title, false, screen != Screen.Startup);
                PageHeader.HeightRequest = 46;
            }
            ErrorLabel.IsVisible = false;
            _activeScreen = screen;
            LoadingStrip.IsVisible = _busy && IsActionProgressScreen(screen);
            LoadingSpinner.IsRunning = LoadingStrip.IsVisible;
            LoadingSpinner.IsVisible = LoadingStrip.IsVisible;
            LoadingLabel.IsVisible = LoadingStrip.IsVisible;
            StartupLoading.IsRunning = screen == Screen.Startup;
            if (changed)
            {
                VisualElement? panel = screen switch
                {
                    Screen.Phone => PhonePanel,
                    Screen.ModeChoice => ModeChoicePanel,
                    Screen.Otp => OtpPanel,
                    Screen.Registration => RegistrationPanel,
                    Screen.Success => SuccessPanel,
                    Screen.Policy => PolicyPanel,
                    Screen.Home => _activeMode == "buyer" ? BuyerHomePanel : HomePanel,
                    Screen.Account => AccountView,
                    _ => null
                };
                if (panel != null)
                {
                    NativeMotion.Enter(panel, _screenTransition);
                }
            }
        }

        protected override bool OnBackButtonPressed()
        {
            if (_activeScreen == Screen.Account)
            {
                OnHeaderBackRequested(this, EventArgs.Empty);
                return true;
            }

            return base.OnBackButtonPressed();
        }

        private async void OnHeaderBackRequested(object? sender, EventArgs e)
        {
            if (_busy)
            {
                return;
            }

            if (_activeScreen == Screen.Policy)
            {
                ShowScreen(_previousScreen);
            }
            else if (_activeScreen == Screen.Account)
            {
                ShowScreen(Screen.Home);
                await PageScroll.ScrollToAsync(0, 0, false);
            }
            else if (_activeScreen == Screen.Otp)
            {
                OnChangePhoneClicked(sender, e);
            }
            else if (_activeScreen == Screen.Registration)
            {
                ShowScreen(Screen.Phone);
            }
            else if (_activeScreen == Screen.Success)
            {
                OnStartUsingClicked(sender, e);
            }
            else if (_activeScreen == Screen.Phone && _signupMode)
            {
                SetPhoneMode(false);
            }
            else if (_activeScreen == Screen.Phone && _member == null)
            {
                _activeMode = null;
                ShowScreen(Screen.ModeChoice);
            }
        }

        private async void OnBuyerModeClicked(object? sender, EventArgs e)
        {
            await SelectModeAsync("buyer");
        }

        private async void OnBuyerChoiceTapped(object? sender, TappedEventArgs e)
        {
            NativeMotion.Tap(BuyerChoiceCard);
            await Task.Delay(90);
            OnBuyerModeClicked(sender, e);
        }

        private async void OnSellerModeClicked(object? sender, EventArgs e)
        {
            await SelectModeAsync("seller");
        }

        private async void OnSellerChoiceTapped(object? sender, TappedEventArgs e)
        {
            NativeMotion.Tap(SellerChoiceCard);
            await Task.Delay(90);
            OnSellerModeClicked(sender, e);
        }

        public bool CanSwitchMode
        {
            get
            {
                return _member?.AvailableModes.Contains("buyer") == true &&
                    _member.AvailableModes.Contains("seller");
            }
        }

        public async Task SwitchModeFromNavigationAsync()
        {
            await _startupTask;
            if (CanSwitchMode)
            {
                await SelectModeAsync(_activeMode == "buyer" ? "seller" : "buyer");
            }
        }

        private async void OnSwitchModeClicked(object? sender, EventArgs e)
        {
            await SwitchModeFromNavigationAsync();
        }

        private async void OnNotificationsRequested(object? sender, EventArgs e)
        {
            if (_busy || _apiClient == null ||
                (_activeMode != "seller" && _activeMode != "buyer"))
            {
                return;
            }

            await Navigation.PushAsync(new NotificationsPage(_apiClient, _activeMode),
                VisualTransition.UsePlatformSlide);
        }

        private async Task SelectModeAsync(string mode)
        {
            if (_busy)
            {
                return;
            }

            if (_member != null && _member.AvailableModes.Length != 0 &&
                !_member.AvailableModes.Contains(mode, StringComparer.Ordinal))
            {
                ShowError("บัญชีนี้ไม่รองรับโหมดที่เลือก");
                return;
            }

            _activeMode = mode;
            if (_member == null)
            {
                ShowScreen(Screen.Phone);
                return;
            }

            ShowScreen(Screen.Home);
            await PageScroll.ScrollToAsync(0, 0, false);
            await LoadDashboardAsync();
        }

        private async void OnHelpRequested(object? sender, EventArgs e)
        {
            await DisplayAlertAsync(
                "ความช่วยเหลือ",
                "แอปนี้เป็นเวอร์ชันทดสอบ DEV TEST ไม่มีบริการช่วยเหลือแบบสดหรือช่องทางติดต่อภายในแอป โปรดอ่านเงื่อนไขการใช้บริการและความเป็นส่วนตัวในหน้าบัญชี",
                "ตกลง");
        }

        private async void OnTabRequested(object? sender, MainTab tab)
        {
            if (_busy || _apiClient == null)
            {
                return;
            }

            if (tab == MainTab.Home)
            {
                ShowScreen(Screen.Home);
                await PageScroll.ScrollToAsync(0, 0, false);
            }
            else if (tab == MainTab.Account)
            {
                await OpenAccountTabAsync();
            }
            else if (tab == MainTab.Create)
            {
                if (_activeMode == "buyer")
                {
                    await Navigation.PushAsync(new OrdersPage(_apiClient, readyDigitalFirst: true),
                        VisualTransition.UsePlatformSlide);
                    return;
                }

                if (_createNavigationPending)
                {
                    return;
                }

                _createNavigationPending = true;
                try
                {
                    await Navigation.PushAsync(new ProductsPage(_apiClient, startCreate: true),
                        VisualTransition.UsePlatformSlide);
                }
                finally
                {
                    _createNavigationPending = false;
                }
            }
            else if (tab == MainTab.Orders)
            {
                await Navigation.PushAsync(new OrdersPage(_apiClient, sellerFirst: _activeMode == "seller"),
                    VisualTransition.UsePlatformSlide);
            }
        }

        public async Task OpenAccountTabAsync()
        {
            _accountTabRequested = true;
            if (!_started)
            {
                return;
            }

            await _startupTask;
            if (_busy || _apiClient == null || _member == null ||
                (_activeScreen != Screen.Home && _activeScreen != Screen.Account))
            {
                return;
            }

            _accountTabRequested = false;
            AccountView.ShowBank(false);
            ShowScreen(Screen.Account);
            await PageScroll.ScrollToAsync(0, 0, false);
        }

        public void BeginReauthenticationForOrder(Guid orderId)
        {
            if (_member == null || orderId == Guid.Empty)
            {
                throw new InvalidOperationException("Reauthentication requires the current member.");
            }

            _reauthOrderId = orderId;
            _reauthMemberId = _member.Id;
        }

        public void ReceiveSharedDealLink(string text)
        {
            if (!ProductShareLink.TryCreate(text.Trim(), out ProductShareLink? link))
            {
                ShowError("ลิงก์สินค้าที่แชร์ไม่ถูกต้อง");
                return;
            }

            _pendingDealLink = link;
            if (_apiClient == null)
            {
                return;
            }

            if (_member == null)
            {
                _activeMode = "buyer";
                ShowScreen(Screen.Phone);
                return;
            }

            _ = OpenPendingDealAsync();
        }

        private async Task OpenPendingDealAsync()
        {
            if (_pendingDealLink is not ProductShareLink link || _apiClient == null ||
                _member == null)
            {
                return;
            }

            _pendingDealLink = null;
            try
            {
                await Navigation.PushAsync(new DealPage(_apiClient, link.Url),
                    VisualTransition.UsePlatformSlide);
            }
            catch (Exception)
            {
                _pendingDealLink = link;
                ShowError("เปิดลิงก์สินค้าไม่สำเร็จ กรุณาลองอีกครั้ง");
            }
        }

        private async void OnAccountClicked(object? sender, EventArgs e)
        {
            if (_busy || _member == null)
            {
                return;
            }

            AccountView.ShowBank(true);
            ShowScreen(Screen.Account);
            await PageScroll.ScrollToAsync(0, 0, false);
        }

        private void OnPhoneModeClicked(object? sender, EventArgs e)
        {
            SetPhoneMode(!_signupMode);
        }

        private void SetPhoneMode(bool signup)
        {
            _signupMode = signup;
            PhoneTitle.Text = signup ? "ยินดีต้อนรับสู่ Sure" : "ยินดีต้อนรับกลับ";
            PhoneSubtitle.Text = signup ? "สร้างบัญชีด้วยเบอร์โทร" : "เข้าสู่ระบบด้วยเบอร์โทร";
            PhoneFooterLabel.Text = signup ? "มีบัญชีแล้ว?" : "ยังไม่มีบัญชี?";
            PhoneModeButton.Text = signup ? "เข้าสู่ระบบ" : "สมัครสมาชิก";
            ShowScreen(Screen.Phone);
        }

        private void ShowUnavailable(string message)
        {
            ShowScreen(Screen.Unavailable);
            UnavailableMessage.Text = message;
        }

        private void ShowError(string message)
        {
            ErrorLabel.Text = message;
            ErrorLabel.IsVisible = true;
            SemanticScreenReader.Announce(message);
        }

        private void SetBusy(bool busy, string? message = null)
        {
            _busy = busy;
            LoadingStrip.IsVisible = busy && IsActionProgressScreen(_activeScreen);
            LoadingSpinner.IsRunning = LoadingStrip.IsVisible;
            LoadingSpinner.IsVisible = LoadingStrip.IsVisible;
            LoadingLabel.IsVisible = LoadingStrip.IsVisible;
            LoadingLabel.Text = message ?? "กำลังดำเนินการ...";
            RequestOtpButton.IsEnabled = !busy;
            VerifyButton.IsEnabled = !busy;
            RegisterButton.IsEnabled = !busy;
            RefreshButton.IsEnabled = !busy;
            LogoutButton.IsEnabled = !busy;
            PolicyBackButton.IsEnabled = !busy;
            UpdateCountdown();
        }

        private static bool IsActionProgressScreen(Screen screen)
        {
            return screen != Screen.Home &&
                screen != Screen.Startup &&
                screen != Screen.Policy;
        }

        private void RenderPolicies()
        {
            BootstrapResponse? bootstrap = _apiClient?.Bootstrap;
            if (bootstrap == null)
            {
                return;
            }

            PrivacyLabel.Text = $"การขอรหัสนี้ใช้ประกาศความเป็นส่วนตัวเวอร์ชัน {bootstrap.Policies.Privacy.Version}\n{bootstrap.Policies.Privacy.Url}";
            TermsLabel.Text = $"ข้อกำหนดเวอร์ชัน {bootstrap.Policies.Terms.Version}\n{bootstrap.Policies.Terms.Url}\nประกาศความเป็นส่วนตัว: {bootstrap.Policies.Privacy.Url}";
            DisplayNameEntry.MaxLength = bootstrap.Limits.MaxDisplayNameLength;
            OtpEntry.MaxLength = bootstrap.Auth.OtpLength;
        }

        private async void OnOpenTermsClicked(object? sender, EventArgs e)
        {
            await OpenPolicyAsync(PolicyKind.Terms);
        }

        private async void OnOpenPrivacyClicked(object? sender, EventArgs e)
        {
            await OpenPolicyAsync(PolicyKind.Privacy);
        }

        private async Task OpenPolicyAsync(PolicyKind kind)
        {
            if (_busy || _apiClient == null)
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            _previousScreen = _activeScreen;
            if (kind == PolicyKind.Terms)
            {
                PolicyTitleLabel.Text = "ข้อกำหนดการใช้บริการ";
            }
            else
            {
                PolicyTitleLabel.Text = "ประกาศความเป็นส่วนตัว";
            }
            PolicyContentLabel.Text = "";
            ShowScreen(Screen.Policy);
            PolicyLoading.IsVisible = true;
            PolicyLoading.IsRunning = true;
            await PageScroll.ScrollToAsync(0, 0, false);
            if (!_requests.IsCurrent(operation))
            {
                return;
            }

            SetBusy(true);
            try
            {
                ApiResult<PolicyTextResponse> result = await _apiClient.GetPolicyAsync(
                    kind, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    PolicyContentLabel.Text = $"ไม่สามารถแสดงเอกสารได้: {DescribeError(result)}";
                    return;
                }

                PolicyTitleLabel.Text += $" · {result.Data.Version}";
                PolicyContentLabel.Text = result.Data.Text;
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    SetBusy(false);
                    PolicyLoading.IsRunning = false;
                    PolicyLoading.IsVisible = false;
                }
            }
        }

        private void OnPolicyBackClicked(object? sender, EventArgs e)
        {
            if (!_busy)
            {
                ShowScreen(_previousScreen);
            }
        }

        private async void OnRetryClicked(object? sender, EventArgs e)
        {
            if (_busy)
            {
                return;
            }

            await StartAsync();
        }

        private async void OnRequestOtpClicked(object? sender, EventArgs e)
        {
            if (_busy || _apiClient == null)
            {
                return;
            }

            string phone = PhoneEntry.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(phone))
            {
                ShowError("กรุณากรอกเบอร์โทรศัพท์");
                return;
            }

            _phoneNumber = phone;
            await RequestOtpAsync();
        }

        private async Task RequestOtpAsync()
        {
            if (_apiClient == null || _phoneNumber == null)
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            SetBusy(true, "กำลังขอรหัส OTP...");
            ErrorLabel.IsVisible = false;
            try
            {
                ApiResult<OtpChallengeResponse> result = await _apiClient.RequestOtpAsync(
                    _phoneNumber, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    if (result.ErrorCode == 9008)
                    {
                        await StartAsync();
                        return;
                    }

                    if (result.RetryAfter.HasValue)
                    {
                        _resendThrottleUntil = DateTimeOffset.UtcNow + result.RetryAfter.Value;
                    }

                    ShowError(DescribeError(result));
                    return;
                }

                _challenge = result.Data;
                _resendThrottleUntil = null;
                OtpEntry.Text = "";
                OtpDestinationLabel.Text = $"ส่งรหัสไปยัง {result.Data.PhoneMasked}";
                ShowScreen(Screen.Otp);
                _countdown.Start();
                UpdateCountdown();
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    SetBusy(false);
                }
            }
        }

        private void OnCountdownTick(object? sender, EventArgs e)
        {
            UpdateCountdown();
        }

        private void UpdateCountdown()
        {
            if (_challenge == null)
            {
                ResendButton.IsEnabled = false;
                return;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset resendAt = _challenge.ResendAvailableAt;
            if (_resendThrottleUntil > resendAt)
            {
                resendAt = _resendThrottleUntil.Value;
            }

            TimeSpan resend = resendAt - now;
            ResendButton.IsEnabled = !_busy && resend <= TimeSpan.Zero;
            ResendButton.Text = resend <= TimeSpan.Zero
                ? "ส่งรหัสอีกครั้ง"
                : $"ส่งอีกครั้ง ({Math.Max(0, (int)Math.Ceiling(resend.TotalSeconds))}s)";
            if (now >= _challenge.ExpiresAt)
            {
                OtpExpiryLabel.Text = "รหัสหมดอายุแล้ว กรุณาขอรหัสใหม่";
                VerifyButton.IsEnabled = false;
                if (ResendButton.IsEnabled)
                {
                    _countdown.Stop();
                }
            }
            else
            {
                VerifyButton.IsEnabled = !_busy;
                TimeSpan remaining = _challenge.ExpiresAt - now;
                OtpExpiryLabel.Text = $"เหลือ {(int)remaining.TotalMinutes}:{remaining.Seconds:D2}";
            }
        }

        private async void OnResendClicked(object? sender, EventArgs e)
        {
            if (_busy || _challenge == null ||
                DateTimeOffset.UtcNow < _challenge.ResendAvailableAt ||
                DateTimeOffset.UtcNow < _resendThrottleUntil)
            {
                return;
            }

            await RequestOtpAsync();
        }

        private void OnChangePhoneClicked(object? sender, EventArgs e)
        {
            if (_busy)
            {
                return;
            }

            _countdown.Stop();
            _challenge = null;
            _resendThrottleUntil = null;
            OtpEntry.Text = "";
            ShowScreen(Screen.Phone);
        }

        private async void OnVerifyClicked(object? sender, EventArgs e)
        {
            if (_busy || _apiClient == null || _challenge == null)
            {
                return;
            }

            string otp = OtpEntry.Text?.Trim() ?? "";
            if (otp.Length != _apiClient.Bootstrap?.Auth.OtpLength)
            {
                ShowError("กรุณากรอกรหัส OTP ให้ครบ");
                return;
            }

            PageRequestLease operation = _requests.Capture();
            SetBusy(true, "กำลังตรวจสอบรหัส...");
            ErrorLabel.IsVisible = false;
            try
            {
                ApiResult<AuthResultResponse> result = await _apiClient.VerifyOtpAsync(
                    _challenge.ChallengeId, otp, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    OtpEntry.Text = "";
                    if (result.ErrorCode == 9008)
                    {
                        await StartAsync();
                    }
                    else if (result.FailureKind == ApiFailureKind.Network ||
                        result.FailureKind == ApiFailureKind.Protocol)
                    {
                        ShowUnavailable(DescribeError(result));
                    }
                    else
                    {
                        ShowError(DescribeError(result));
                    }
                    return;
                }

                _countdown.Stop();
                if (result.Data.NextStep == "complete_profile" &&
                    !string.IsNullOrWhiteSpace(result.Data.RegistrationToken))
                {
                    _registrationToken = result.Data.RegistrationToken;
                    _registrationExpiresAt = result.Data.RegistrationExpiresAt;
                    TermsCheckbox.IsChecked = false;
                    ShowScreen(Screen.Registration);
                }
                else if (result.Data.NextStep == "ready" && result.Data.Member != null)
                {
                    if (_reauthOrderId != null && result.Data.Member.Id != _reauthMemberId)
                    {
                        _reauthOrderId = null;
                        _reauthMemberId = null;
                        ShowUnavailable("ยืนยันตัวตนไม่ตรงกับผู้ซื้อของรายการนี้ ไม่สามารถเปิดข้อมูล");
                        return;
                    }
                    _challenge = null;
                    _resendThrottleUntil = null;
                    ShowMember(result.Data.Member);
                    if (_reauthOrderId is Guid orderId)
                    {
                        _reauthOrderId = null;
                        _reauthMemberId = null;
                        await Navigation.PushAsync(new OrderDetailPage(_apiClient, orderId),
                            VisualTransition.UsePlatformSlide);
                    }
                    else
                    {
                        await LoadDashboardAsync();
                        await OpenPendingDealAsync();
                    }
                }
                else
                {
                    ShowUnavailable("ระบบส่งสถานะการเข้าสู่ระบบไม่ถูกต้อง กรุณาลองอีกครั้ง");
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    SetBusy(false);
                }
            }
        }

        private async void OnRegisterClicked(object? sender, EventArgs e)
        {
            if (_busy || _apiClient == null || _registrationToken == null)
            {
                return;
            }

            if (!TermsCheckbox.IsChecked)
            {
                ShowError("กรุณาอ่านและยอมรับข้อกำหนดก่อนสมัคร");
                return;
            }

            string name = DisplayNameEntry.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowError("กรุณากรอกชื่อที่แสดง");
                return;
            }

            PageRequestLease operation = _requests.Capture();
            SetBusy(true, "กำลังสร้างบัญชี...");
            ErrorLabel.IsVisible = false;
            try
            {
                ApiResult<MemberResponse> result = await _apiClient.RegisterAsync(
                    _registrationToken, name, true, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    if (result.ErrorCode == 9008)
                    {
                        await StartAsync();
                    }
                    else if (result.FailureKind == ApiFailureKind.Network ||
                        result.FailureKind == ApiFailureKind.Protocol)
                    {
                        ShowUnavailable(DescribeError(result));
                    }
                    else
                    {
                        ShowError(DescribeError(result));
                    }
                    return;
                }

                _registrationToken = null;
                _registrationExpiresAt = null;
                _member = result.Data;
                AccountView.Present(result.Data);
                SuccessNameLabel.Text = result.Data.DisplayName;
                SuccessPhoneLabel.Text = result.Data.PhoneE164;
                ShowScreen(Screen.Success);
            }

            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    SetBusy(false);
                }
            }
        }

        private async void OnStartUsingClicked(object? sender, EventArgs e)
        {
            if (_busy || _member == null)
            {
                return;
            }

            ShowMember(_member);
            if (_activeMode != null)
            {
                await LoadDashboardAsync();
            }
            await OpenPendingDealAsync();
        }

        private void ShowMember(MemberResponse member)
        {
            bool memberChanged = _member?.Id != member.Id;
            _member = member;
            _previewOrderId = null;
            if (memberChanged)
            {
                ResetSellerBalance();
                ResetBuyerDashboard();
                SetHomeSalesState(HomeSalesState.Loading);
            }
#if DEBUG
            SellerDemoBadge.IsVisible = member.DisplayName.StartsWith(
                "[DEV TEST]", StringComparison.Ordinal);
#endif
            AccountView.Present(member);
            PageHeader.SetBuyerNotifications(0);
            ShowScreen(_activeMode == null ? Screen.ModeChoice : Screen.Home);
            WelcomeLabel.Text = $"สวัสดี {member.DisplayName}";
            MemberPhoneLabel.Text = $"เบอร์สมาชิก {member.PhoneE164}";
            if (member.SellerReadiness.CanAcceptPayment)
            {
                SellerStatusLabel.Text = "ข้อมูลผู้ขาย: พร้อมรับชำระตามระบบ";
            }
            else
            {
                SellerStatusLabel.Text = $"ข้อมูลผู้ขาย: ยังไม่พร้อมรับชำระ (สถานะ {member.SellerStatus})";
            }
            DashboardPanel.IsVisible = false;
            DashboardMessage.Text = "";
        }

        private void ResetSellerBalance()
        {
            _sellerBalanceLoad.Reset();
            BalanceAmountLabel.Text = "—";
            BalanceAmountLabel.IsVisible = true;
            BalanceAmountLoading.IsVisible = false;
            BalanceAmountLoading.IsRunning = false;
            BalanceCountLabel.Text = "";
        }

        private void ResetBuyerDashboard()
        {
            _buyerCountsLoad.Reset();
            BuyerAwaitingLabel.Text = "—";
            BuyerInspectionLabel.Text = "—";
            BuyerIssueLabel.Text = "—";
            BuyerStatusGrid.IsVisible = false;
            BuyerHomeMessage.Text = "";
            BuyerLatestOrders.Children.Clear();
            BuyerEmptyOrders.IsVisible = false;
            DigitalReadyNotice.IsVisible = false;
            PageHeader.SetBuyerNotifications(0);
            SetBuyerCountsLoading(false);
        }

        private void SetBuyerCountsLoading(bool loading)
        {
            BuyerAwaitingLabel.IsVisible = _buyerCountsLoad.HasConfirmed;
            BuyerInspectionLabel.IsVisible = _buyerCountsLoad.HasConfirmed;
            BuyerIssueLabel.IsVisible = _buyerCountsLoad.HasConfirmed;
            BuyerAwaitingLoading.IsVisible = loading;
            BuyerInspectionLoading.IsVisible = loading;
            BuyerIssueLoading.IsVisible = loading;
            BuyerAwaitingLoading.IsRunning = loading;
            BuyerInspectionLoading.IsRunning = loading;
            BuyerIssueLoading.IsRunning = loading;
        }

        private void SetHomeSalesState(HomeSalesState state)
        {
            bool active = state == HomeSalesState.Active;
            SellingHeader.IsVisible = active;
            ProductPreviewCard.IsVisible = active;
            SellerChecklistPrompt.IsVisible = active;
            SecondaryHomeContent.IsVisible = false;
            EmptySellingCard.IsVisible = state == HomeSalesState.Empty;
            HomeSalesError.IsVisible = state == HomeSalesState.Unavailable;
        }

        private async Task LoadDashboardAsync()
        {
            if (_apiClient == null)
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            if (_activeMode == "buyer")
            {
                await LoadBuyerDashboardAsync(operation);
                return;
            }

            _previewOrderId = null;
            if (!_sellerBalanceLoad.HasConfirmed)
            {
                SetHomeSalesState(HomeSalesState.Loading);
            }
            _sellerBalanceLoad.Begin();
            BalanceAmountLabel.IsVisible = _sellerBalanceLoad.HasConfirmed;
            BalanceCountLabel.IsVisible = _sellerBalanceLoad.HasConfirmed;
            BalanceAmountLoading.IsVisible = true;
            BalanceAmountLoading.IsRunning = true;
            SetBusy(true);
            try
            {
                ApiResult<DashboardResponse> result = await _apiClient.GetDashboardAsync(operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    if (result.StatusCode == HttpStatusCode.Unauthorized && result.ErrorCode == 1010)
                    {
                        ApiResult<BootstrapResponse> bootstrap = await _apiClient.BootstrapAsync(operation.Token);
                        if (!_requests.IsCurrent(operation))
                        {
                            return;
                        }

                        if (bootstrap.IsSuccess)
                        {
                            RenderPolicies();
                            ShowScreen(Screen.Phone);
                        }
                        else
                        {
                            ShowUnavailable(DescribeError(bootstrap));
                        }
                        return;
                    }

                    DashboardPanel.IsVisible = false;
                    _sellerBalanceLoad.Complete(false);
                    BalanceAmountLabel.IsVisible = true;
                    if (!_sellerBalanceLoad.HasConfirmed)
                    {
                        BalanceCountLabel.Text = "ข้อมูลยอดยังไม่พร้อม";
                    }
                    BalanceCountLabel.IsVisible = true;
                    HomeSalesErrorLabel.Text = $"โหลดภาพรวมไม่สำเร็จ: {DescribeError(result)}";
                    SetHomeSalesState(HomeSalesState.Unavailable);
                    return;
                }

                DashboardResponse dashboard = result.Data;
                BalanceAmountLabel.Text = Money(dashboard.PendingAmountMinor);
                BalanceCountLabel.Text =
                    $"จาก {dashboard.PendingOrderCount} รายการขาย · ยังไม่จ่ายถึงบัญชีผู้ขาย";
                _sellerBalanceLoad.Complete(true);
                BalanceAmountLabel.IsVisible = true;
                BalanceCountLabel.IsVisible = true;
                BalanceAmountLoading.IsRunning = false;
                BalanceAmountLoading.IsVisible = false;
                PendingAmountLabel.Text = $"ยอดรอดำเนินการ: {Money(dashboard.PendingAmountMinor)}";
                HeldAmountLabel.Text = $"ยอดพักไว้เนื่องจากปัญหา: {Money(dashboard.HeldForIssueMinor)}";
                PayoutAmountLabel.Text = $"ยอดกำลังดำเนินการจ่าย: {Money(dashboard.PayoutProcessingMinor)}";
                OrdersCountLabel.Text = $"รายการที่รอดำเนินการ: {dashboard.PendingOrderCount} รายการ";
                LatestOrdersPanel.Children.Clear();
                foreach (OrderListItemResponse order in dashboard.LatestOrders)
                {
                    LatestOrdersPanel.Children.Add(new Label
                    {
                        Text = $"{order.Title} · {order.OrderNumber}\nสถานะ: {order.Status}",
                        FontSize = 15
                    });
                }

                EmptyOrdersLabel.IsVisible = dashboard.LatestOrders.Length == 0;
                DashboardPanel.IsVisible = true;
                DashboardMessage.Text = "ยอดเหล่านี้ไม่ใช่ยอดเงินที่ถอนใช้ได้หรือหลักฐานว่าจ่ายสำเร็จ";
                await LoadProductPreviewAsync(operation, dashboard.LatestOrders.FirstOrDefault());
            }

            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }

            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    if (_sellerBalanceLoad.IsLoading)
                    {
                        _sellerBalanceLoad.Complete(false);
                    }
                    BalanceAmountLoading.IsRunning = false;
                    BalanceAmountLoading.IsVisible = false;
                    BalanceAmountLabel.IsVisible = true;
                    SetBusy(false);
                }
            }
        }

        private async Task LoadBuyerDashboardAsync(PageRequestLease operation)
        {
            if (_apiClient == null)
            {
                return;
            }

            SetBusy(true);
            _buyerCountsLoad.Begin();
            BuyerStatusGrid.IsVisible = true;
            SetBuyerCountsLoading(true);
            BuyerHomeMessage.Text = "";
            BuyerRetryButton.IsVisible = false;
            try
            {
                ApiResult<BuyerDashboardResponse> result =
                    await _apiClient.GetBuyerDashboardAsync(operation.Token);
                if (!_requests.IsCurrent(operation) || _activeMode != "buyer")
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    BuyerHomeMessage.Text = $"โหลดรายการซื้อไม่สำเร็จ: {DescribeError(result)}";
                    BuyerRetryButton.IsVisible = true;
                    _buyerCountsLoad.Complete(false);
                    BuyerStatusGrid.IsVisible = _buyerCountsLoad.HasConfirmed;
                    return;
                }

                BuyerDashboardResponse dashboard = result.Data;
                BuyerAwaitingLabel.Text =
                    checked((long)dashboard.AwaitingShipmentCount + dashboard.ShippedCount)
                        .ToString(CultureInfo.InvariantCulture);
                BuyerInspectionLabel.Text =
                    dashboard.InspectionCount.ToString(CultureInfo.InvariantCulture);
                BuyerIssueLabel.Text =
                    dashboard.OpenIssueCount.ToString(CultureInfo.InvariantCulture);
                _buyerCountsLoad.Complete(true);
                SetBuyerCountsLoading(false);
                BuyerStatusGrid.IsVisible = true;
                PageHeader.SetBuyerNotifications(dashboard.DigitalReadyCount);
                DigitalReadyNotice.IsVisible = dashboard.DigitalReadyCount > 0;
                DigitalReadyTitle.Text =
                    $"สินค้าดิจิทัลพร้อมรับแล้ว · {dashboard.DigitalReadyCount} รายการ";
                BuyerEmptyOrders.IsVisible = dashboard.LatestOrders.Length == 0;
                BuyerLatestOrders.Children.Clear();
                foreach (OrderListItemResponse order in dashboard.LatestOrders.Take(1))
                {
                    if (!_requests.IsCurrent(operation))
                    {
                        return;
                    }

                    Border card = new Border
                    {
                        Stroke = (Color)Application.Current!.Resources["Outline"],
                        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                        {
                            CornerRadius = new CornerRadius(9)
                        },
                        BackgroundColor = Colors.White,
                        Padding = new Thickness(12)
                    };
                    Grid content = new Grid
                    {
                        HeightRequest = 62,
                        ColumnDefinitions =
                        {
                            new ColumnDefinition { Width = new GridLength(52) },
                            new ColumnDefinition { Width = GridLength.Star },
                            new ColumnDefinition { Width = GridLength.Auto }
                        },
                        ColumnSpacing = 11
                    };
                    VerticalStackLayout photo = new VerticalStackLayout
                    {
                        HeightRequest = 62,
                        WidthRequest = 52,
                        BackgroundColor = Color.FromArgb("#F3EFFB")
                    };
                    photo.Children.Add(new Image
                    {
                        Source = order.ProductType == "digital"
                            ? "icon_gamepad_buyer.png" : "icon_package_mode.png",
                        WidthRequest = 27,
                        HeightRequest = 27,
                        HorizontalOptions = LayoutOptions.Center,
                        VerticalOptions = LayoutOptions.Center
                    });
                    content.Add(photo, 0, 0);
                    VerticalStackLayout details = new VerticalStackLayout
                    {
                        Spacing = 2,
                        VerticalOptions = LayoutOptions.Center
                    };
                    details.Children.Add(new Label
                    {
                        Text = order.Title,
                        FontSize = 13,
                        FontAttributes = FontAttributes.Bold,
                        MaxLines = 1,
                        LineBreakMode = LineBreakMode.TailTruncation
                    });
                    HorizontalStackLayout metadata = new HorizontalStackLayout
                    {
                        Spacing = 6
                    };
                    metadata.Children.Add(new Label
                    {
                        Text = order.OrderNumber,
                        FontSize = 11,
                        TextColor = (Color)Application.Current.Resources["Muted"]
                    });
                    if (order.Title.StartsWith("[DEV TEST]", StringComparison.Ordinal))
                    {
                        metadata.Children.Add(new Label
                        {
                            Text = "ตัวอย่าง",
                            FontSize = 10,
                            TextColor = Color.FromArgb("#71627F"),
                            BackgroundColor = Color.FromArgb("#F4F1F8"),
                            Padding = new Thickness(4, 1)
                        });
                    }

                    details.Children.Add(metadata);
                    details.Children.Add(new Label
                    {
                        Text = VisualOrderState.ListStatusTitle(order),
                        FontSize = 11,
                        TextColor = (Color)Application.Current.Resources["Primary"]
                    });
                    content.Add(details, 1, 0);
                    Grid trailing = new Grid
                    {
                        RowDefinitions =
                        {
                            new RowDefinition { Height = GridLength.Star },
                            new RowDefinition { Height = GridLength.Auto }
                        }
                    };
                    trailing.Add(new Label
                    {
                        Text = FlowUi.Baht(order.BuyerTotalMinor),
                        FontSize = 12,
                        FontAttributes = FontAttributes.Bold,
                        VerticalOptions = LayoutOptions.Start
                    }, 0, 0);
                    trailing.Add(new Image
                    {
                        Source = "icon_chevron.png",
                        WidthRequest = 16,
                        HeightRequest = 16,
                        HorizontalOptions = LayoutOptions.End
                    }, 0, 1);
                    content.Add(trailing, 2, 0);
                    card.Content = content;
                    TapGestureRecognizer tap = new TapGestureRecognizer();
                    tap.Tapped += async (sender, args) =>
                    {
                        if (_apiClient != null)
                        {
                            await Navigation.PushAsync(new OrderDetailPage(_apiClient, order.Id),
                                VisualTransition.UsePlatformSlide);
                        }
                    };
                    card.GestureRecognizers.Add(tap);
                    BuyerLatestOrders.Children.Add(card);
                    if (order.ProductType != "digital" &&
                        !string.IsNullOrEmpty(order.CoverPhotoUrl))
                    {
                        photo.Children.Clear();
                        await FlowUi.AddPhotoAsync(photo, _apiClient, order.CoverPhotoUrl,
                            operation.Token);
                        if (!_requests.IsCurrent(operation))
                        {
                            return;
                        }
                        if (photo.Children.LastOrDefault() is Image image)
                        {
                            image.HeightRequest = 62;
                            image.Aspect = Aspect.AspectFill;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    BuyerHomeMessage.Text = "โหลดรายการซื้อไม่ได้ กรุณาลองอีกครั้ง";
                    BuyerRetryButton.IsVisible = true;
                    BuyerStatusGrid.IsVisible = _buyerCountsLoad.HasConfirmed;
                }
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    if (_buyerCountsLoad.IsLoading)
                    {
                        _buyerCountsLoad.Complete(false);
                    }
                    SetBuyerCountsLoading(false);
                    SetBusy(false);
                }
            }
        }

        private async void OnDigitalReadyClicked(object? sender, EventArgs e)
        {
            if (!_busy && _apiClient != null && _activeMode == "buyer")
            {
                await Navigation.PushAsync(new NotificationsPage(_apiClient, _activeMode),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private async Task LoadProductPreviewAsync(
            PageRequestLease operation, OrderListItemResponse? order)
        {
            if (_apiClient == null)
            {
                return;
            }

            ApiResult<ProductListResponse> result = await _apiClient.GetProductsAsync(
                "active", 1, null, operation.Token);
            if (!_requests.IsCurrent(operation))
            {
                return;
            }

            HomeSalesState salesState = HomeSalesPresentation.ForProducts(
                result.IsSuccess, result.Data);
            if (salesState == HomeSalesState.Unavailable)
            {
                ProductPreviewImage.IsVisible = false;
                ProductPreviewStatus.IsVisible = false;
                HomeSalesErrorLabel.Text = $"โหลดสินค้าไม่สำเร็จ: {DescribeError(result)}";
                SetHomeSalesState(salesState);
                return;
            }

            if (salesState == HomeSalesState.Empty)
            {
                ProductPreviewImage.Source = null;
                ProductPreviewImage.IsVisible = false;
                ProductPreviewStatus.IsVisible = false;
                SetHomeSalesState(salesState);
                return;
            }

            if (result.Data == null)
            {
                throw new InvalidOperationException("The product list is missing from a successful response.");
            }

            ProductListItemResponse product = result.Data.Items[0];
            _previewOrderId = order?.Id;
            ProductPreviewTitle.Text = order?.Title ?? product.Title ?? "ยังไม่มีชื่อสินค้า";
            ProductPreviewNumber.Text = order?.OrderNumber ?? "";
            ProductPreviewNumber.IsVisible = order != null;
            if (order != null)
            {
                ProductPreviewPrice.Text = Money(order.ItemPriceMinor);
                ProductPreviewStatusLabel.Text = VisualOrderState.ListStatusTitle(order);
            }
            else
            {
                ProductPreviewPrice.Text = product.ItemPriceMinor.HasValue
                    ? Money(product.ItemPriceMinor.Value) : "";
                ProductPreviewStatusLabel.Text = "กำลังขาย";
            }

            SetHomeSalesState(salesState);
            ProductPreviewEmpty.IsVisible = true;
            ProductPreviewEmpty.Text = "ไม่มีรูปสินค้า";
            PreviewRetryButton.IsVisible = false;
            ProductPreviewImage.IsVisible = false;
            ProductPreviewImage.Source = null;
            DigitalPreviewIcon.IsVisible = order?.ProductType == "digital";
            ProductPreviewStatus.IsVisible = true;
            if (DigitalPreviewIcon.IsVisible)
            {
                ProductPreviewEmpty.IsVisible = false;
                return;
            }

            string? coverPhotoUrl;
            if (order != null)
            {
                coverPhotoUrl = order.CoverPhotoUrl;
            }
            else
            {
                coverPhotoUrl = product.CoverPhotoUrl;
            }

            if (string.IsNullOrEmpty(coverPhotoUrl))
            {
                return;
            }

            ApiResult<PhotoBytesResponse> photo = await _apiClient.GetPhotoAsync(
                coverPhotoUrl, operation.Token);
            if (!_requests.IsCurrent(operation))
            {
                return;
            }

            if (!photo.IsSuccess || photo.Data == null)
            {
                ProductPreviewEmpty.Text = "โหลดรูปสินค้าไม่สำเร็จ";
                PreviewRetryButton.IsVisible = true;
                return;
            }

            byte[] bytes = photo.Data.Bytes;
            ProductPreviewImage.Source = ImageSource.FromStream(() =>
            {
                return new MemoryStream(bytes, false);
            });
            ProductPreviewImage.IsVisible = true;
            ProductPreviewEmpty.IsVisible = false;
        }

        private async void OnSellerPreviewTapped(object? sender, TappedEventArgs e)
        {
            if (_busy || _apiClient == null || PreviewRetryButton.IsVisible)
            {
                return;
            }

            if (_previewOrderId.HasValue)
            {
                await Navigation.PushAsync(
                    new OrderDetailPage(_apiClient, _previewOrderId.Value),
                    VisualTransition.UsePlatformSlide);
            }
            else
            {
                await Navigation.PushAsync(new ProductsPage(_apiClient),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private static string Money(long satang)
        {
            return $"฿{(satang / 100m).ToString("N2", CultureInfo.GetCultureInfo("th-TH"))}";
        }

        private async void OnRefreshClicked(object? sender, EventArgs e)
        {
            if (!_busy)
            {
                await LoadDashboardAsync();
            }
        }

        private async void OnProductsClicked(object? sender, EventArgs e)
        {
            if (!_busy && _activeScreen == Screen.Home && _apiClient != null)
            {
                await Navigation.PushAsync(new ProductsPage(_apiClient),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private void OnProductsTapped(object? sender, TappedEventArgs e)
        {
            NativeMotion.Tap(CreateShortcutTile);
            OnTabRequested(sender, MainTab.Create);
        }

        private async void OnSellerOrdersTapped(object? sender, TappedEventArgs e)
        {
            if (!_busy && _activeScreen == Screen.Home && _apiClient != null)
            {
                NativeMotion.Tap(OrdersShortcutTile);
                await Navigation.PushAsync(new OrdersPage(_apiClient, sellerFirst: true),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private void OnAccountTapped(object? sender, TappedEventArgs e)
        {
            NativeMotion.Tap(BankShortcutTile);
            OnAccountClicked(sender, e);
        }

        private async void OnOrdersClicked(object? sender, EventArgs e)
        {
            if (!_busy && _activeScreen == Screen.Home && _apiClient != null)
            {
                await Navigation.PushAsync(new OrdersPage(_apiClient),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private async void OnLogoutClicked(object? sender, EventArgs e)
        {
            if (_busy || _apiClient == null)
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            SetBusy(true, "กำลังออกจากระบบ...");
            try
            {
                ApiResult<EmptyResponse> result = await _apiClient.LogoutAsync(operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (result.IsSuccess)
                {
                    _member = null;
                    ResetSellerBalance();
                    ResetBuyerDashboard();
                    _previewOrderId = null;
                    _activeMode = null;
                    _registrationToken = null;
                    _registrationExpiresAt = null;
                    _challenge = null;
                    _resendThrottleUntil = null;
                    _countdown.Stop();
                    PhoneEntry.Text = "";
                    RenderPolicies();
                    ShowScreen(Screen.ModeChoice);
                }
                else
                {
                    await StartAsync();
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    SetBusy(false);
                }
            }
        }

        private static string DescribeError<T>(ApiResult<T> result) where T : class
        {
            if (result.FailureKind == ApiFailureKind.Network)
            {
                return "เครือข่ายไม่พร้อมหรือใบรับรอง HTTPS ไม่ตรงกับใบรับรองที่กำหนด กรุณาตรวจสอบ API และ adb reverse";
            }
            if (result.FailureKind == ApiFailureKind.Protocol)
            {
                return "ระบบส่งข้อมูลไม่ตรงกับที่แอปรองรับ กรุณาลองใหม่ภายหลัง";
            }

            string text;
            switch (result.ErrorCode)
            {
                case 1001:
                    text = "รหัส OTP ไม่ถูกต้อง กรุณาลองใหม่";
                    break;
                case 1002:
                    text = "รหัส OTP หมดอายุ กรุณาขอรหัสใหม่";
                    break;
                case 1003:
                    text = "ลองรหัสครบจำนวนแล้ว กรุณาขอรหัสใหม่ภายหลัง";
                    break;
                case 1004:
                    text = "ยังส่งรหัสใหม่ไม่ได้";
                    break;
                case 1005:
                    text = "เบอร์โทรศัพท์ไม่ถูกต้อง";
                    break;
                case 1006:
                    text = "การสมัครหมดอายุ กรุณายืนยันเบอร์ใหม่";
                    break;
                case 1007:
                    text = "กรุณายอมรับข้อกำหนด";
                    break;
                case 1008:
                    text = "ข้อกำหนดมีการเปลี่ยนแปลง กรุณาเริ่มใหม่";
                    break;
                case 1009:
                    text = "ชื่อที่แสดงไม่ถูกต้อง";
                    break;
                case 1010:
                    text = "เซสชันหมดอายุ กรุณาเข้าสู่ระบบใหม่";
                    break;
                case 1011:
                    text = "บัญชีนี้ไม่พร้อมใช้งาน";
                    break;
                case 1012:
                case 9007:
                    text = "มีการขอรหัสบ่อยเกินไป กรุณารอสักครู่";
                    break;
                case 9000:
                    text = "ระบบขัดข้องชั่วคราว กรุณาลองใหม่";
                    break;
                case 9008:
                    text = "การยืนยันความปลอดภัยหมดอายุ กรุณาลองเชื่อมต่อใหม่";
                    break;
                default:
                    text = $"ไม่สามารถดำเนินการได้ (รหัส {result.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "ไม่ทราบ"})";
                    break;
            }

            if (result.RetryAfter.HasValue)
            {
                text += $" · ลองใหม่ใน {Math.Ceiling(result.RetryAfter.Value.TotalSeconds)} วินาที";
            }

            return text;
        }
    }
}
