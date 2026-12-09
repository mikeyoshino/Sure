using Sure.Mobile.Core;

namespace Sure.Mobile.Pages
{
    public partial class CheckoutPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly string _shareToken;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private DealResponse? _deal;
        private bool _busy;
        private bool _submissionUncertain;

        public CheckoutPage(SureApiClient client, string shareToken)
        {
            _client = client;
            _shareToken = shareToken;
            InitializeComponent();
#if DEBUG
            DevBanner.IsVisible = true;
#endif
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            _requests.Activate();
            CreateButton.IsEnabled = true;
            if (_submissionUncertain)
            {
                CheckoutForm.IsVisible = false;
                return;
            }
            if (_deal == null)
            {
                await LoadAsync();
            }
        }

        protected override void OnDisappearing()
        {
            if (_submissionUncertain && _deal != null)
            {
                MarkSubmissionUncertain();
            }
            _requests.Deactivate();
            Loading.IsRunning = false;
            Loading.IsVisible = false;
            _busy = false;
            base.OnDisappearing();
        }

        private async Task LoadAsync()
        {
            if (_busy)
            {
                return;
            }
            PageRequestLease operation = _requests.Capture();
            _busy = true;
            CheckoutForm.IsVisible = false;
            _deal = null;
            SubmitError.IsVisible = false;
            ReloadButton.IsVisible = false;
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = "";
            try
            {
                ApiResult<DealResponse> result = await _client.GetDealAsync(_shareToken, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = FlowUi.Error(result);
                    ReloadButton.IsVisible = true;
                    return;
                }
                DealResponse deal = result.Data;
                if (!CheckoutSubmission.CanAttempt(deal))
                {
                    Message.Text = deal.CheckoutBlockCode == 5002
                        ? "ระบบรับชำระยังไม่เชื่อมต่อ — ยังสร้างคำสั่งซื้อไม่ได้"
                        : $"ยังไม่สามารถสั่งซื้อได้ (รหัส {deal.CheckoutBlockCode?.ToString() ?? "ไม่พร้อม"})";
                    ReloadButton.IsVisible = true;
                    return;
                }

                _deal = deal;
                bool digital = deal.Product.ProductType == "digital";
                ProductLabel.Text = deal.Product.Title;
                DigitalProductIcon.IsVisible = digital;
                DigitalDeliveryPanel.IsVisible = digital;
                DigitalGameLabel.Text = deal.Product.DigitalDetails?.GameName ?? "สินค้าดิจิทัล";
                ProductDetailsLabel.Text = digital
                    ? $"ผู้ขาย {deal.Product.Seller.DisplayName}\n" +
                      $"{deal.Product.DigitalDetails?.GameName ?? "สินค้าดิจิทัล"} · " +
                      $"{deal.Product.DigitalDetails?.DigitalCategory}"
                    : $"ผู้ขาย {deal.Product.Seller.DisplayName}\nสภาพ {ConditionText(deal.Product.Condition)}";
                DefectHeading.Text = digital ? "ข้อจำกัดที่แจ้ง" : "ตำหนิที่แจ้ง";
                DefectsLabel.Text = digital
                    ? (deal.Product.HasDefects ? deal.Product.DefectsDescription : "ไม่มีข้อจำกัดเพิ่มเติมที่ผู้ขายแจ้ง")
                    : (deal.Product.HasDefects ? deal.Product.DefectsDescription : "ผู้ขายระบุว่าไม่พบตำหนิ");
                ItemPriceLabel.Text = FlowUi.Baht(deal.Amounts.ItemPriceMinor);
                ShippingRow.IsVisible = !digital;
                ShippingFeeLabel.Text = FlowUi.Baht(deal.Amounts.ShippingFeeMinor);
                BuyerFeeLabel.Text = FlowUi.Baht(deal.Amounts.BuyerFeeMinor);
                BuyerTotalLabel.Text = FlowUi.Baht(deal.Amounts.BuyerTotalMinor);
                InspectionLabel.Text = $"ตรวจรับ {deal.InspectionHours} ชั่วโมง";
                InspectionStartLabel.Text = digital
                    ? "เริ่มเมื่อลูกค้าเปิดดูข้อมูลส่งมอบครั้งแรก"
                    : "เริ่มเมื่อขนส่งยืนยันว่าส่งถึง";
                QuoteExpiresLabel.Text = $"ข้อตกลง {deal.DealTerms.Version} · ใบเสนอราคาหมดอายุ {FlowUi.ThaiTime(deal.Quote!.ExpiresAt)}";
                Photos.Children.Clear();
                RecipientFields.IsVisible = !digital;
                PhysicalPhoto.IsVisible = !digital;
                PhotoResponse? cover = digital
                    ? null : deal.Product.Photos.OrderBy(item => item.SortOrder).FirstOrDefault();
                if (cover != null)
                {
                    await FlowUi.AddPhotoAsync(Photos, _client, cover.Url, operation.Token);
                    if (!_requests.IsCurrent(operation))
                    {
                        return;
                    }
                    if (Photos.Children.LastOrDefault() is Image image)
                    {
                        image.HeightRequest = 86;
                        image.Aspect = Aspect.AspectFill;
                    }
                }
                PaymentMethods.Children.Clear();
                foreach (string method in deal.Quote!.AvailablePaymentMethods)
                {
                    PaymentMethods.Children.Add(new Border
                    {
                        Stroke = Color.FromArgb("#ECE7F5"),
                        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                        {
                            CornerRadius = new CornerRadius(8)
                        },
                        BackgroundColor = Colors.White,
                        Padding = new Thickness(12, 0),
                        MinimumHeightRequest = 52,
                        Content = new Label
                        {
                            Text = PaymentMethodText(method),
                            FontSize = 14,
                            VerticalOptions = LayoutOptions.Center,
                            TextColor = (Color)Application.Current!.Resources["Primary"]
                        }
                    });
                }
                CheckoutForm.IsVisible = true;
                ReloadButton.IsVisible = false;
                Message.Text = "";
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    Message.Text = "โหลดใบเสนอราคาไม่สำเร็จ กรุณาลองอีกครั้ง";
                    ReloadButton.IsVisible = true;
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

        private async void OnReloadClicked(object? sender, EventArgs e)
        {
            if (!_submissionUncertain)
            {
                await LoadAsync();
            }
        }

        private async void OnOrdersClicked(object? sender, EventArgs e)
        {
            await Navigation.PushAsync(new OrdersPage(_client),
                VisualTransition.UsePlatformSlide);
        }

        private void MarkSubmissionUncertain()
        {
            _submissionUncertain = true;
            _deal = null;
            CheckoutForm.IsVisible = false;
            ReloadButton.IsEnabled = false;
            ReloadButton.IsVisible = false;
            SubmitError.IsVisible = false;
            OrdersButton.IsVisible = true;
            Message.Text = "ผลการสั่งซื้อยังไม่ทราบแน่ชัด กรุณาดูรายการที่ซื้อก่อนส่งคำขอใหม่";
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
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

        private static string PaymentMethodText(string method)
        {
            switch (method)
            {
                case "promptpay":
                    return "PromptPay";
                case "card":
                    return "บัตรเครดิต / เดบิต";
                default:
                    return method;
            }
        }

        private async void OnTermsClicked(object? sender, EventArgs e)
        {
            if (_deal != null)
            {
                await Navigation.PushAsync(new DealTermsPage(_client, _deal.DealTerms),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private async void OnCreateClicked(object? sender, EventArgs e)
        {
            DealResponse? deal = _deal;
            if (_busy || deal == null || !CheckoutSubmission.CanAttempt(deal))
            {
                return;
            }
            string name = NameEntry.Text?.Trim() ?? "";
            string phone = PhoneEntry.Text?.Trim() ?? "";
            string address = AddressEntry.Text?.Trim() ?? "";
            bool digital = deal.Product.ProductType == "digital";
            if ((!digital && (name.Length < 1 ||
                name.Length > (_client.Bootstrap?.Limits.MaxRecipientNameLength ?? 120) ||
                phone.Length < 10 || address.Length < 10 ||
                address.Length > (_client.Bootstrap?.Limits.MaxRecipientAddressLength ?? 700))) ||
                !AcceptCheck.IsChecked)
            {
                Message.Text = digital
                    ? "กรุณายอมรับข้อตกลงก่อนดำเนินการ"
                    : "กรุณากรอกชื่อ เบอร์โทร ที่อยู่ และยอมรับข้อตกลง";
                SubmitError.Text = Message.Text;
                SubmitError.IsVisible = true;
                return;
            }
            SubmitError.IsVisible = false;
            PageRequestLease confirmation = _requests.Capture();
            bool confirmed = await DisplayAlertAsync("ยืนยันการสั่งซื้อ",
                "ยืนยันผู้รับ สินค้า ตำหนิ ยอดและเงื่อนไขตามใบเสนอราคาจากระบบ?", "ยืนยัน", "กลับ");
            if (!confirmed || !_requests.IsCurrent(confirmation) ||
                !ReferenceEquals(deal, _deal) || !CheckoutSubmission.CanAttempt(deal))
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            _busy = true;
            _submissionUncertain = true;
            CreateButton.IsEnabled = false;
            Message.Text = "กำลังสร้างคำสั่งซื้อ...";
            try
            {
                ApiResult<OrderResponse> result = await _client.CreateOrderAsync(deal,
                    digital ? null : new OrderRecipientRequest
                    {
                        Name = name,
                        PhoneNumber = phone,
                        Address = address
                    },
                    true, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (result.IsSuccess && result.Data != null)
                {
                    _deal = null;
                    CheckoutForm.IsVisible = false;
                    Message.Text = "สร้างคำสั่งซื้อแล้ว กรุณาดูรายการที่ซื้อ";
                    ReloadButton.IsEnabled = false;
                    OrdersButton.IsVisible = true;
                    await Navigation.PushAsync(new OrderDetailPage(_client, result.Data.Id),
                        VisualTransition.UsePlatformSlide);
                }
                else
                {
                    if (result.FailureKind == ApiFailureKind.Network)
                    {
                        MarkSubmissionUncertain();
                    }
                    else
                    {
                        _submissionUncertain = false;
                        Message.Text = FlowUi.Error(result);
                        SubmitError.Text = Message.Text;
                        SubmitError.IsVisible = true;
                        ReloadButton.IsVisible = true;
                    }
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
                MarkSubmissionUncertain();
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    MarkSubmissionUncertain();
                }
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    _busy = false;
                    CreateButton.IsEnabled = true;
                }
            }
        }
    }
}
