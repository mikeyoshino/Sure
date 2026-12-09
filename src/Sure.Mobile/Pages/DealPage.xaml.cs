using Sure.Mobile.Core;

namespace Sure.Mobile.Pages
{
    public partial class DealPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private readonly DealSelectionState _selection = new DealSelectionState();
        private readonly VisualTransition _detailTransition = new VisualTransition();
        private PhotoResponse[] _photos = [];
        private ImageSource?[] _photoSources = [];
        private readonly List<Border> _thumbnailBorders = [];
        private bool _busy;

        public DealPage(SureApiClient client, string? shareLink = null)
        {
            _client = client;
            InitializeComponent();
#if DEBUG
            DevBanner.IsVisible = true;
#endif
            TokenEntry.Text = shareLink;
            LookupPanel.IsVisible = string.IsNullOrWhiteSpace(shareLink);
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            _requests.Activate();
            _busy = false;
            if (!string.IsNullOrWhiteSpace(TokenEntry.Text))
            {
                await LoadAsync();
            }
        }

        protected override void OnDisappearing()
        {
            _requests.Deactivate();
            _busy = false;
            Loading.IsVisible = false;
            Loading.IsRunning = false;
            base.OnDisappearing();
        }

        private async void OnLoadClicked(object? sender, EventArgs e)
        {
            await LoadAsync();
        }

        private void OnTokenChanged(object? sender, TextChangedEventArgs e)
        {
            ClearSelection();
            Message.Text = "";
        }

        private long ClearSelection()
        {
            long version = _selection.Invalidate();
            DealCard.IsVisible = false;
            StickyTotal.IsVisible = false;
            HeaderTitle.Text = "ลิงก์ซื้อขาย";
            Message.IsVisible = true;
            CheckoutNotice.IsVisible = false;
            ReadTermsButton.IsVisible = false;
            StickyCheckoutButton.IsVisible = false;
            _photos = [];
            _photoSources = [];
            _thumbnailBorders.Clear();
            return version;
        }

        private async Task LoadAsync()
        {
            if (_busy)
            {
                return;
            }
            long version = ClearSelection();
            string input = TokenEntry.Text?.Trim() ?? "";
            string token = input;
            if (Uri.TryCreate(input, UriKind.Absolute, out Uri? link))
            {
                if (link.Scheme != Uri.UriSchemeHttps ||
                    link.UserInfo.Length != 0 || link.Query.Length != 0 ||
                    link.Fragment.Length != 0 || !link.AbsolutePath.StartsWith("/deals/", StringComparison.Ordinal))
                {
                    Message.Text = "ลิงก์สินค้าไม่ถูกต้อง";
                    return;
                }
                token = Uri.UnescapeDataString(link.AbsolutePath["/deals/".Length..]);
            }
            if (token.Length < 1 || token.Length > 256 || token.Contains('/') ||
                token.Contains('\\') || token.Contains('?') || token.Contains('#') ||
                token.Any(char.IsWhiteSpace))
            {
                Message.Text = "กรุณาวาง shareToken หรือลิงก์สินค้าที่ถูกต้อง";
                return;
            }

            PageRequestLease operation = _requests.Capture();
            _busy = true;
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = "";
            try
            {
                ApiResult<DealResponse> result = await _client.GetDealAsync(token, operation.Token);
                if (!_requests.IsCurrent(operation) || !_selection.IsCurrent(version))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = FlowUi.Error(result);
                    return;
                }

                DealResponse deal = result.Data;
                bool digital = deal.Product.ProductType == "digital";
                if (!_selection.TrySelect(version, token, deal))
                {
                    return;
                }
                TitleLabel.Text = deal.Product.Title;
                DetailsTitleLabel.Text = deal.Product.Title;
                PriceLabel.Text = FlowUi.Baht(deal.Amounts.ItemPriceMinor);
                DetailsPriceLabel.Text = PriceLabel.Text;
                SellerLabel.Text = $"ผู้ขาย {deal.Product.Seller.DisplayName} · สถานะยืนยัน: {deal.Product.Seller.VerificationStatus}";
                ConditionLabel.Text = digital
                    ? $"ประเภท: {deal.Product.DigitalDetails?.GameName ?? "สินค้าดิจิทัล"} · " +
                      $"{deal.Product.DigitalDetails?.DigitalCategory}"
                    : $"สภาพสินค้า: {ConditionText(deal.Product.Condition)}";
                DetailsCondition.Text = ConditionLabel.Text;
                DescriptionLabel.Text = deal.Product.Description;
                DefectsLabel.Text = digital
                    ? (deal.Product.HasDefects
                        ? $"ข้อจำกัด: {deal.Product.DefectsDescription}" : "")
                    : (deal.Product.HasDefects
                        ? $"ตำหนิ: {deal.Product.DefectsDescription ?? "ไม่มีคำอธิบาย"}" : "ไม่มีตำหนิที่แจ้ง");
                DetailsDefects.Text = DefectsLabel.Text;
                AmountsLabel.Text = $"ราคาสินค้า {FlowUi.Baht(deal.Amounts.ItemPriceMinor)}\n" +
                    (digital ? "" : $"ค่าจัดส่ง {FlowUi.Baht(deal.Amounts.ShippingFeeMinor)}\n") +
                    $"ค่าบริการผู้ซื้อ {FlowUi.Baht(deal.Amounts.BuyerFeeMinor)}\n" +
                    $"รวม {FlowUi.Baht(deal.Amounts.BuyerTotalMinor)} (THB)";
                SummaryFees.Text = digital
                    ? $"ค่าบริการผู้ซื้อ {FlowUi.Baht(deal.Amounts.BuyerFeeMinor)}"
                    : $"ค่าจัดส่ง {FlowUi.Baht(deal.Amounts.ShippingFeeMinor)} · " +
                      $"ค่าบริการผู้ซื้อ {FlowUi.Baht(deal.Amounts.BuyerFeeMinor)}";
                TermsLabel.Text = $"ตรวจรับ {deal.InspectionHours} ชั่วโมง · ข้อตกลง {deal.DealTerms.Version}";
                DetailsTerms.Text = TermsLabel.Text;
                CheckoutLabel.Text = !deal.CanCheckout || deal.Quote == null
                    ? $"ยังไม่สามารถสั่งซื้อได้ (รหัส {deal.CheckoutBlockCode?.ToString() ?? "ไม่พร้อม"})"
                    : $"ใบเสนอราคาจากระบบใช้ได้ถึง {FlowUi.ThaiTime(deal.Quote.ExpiresAt)}";
                StickyTotalLabel.Text = FlowUi.Baht(deal.Amounts.BuyerTotalMinor);
                StickyCheckoutButton.IsEnabled = _selection.CanCheckout;
                StickyCheckoutButton.BackgroundColor = _selection.CanCheckout
                    ? (Color)Application.Current!.Resources["Primary"] : Color.FromArgb("#E9E7F2");
                StickyCheckoutButton.TextColor = _selection.CanCheckout
                    ? Colors.White : Color.FromArgb("#827F94");
                StickyCheckoutButton.IsVisible = true;
                CheckoutNotice.IsVisible = !_selection.CanCheckout;
                StickyBlockLabel.Text = _selection.CanCheckout ? ""
                    : $"ยังชำระเงินไม่ได้ · รหัส {deal.CheckoutBlockCode?.ToString() ?? "ไม่พร้อม"}";
                NoticeLabel.Text = deal.CheckoutBlockCode == 5002
                    ? "ระบบรับชำระเงินยังไม่เชื่อมต่อ · ดูข้อมูลได้ แต่ยังสั่งซื้อไม่ได้ (5002)"
                    : $"ยังไม่สามารถสั่งซื้อได้ (รหัส {deal.CheckoutBlockCode?.ToString() ?? "ไม่พร้อม"})";
                Photos.Children.Clear();
                DetailsThumbnails.Children.Clear();
                _photos = deal.Product.Photos.OrderBy(photo => photo.SortOrder).ToArray();
                _photoSources = new ImageSource?[_photos.Length];
                PhotoCountLabel.Text = $"{_photos.Length} รูป";
                PhotoCountLabel.IsVisible = !digital;
                DigitalVisual.IsVisible = digital;
                DetailsPhotoPanel.IsVisible = !digital;
                DetailsPhotoThumbnails.IsVisible = !digital;
                DetailsPhotoCaption.IsVisible = !digital;
                DetailsDefectBadge.IsVisible = !digital;
                VerticalStackLayout staging = new VerticalStackLayout();
                for (int index = 0; index < _photos.Length; index++)
                {
                    staging.Children.Clear();
                    await FlowUi.AddPhotoAsync(staging, _client, _photos[index].Url, operation.Token);
                    if (!_requests.IsCurrent(operation) || !_selection.IsCurrent(version))
                    {
                        return;
                    }
                    _photoSources[index] = (staging.Children.LastOrDefault() as Image)?.Source;
                }
                staging.Children.Clear();
                BuildPhotos();
                DealSummary.IsVisible = true;
                NativeMotion.Enter(DealSummary, _detailTransition);
                DealDetails.IsVisible = false;
                if (_selection.IsCurrent(version))
                {
                    DealCard.IsVisible = true;
                    ReadTermsButton.IsVisible = true;
                    LookupPanel.IsVisible = false;
                    StickyTotal.IsVisible = true;
                }
                Message.Text = "";
                Message.IsVisible = false;
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation) && _selection.IsCurrent(version))
                {
                    Message.Text = "โหลดลิงก์ไม่สำเร็จ กรุณาลองอีกครั้ง";
                }
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    _busy = false;
                    Loading.IsRunning = false;
                    Loading.IsVisible = false;
                }
            }
        }

        private void BuildPhotos()
        {
            Photos.IsVisible = _photos.Length > 0;
            _thumbnailBorders.Clear();
            for (int index = 0; index < _photos.Length; index++)
            {
                ImageSource? source = _photoSources[index];
                if (index < 3)
                {
                    View visual;
                    if (source == null)
                    {
                        visual = new Label
                        {
                            Text = "ไม่สามารถแสดงรูปนี้ได้",
                            TextColor = (Color)Application.Current!.Resources["Error"]
                        };
                    }
                    else
                    {
                        visual = new Image
                        {
                            Source = source,
                            Aspect = Aspect.AspectFill,
                            HeightRequest = index == 0 || _photos.Length == 2 ? 238 : 117
                        };
                    }
                    Photos.Children.Add(visual);
                    if (index == 0)
                    {
                        Grid.SetRowSpan(visual, 2);
                        if (_photos.Length == 1)
                        {
                            Grid.SetColumnSpan(visual, 2);
                        }
                    }
                    else
                    {
                        Grid.SetColumn(visual, 1);
                        if (_photos.Length == 2)
                        {
                            Grid.SetRowSpan(visual, 2);
                        }
                        else
                        {
                            Grid.SetRow(visual, index - 1);
                        }
                    }
                }
                Border thumbnail = new Border
                {
                    HeightRequest = 56,
                    WidthRequest = 56,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                    {
                        CornerRadius = new CornerRadius(7)
                    },
                    StrokeThickness = 2,
                    Padding = 2,
                    Content = source == null
                        ? new Label { Text = "รูปไม่พร้อม", FontSize = 11 }
                        : new Image { Source = source, Aspect = Aspect.AspectFill }
                };
                int photoIndex = index;
                TapGestureRecognizer tap = new TapGestureRecognizer();
                tap.Tapped += (sender, args) =>
                {
                    SelectPhoto(photoIndex);
                };
                thumbnail.GestureRecognizers.Add(tap);
                DetailsThumbnails.Children.Add(thumbnail);
                _thumbnailBorders.Add(thumbnail);
            }
            SelectPhoto(0);
        }

        private void SelectPhoto(int index)
        {
            if (index < 0 || index >= _photos.Length)
            {
                return;
            }
            DetailsImage.Source = _photoSources[index];
            DetailsImage.IsVisible = _photoSources[index] != null;
            DetailsPhotoError.IsVisible = _photoSources[index] == null;
            DetailsPhotoCaption.Text = _photos[index].Caption ?? "";
            DetailsPhotoNumber.Text = $"{index + 1} / {_photos.Length}";
            DetailsDefectBadge.IsVisible = _photos[index].IsDefect;
            for (int photoIndex = 0; photoIndex < _thumbnailBorders.Count; photoIndex++)
            {
                _thumbnailBorders[photoIndex].Stroke = (Color)Application.Current!.Resources[
                    photoIndex == index ? "Primary" : "Outline"];
            }
        }

        private async void OnDetailsClicked(object? sender, EventArgs e)
        {
            DealSummary.IsVisible = false;
            DealDetails.IsVisible = true;
            NativeMotion.Enter(DealDetails, _detailTransition);
            HeaderTitle.Text = "รายละเอียดสินค้า";
            await DealScroll.ScrollToAsync(0, 0, false);
        }

        private async void OnSummaryClicked(object? sender, EventArgs e)
        {
            DealDetails.IsVisible = false;
            DealSummary.IsVisible = true;
            NativeMotion.Enter(DealSummary, _detailTransition);
            HeaderTitle.Text = "ลิงก์ซื้อขาย";
            await DealScroll.ScrollToAsync(0, 0, false);
        }

        private void OnHeaderBackTapped(object? sender, TappedEventArgs e)
        {
            OnBackClicked(sender, e);
        }

        private async void OnReadTermsClicked(object? sender, EventArgs e)
        {
            if (_selection.Deal?.DealTerms is PolicyDocument dealTerms)
            {
                await Navigation.PushAsync(new DealTermsPage(_client, dealTerms),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private async void OnCheckoutClicked(object? sender, EventArgs e)
        {
            if (_selection.CanCheckout && _selection.ShareToken is string token)
            {
                await Navigation.PushAsync(new CheckoutPage(_client, token),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            if (DealDetails.IsVisible)
            {
                OnSummaryClicked(sender, e);
                return;
            }
            await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
        }

        private void OnChangeLinkClicked(object? sender, EventArgs e)
        {
            ClearSelection();
            TokenEntry.Text = "";
            LookupPanel.IsVisible = true;
        }

        private static string ConditionText(string? condition)
        {
            switch (condition)
            {
                case "like_new":
                    return "เหมือนใหม่";
                case "good":
                    return "สภาพดี";
                case "fair":
                    return "พอใช้";
                default:
                    return "ยังไม่ระบุ";
            }
        }
    }
}
