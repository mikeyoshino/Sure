using Sure.Mobile.Core;
using Sure.Mobile.Controls;

namespace Sure.Mobile.Pages
{
    public partial class OrderDetailPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly Guid _orderId;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private readonly PaymentAttemptState _paymentAttempt = new PaymentAttemptState();
        private readonly VisualTransition _overlayTransition = new VisualTransition();
        private OrderResponse? _order;
        private PolicyDocument? _terms;
        private PaymentNextActionResponse? _nextAction;
        private PhotoResponse[] _photos = [];
        private Guid? _revealOperationKey;
        private bool _revealOutcomeUncertain;
        private bool _busy;

        public OrderDetailPage(SureApiClient client, Guid orderId)
        {
            _client = client;
            _orderId = orderId;
            InitializeComponent();
            BottomNavigation.Select(MainTab.Orders);
            BottomNavigation.TabRequested += OnTabRequested;
#if DEBUG
            DevBanner.IsVisible = true;
#endif
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            SetLightStatusBar(true);
            _requests.Activate();
            await LoadAsync();
        }

        protected override void OnDisappearing()
        {
            ClearRevealedContent();
            _requests.Deactivate();
            _busy = false;
            SetLightStatusBar(false);
            Loading.IsRunning = false;
            Loading.IsVisible = false;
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
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = "";
            try
            {
                ApiResult<OrderResponse> result = await _client.GetOrderAsync(_orderId, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Detail.IsVisible = false;
                    ActionPanel.IsVisible = false;
                    Message.Text = FlowUi.Error(result);
                    return;
                }
                _paymentAttempt.ObserveFreshOrder(result.Data);
                _revealOutcomeUncertain = false;
                await RenderAsync(result.Data, operation.Token);
                if (_requests.IsCurrent(operation))
                {
                    Message.Text = "";
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    Message.Text = "โหลดสถานะไม่สำเร็จ กรุณาลองอีกครั้ง";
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

        private async Task RenderAsync(OrderResponse order, CancellationToken cancellationToken)
        {
            _order = order;
            BottomNavigation.SetMode(order.ViewerRole);
            BottomNavigation.IsVisible = true;
            _nextAction = null;
            NextActionButton.IsVisible = false;
            _terms = new PolicyDocument
            {
                Version = order.Agreement.TermsVersion,
                Url = order.Agreement.TermsUrl
            };
            VisualOrderState visual = VisualOrderState.ForOrder(order);
            OrderNumberLabel.Text = order.OrderNumber +
                (order.ViewerRole == "seller" ? " · ผู้ขาย" : " · ผู้ซื้อ");
            HeadingLabel.Text = visual.Heading;
            MoneyStatusLabel.Text = visual.MoneyStatus;
            ProductSnapshotResponse product = order.Agreement.Product;
            bool digital = order.ProductType == "digital";
            ProductTitle.Text = product.Title;
            ProductSubtitle.Text = digital ? "รายละเอียดที่ตกลง" : "สินค้าและตำหนิที่ตกลง";
            ProductLabel.Text = digital
                ? $"{product.DigitalDetails?.GameName ?? "สินค้าดิจิทัล"} · " +
                  $"{product.DigitalDetails?.DigitalCategory}\n{product.Description}\n" +
                  (product.HasDefects ? $"ข้อจำกัด: {product.DefectsDescription}\n" : "") +
                  $"ผู้ขาย {product.Seller.DisplayName}"
                : $"สภาพ {product.Condition}\n{product.Description}\n" +
                  (product.HasDefects ? $"ตำหนิ: {product.DefectsDescription}" : "ไม่มีตำหนิที่แจ้ง") +
                  $"\nผู้ขาย {product.Seller.DisplayName}";
            AmountResponse amount = order.Agreement.Amounts;
            AmountsLabel.Text = $"ราคาสินค้า {FlowUi.Baht(amount.ItemPriceMinor)}\n" +
                (digital ? "" : $"ค่าจัดส่ง {FlowUi.Baht(amount.ShippingFeeMinor)} · ") +
                $"ค่าบริการผู้ซื้อ {FlowUi.Baht(amount.BuyerFeeMinor)}\n" +
                $"ยอดผู้ซื้อ {FlowUi.Baht(amount.BuyerTotalMinor)} · หักค่าบริการผู้ขาย {FlowUi.Baht(amount.SellerFeeMinor)}\n" +
                $"ยอดผู้ขายตามข้อตกลง {FlowUi.Baht(amount.SellerTotalMinor)} (THB)";
            TermsLabel.Text = $"ข้อตกลง {order.Agreement.TermsVersion} · ยอมรับ {FlowUi.ThaiTime(order.Agreement.AgreedAt)}\n" +
                $"revision สินค้า {order.Agreement.ProductRevision} · ตรวจรับ {order.Agreement.InspectionHours} ชั่วโมง";
            SnapshotTitle.Text = product.Title;
            SnapshotDescription.Text = ProductLabel.Text;
            SnapshotAmounts.Text = AmountsLabel.Text;
            _photos = product.Photos.OrderBy(item => item.SortOrder).ToArray();
            SnapshotPhotoSection.IsVisible = !digital;
            Photos.Children.Clear();
            for (int index = 0; index < _photos.Length; index++)
            {
                PhotoResponse photo = _photos[index];
                Button thumbnail = new Button
                {
                    Text = (index + 1) + " / " + _photos.Length +
                        (photo.IsDefect ? " · รูปตำหนิ" : "") +
                        (string.IsNullOrWhiteSpace(photo.Caption) ? "" : " · " + photo.Caption),
                    FontSize = 12,
                    Style = (Style)Application.Current!.Resources["TextButtonStyle"],
                    HorizontalOptions = LayoutOptions.Start
                };
                thumbnail.Clicked += async (sender, args) =>
                {
                    await ShowPhotoAsync(photo.Url);
                };
                Photos.Children.Add(thumbnail);
            }
            CoverImage.IsVisible = false;
            CoverFallback.IsVisible = true;
            CoverFallback.Text = digital ? "ดิจิทัล" : "ไม่มีรูป";
            SnapshotImage.Source = null;
            SnapshotPhotoError.IsVisible = _photos.Length == 0;
            if (_photos.Length > 0)
            {
                ApiResult<PhotoBytesResponse> cover = await _client.GetPhotoBytesAsync(
                    _photos[0].Url, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (cover.IsSuccess && cover.Data != null)
                {
                    byte[] bytes = cover.Data.Bytes;
                    CoverImage.Source = ImageSource.FromStream(() =>
                    {
                        return new MemoryStream(bytes, false);
                    });
                    SnapshotImage.Source = ImageSource.FromStream(() =>
                    {
                        return new MemoryStream(bytes, false);
                    });
                    CoverImage.IsVisible = true;
                    CoverFallback.IsVisible = false;
                }
                else
                {
                    CoverFallback.Text = "รูปไม่พร้อม";
                    SnapshotPhotoError.IsVisible = true;
                }
            }

            PaymentSummaryResponse? payment = order.Payment;
            PaymentLabel.Text = payment == null
                ? "ยังไม่มีคำขอชำระเงิน"
                : $"สถานะ {payment.Status} · {payment.Method} · {FlowUi.Baht(payment.AmountMinor)}\n" +
                    $"ผู้ให้บริการยืนยันรับเงิน {FlowUi.ThaiTime(payment.PaidAt)}\n" +
                    $"นำเงินมาใช้ชำระรายการ {FlowUi.ThaiTime(payment.AppliedAt)}\n" +
                    $"คืนเงินสำเร็จ {FlowUi.ThaiTime(payment.RefundedAt)}";
            RefundLabel.Text = order.RefundPending
                ? "คืนเงินอยู่ระหว่างดำเนินการ — ยังไม่ยืนยันว่าคืนสำเร็จ"
                : order.Issue?.Resolution == "refund_buyer"
                    ? "มีมติคืนเงิน โปรดตรวจสถานะจากผู้ให้บริการ" : "";

            OrderShipmentResponse? shipment = order.Shipment;
            DigitalDeliveryPanel.IsVisible = digital;
            ExtraDetailsButton.Text = digital
                ? "รายละเอียดการชำระและข้อตกลง" : "รายละเอียดการชำระ ข้อตกลง และที่อยู่";
            DeliveryHeading.Text = digital ? "ส่งมอบข้อมูลและตรวจรับ" : "จัดส่งและตรวจรับ";
            if (digital)
            {
                DigitalDeliveryResponse? delivery = order.DigitalDelivery;
                DigitalDeliveryStatus.Text = delivery?.Status switch
                {
                    "ready" => "ชำระแล้ว · พร้อมรับข้อมูล",
                    "revealed" => "เปิดข้อมูลแล้ว",
                    "unavailable" => "ระบบส่งมอบยังไม่พร้อมให้บริการ",
                    _ => "รอการยืนยันชำระเงินหรือความพร้อมของระบบ"
                };
                ShipmentLabel.Text = "สินค้าดิจิทัล · ไม่มีพัสดุหรือที่อยู่จัดส่ง";
                DeadlineLabel.Text = delivery?.FirstRevealedAt == null
                    ? "ยังไม่เปิดข้อมูล — ยังไม่เริ่มนับเวลาตรวจรับ"
                    : $"เปิดข้อมูลครั้งแรก {FlowUi.ThaiTime(delivery.FirstRevealedAt)}\n" +
                      $"สิ้นสุดช่วงตรวจรับ: {FlowUi.ThaiTime(order.InspectionDeadlineAt)}";
            }
            else if (shipment != null)
            {
                string recipient = shipment.Recipient == null
                    ? "ผู้รับ: ไม่เปิดเผยในสถานะนี้"
                    : $"ผู้รับ: {shipment.Recipient.Name} · {shipment.Recipient.PhoneE164}\n" +
                      $"ที่อยู่: {shipment.Recipient.Address}";
                ShipmentLabel.Text = $"{recipient}\nขนส่ง: {shipment.Carrier ?? "ยังไม่ส่ง"} · " +
                    $"เลขพัสดุ: {shipment.TrackingNumber ?? "ยังไม่มี"}\n" +
                    $"บันทึกการส่ง: {FlowUi.ThaiTime(shipment.ShippedAt)}\n" +
                    $"ยืนยันส่งถึง: {FlowUi.ThaiTime(shipment.DeliveredAt)}";
                DeadlineLabel.Text = shipment.DeliveredAt == null
                    ? "ยังไม่มีหลักฐานส่งถึงที่ระบบตรวจสอบได้ — ยังไม่เริ่มนับเวลาตรวจรับ"
                    : $"สิ้นสุดช่วงตรวจรับ: {FlowUi.ThaiTime(order.InspectionDeadlineAt)}";
                if (shipment.Carrier != null &&
                    _client.Bootstrap?.Carriers.FirstOrDefault(item => item.Code == shipment.Carrier)
                        is CarrierResponse carrier && !carrier.DeliveryTrackingSupported &&
                    shipment.DeliveredAt == null)
                {
                    DeadlineLabel.Text += "\nขนส่งนี้ยังไม่มีระบบติดตามการส่งถึง การกรอกเลขพัสดุไม่ใช่หลักฐานส่งถึง";
                }
            }
            else
            {
                ShipmentLabel.Text = "ข้อมูลจัดส่งไม่พร้อม";
                DeadlineLabel.Text = "ยังไม่ทราบเวลาตรวจรับ";
            }

            Timeline.Children.Clear();
            for (int index = 0; index < visual.Steps.Length; index++)
            {
                VisualOrderStep step = visual.Steps[index];
                if (index == 0 && payment?.AppliedAt != null)
                {
                    step.Detail = FlowUi.Baht(payment.AmountMinor) +
                        " · ยืนยัน " + FlowUi.ThaiTime(payment.AppliedAt);
                }
                if (index == 2 && shipment?.DeliveredAt != null &&
                    !step.Complete && order.Issue == null)
                {
                    step.Detail = "ส่งถึง " + FlowUi.ThaiTime(shipment.DeliveredAt) + "\n" +
                        "ครบกำหนด " + FlowUi.ThaiTime(visual.DeadlineAt);
                }
                if (index == 2 && step.Complete)
                {
                    step.Detail = order.BuyerConfirmedAt == null
                        ? "ครบกำหนด " + FlowUi.ThaiTime(order.ReleaseEligibleAt)
                        : FlowUi.ThaiTime(order.BuyerConfirmedAt);
                }
                if (index == 3 && visual.PayoutConfirmed)
                {
                    step.Detail = FlowUi.ThaiTime(order.Payout?.PaidAt);
                }
                Timeline.Children.Add(BuildTimelineStep(step, index, visual.Steps.Length));
            }
            IssueLabel.Text = order.Issue == null
                ? "ยังไม่มีปัญหาที่แจ้ง"
                : $"ปัญหา: {order.Issue.Description}\nแจ้ง {FlowUi.ThaiTime(order.Issue.OpenedAt)}\n" +
                    $"มติ: {order.Issue.Resolution ?? "ยังเปิดอยู่"} · {FlowUi.ThaiTime(order.Issue.ResolvedAt)}";
            PayoutLabel.Text = order.Payout == null
                ? "ยังไม่มีผลการจ่ายผู้ขาย — สถานะ completed ไม่ใช่การโอนเงินสำเร็จ"
                : $"จ่ายผู้ขาย: {order.Payout.Status} · {FlowUi.Baht(order.Payout.AmountMinor)}\n" +
                    $"ผู้ให้บริการยืนยันจ่าย {FlowUi.ThaiTime(order.Payout.PaidAt)}";

            bool isBuyer = order.ViewerRole == "buyer";
            bool isSeller = order.ViewerRole == "seller";
            bool canPay = isBuyer && order.AllowedActions.Contains("pay") &&
                _client.Bootstrap?.PaymentMethods.Any(item => item == "card" || item == "promptpay") == true;
            PayButton.IsVisible = canPay && _paymentAttempt.Key == null;
            RetryPaymentButton.IsVisible = canPay && _paymentAttempt.Key != null;
            ResumeButton.IsVisible = isBuyer && order.AllowedActions.Contains("resume_payment") &&
                payment?.Id != Guid.Empty;
            CarrierPicker.Items.Clear();
            foreach (CarrierResponse option in _client.Bootstrap?.Carriers ?? [])
            {
                CarrierPicker.Items.Add(option.Label + " (" + option.Code + ")");
            }
            CarrierPicker.SelectedIndex = CarrierPicker.Items.Count > 0 ? 0 : -1;
            bool canShip = !digital && isSeller && order.AllowedActions.Contains("submit_shipment") &&
                CarrierPicker.Items.Count > 0;
            CarrierFrame.IsVisible = canShip;
            TrackingFrame.IsVisible = canShip;
            ShipButton.IsVisible = canShip;
            RevealButton.IsVisible = !_revealOutcomeUncertain && digital && isBuyer &&
                order.DigitalDelivery?.CanReveal == true &&
                order.AllowedActions.Contains("reveal_digital_delivery");
            ReauthenticateButton.IsVisible = digital && isBuyer &&
                order.DigitalDelivery?.ReauthenticationRequired == true;
            ConfirmButton.IsVisible = visual.CanConfirm;
            IssueButton.IsVisible = visual.CanReportIssue;
            ActionPanel.IsVisible = canShip || visual.CanConfirm || visual.CanReportIssue ||
                RevealButton.IsVisible || ReauthenticateButton.IsVisible;
            Detail.IsVisible = true;
            if (isBuyer && order.AllowedActions.Contains("pay") && !canPay)
            {
                PaymentLabel.Text += "\nระบบรับชำระเงินยังไม่เปิดใช้งาน (5002)";
            }
        }

        private static View BuildTimelineStep(VisualOrderStep step, int index, int total)
        {
            Color primary = Color.FromArgb("#3629B7");
            Color muted = Color.FromArgb("#79738C");
            Grid row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition { Width = 36 },
                    new ColumnDefinition { Width = GridLength.Star }
                },
                RowDefinitions = new RowDefinitionCollection
                {
                    new RowDefinition { Height = 32 },
                    new RowDefinition { Height = GridLength.Auto }
                },
                MinimumHeightRequest = index == 2 ? 80 : 68
            };
            Border badge = new Border
            {
                BackgroundColor = step.Current ? primary : Color.FromArgb("#F1EDFA"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                {
                    CornerRadius = new CornerRadius(8)
                },
                WidthRequest = 32,
                HeightRequest = 32,
                Padding = 0
            };
            if (step.Complete)
            {
                badge.Content = new Image
                {
                    Source = step.Current ? "icon_check_white.png" : "icon_check.png",
                    WidthRequest = 19,
                    HeightRequest = 19
                };
            }
            else
            {
                badge.Content = new Label
                {
                    Text = (index + 1).ToString(),
                    TextColor = step.Current ? Colors.White : muted,
                    FontAttributes = FontAttributes.Bold,
                    FontSize = 15,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center
                };
            }
            row.Add(badge);
            if (index < total - 1)
            {
                BoxView line = new BoxView
                {
                    WidthRequest = 1,
                    HeightRequest = 38,
                    Color = Color.FromArgb("#E9E4F2"),
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Start
                };
                row.Add(line, 0, 1);
            }
            VerticalStackLayout text = new VerticalStackLayout
            {
                Spacing = 5,
                Margin = new Thickness(10, 0, 0, 10)
            };
            text.Children.Add(new Label
            {
                Text = step.Title,
                TextColor = Color.FromArgb("#594667"),
                FontSize = 15,
                FontAttributes = FontAttributes.Bold
            });
            text.Children.Add(new Label
            {
                Text = step.Detail,
                TextColor = muted,
                FontSize = 12,
                LineHeight = 1.4
            });
            Grid.SetColumn(text, 1);
            Grid.SetRowSpan(text, 2);
            row.Children.Add(text);
            return row;
        }

        private async Task ShowPhotoAsync(string url)
        {
            PageRequestLease lease = _requests.Capture();
            try
            {
                ApiResult<PhotoBytesResponse> result = await _client.GetPhotoBytesAsync(url, lease.Token);
                if (!_requests.IsCurrent(lease))
                {
                    return;
                }
                SnapshotPhotoError.IsVisible = !result.IsSuccess || result.Data == null;
                if (result.IsSuccess && result.Data != null)
                {
                    byte[] bytes = result.Data.Bytes;
                    SnapshotImage.Source = ImageSource.FromStream(() =>
                    {
                        return new MemoryStream(bytes, false);
                    });
                }
            }
            catch (OperationCanceledException) when (lease.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(lease))
                {
                    SnapshotPhotoError.IsVisible = true;
                }
            }
        }

        private void OnSnapshotTapped(object? sender, TappedEventArgs e)
        {
            SnapshotOverlay.IsVisible = true;
            NativeMotion.Enter(SnapshotOverlay, _overlayTransition);
        }

        private void OnCloseSnapshotClicked(object? sender, EventArgs e)
        {
            SnapshotOverlay.IsVisible = false;
        }

        public void ClearRevealedContent()
        {
            RevealedContent.Text = "";
            RevealDeadline.Text = "";
            RevealOverlay.IsVisible = false;
#if ANDROID
            Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window?
                .ClearFlags(Android.Views.WindowManagerFlags.Secure);
#endif
        }

        private void OnCloseRevealClicked(object? sender, EventArgs e)
        {
            ClearRevealedContent();
        }

        private async void OnReauthenticateClicked(object? sender, EventArgs e)
        {
            if (_busy || _order?.ViewerRole != "buyer" ||
                _order.ProductType != "digital" ||
                _order.DigitalDelivery?.ReauthenticationRequired != true &&
                !ReauthenticateButton.IsVisible)
            {
                return;
            }

            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            if (mainPage == null)
            {
                Message.Text = "ไม่สามารถเปิดขั้นตอนยืนยันตัวตนได้ กรุณาเริ่มแอปใหม่";
                return;
            }

            mainPage.BeginReauthenticationForOrder(_orderId);
            await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
        }

        private async void OnRevealClicked(object? sender, EventArgs e)
        {
            if (_busy || _order?.ViewerRole != "buyer" ||
                _order.ProductType != "digital" ||
                _order.DigitalDelivery?.CanReveal != true ||
                !_order.AllowedActions.Contains("reveal_digital_delivery"))
            {
                return;
            }

            OrderResponse order = _order;
            PageRequestLease confirmation = _requests.Capture();
            bool acknowledged = await DisplayAlertAsync("เริ่มตรวจรับเมื่อเปิดข้อมูลครั้งแรก",
                $"เมื่อเปิดข้อมูลจะเริ่มนับเวลาตรวจรับ {order.Agreement.InspectionHours} ชั่วโมง " +
                "จากเวลาที่ระบบบันทึก ต้องการเปิดข้อมูลส่วนตัวหรือไม่?", "เปิดข้อมูล", "กลับ");
            if (!acknowledged || !_requests.IsCurrent(confirmation) ||
                !ReferenceEquals(order, _order))
            {
                return;
            }

            _revealOperationKey ??= Guid.NewGuid();
            PageRequestLease operation = _requests.Capture();
            _busy = true;
            RevealButton.IsEnabled = false;
            Message.Text = "กำลังตรวจสอบสิทธิ์และเปิดข้อมูล...";
            try
            {
                ApiResult<DigitalDeliveryRevealResponse> result =
                    await _client.RevealDigitalDeliveryAsync(
                        _orderId, _revealOperationKey.Value, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = result.FailureKind == ApiFailureKind.Network
                        ? "ยังไม่ทราบผลการเปิดข้อมูล กำลังตรวจสถานะล่าสุดก่อนลองอีกครั้ง"
                        : FlowUi.Error(result);
                    if (result.FailureKind == ApiFailureKind.Network)
                    {
                        _revealOutcomeUncertain = true;
                        RevealButton.IsVisible = false;
                        if (!await LoadAfterRevealAsync(operation))
                        {
                            Message.Text = "ยังไม่ทราบผลการเปิดข้อมูล กรุณาโหลดสถานะล่าสุดก่อนลองอีกครั้ง";
                        }
                    }
                    if (result.ErrorCode == 1013)
                    {
                        ReauthenticateButton.IsVisible = true;
                        ActionPanel.IsVisible = true;
                    }
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return;
                }

                _revealOperationKey = null;
                RevealedContent.Text = result.Data.Content;
                RevealDeadline.Text = "สิ้นสุดช่วงตรวจรับ: " +
                    FlowUi.ThaiTime(result.Data.InspectionDeadlineAt);
#if ANDROID
                Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window?
                    .AddFlags(Android.Views.WindowManagerFlags.Secure);
#endif
                RevealOverlay.IsVisible = true;
                Message.Text = "";
                await LoadAfterRevealAsync(operation);
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    Message.Text = "ยังไม่ทราบผลการเปิดข้อมูล กดอีกครั้งจะใช้รหัสคำขอเดิม";
                }
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    _busy = false;
                    RevealButton.IsEnabled = true;
                }
            }
        }

        private async Task<bool> LoadAfterRevealAsync(PageRequestLease operation)
        {
            ApiResult<OrderResponse> refreshed = await _client.GetOrderAsync(_orderId, operation.Token);
            if (_requests.IsCurrent(operation) && refreshed.IsSuccess && refreshed.Data != null)
            {
                _revealOutcomeUncertain = false;
                await RenderAsync(refreshed.Data, operation.Token);
                return true;
            }

            return false;
        }

        private void OnExtraDetailsClicked(object? sender, EventArgs e)
        {
            ExtraDetails.IsVisible = !ExtraDetails.IsVisible;
            if (ExtraDetails.IsVisible)
            {
                NativeMotion.Enter(ExtraDetails, _overlayTransition);
            }
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            if (RevealOverlay.IsVisible)
            {
                ClearRevealedContent();
                return;
            }
            if (IssueOverlay.IsVisible || ConfirmOverlay.IsVisible || SnapshotOverlay.IsVisible)
            {
                IssueOverlay.IsVisible = false;
                ConfirmOverlay.IsVisible = false;
                SnapshotOverlay.IsVisible = false;
                return;
            }
            await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
        }

        protected override bool OnBackButtonPressed()
        {
            if (RevealOverlay.IsVisible)
            {
                ClearRevealedContent();
                return true;
            }
            if (IssueOverlay.IsVisible || ConfirmOverlay.IsVisible || SnapshotOverlay.IsVisible)
            {
                IssueOverlay.IsVisible = false;
                ConfirmOverlay.IsVisible = false;
                SnapshotOverlay.IsVisible = false;
                return true;
            }
            return base.OnBackButtonPressed();
        }

        private async void OnTabRequested(object? sender, MainTab tab)
        {
            OrderRootTab rootTab = VisualOrderNavigation.RootTabFor(tab.ToString());
            if (tab == MainTab.Orders)
            {
                if (Navigation.NavigationStack.OfType<OrdersPage>().Any())
                {
                    await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
                }
                else
                {
                    await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
                    await Navigation.PushAsync(
                        new OrdersPage(_client, sellerFirst: _order?.ViewerRole == "seller"),
                        VisualTransition.UsePlatformSlide);
                }
            }
            else if (rootTab != OrderRootTab.None)
            {
                MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
                await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
                if (rootTab == OrderRootTab.Account && mainPage != null)
                {
                    await mainPage.OpenAccountTabAsync();
                }
            }
            else if (tab == MainTab.Create)
            {
                await Navigation.PushAsync(new ProductsPage(_client, startCreate: true),
                    VisualTransition.UsePlatformSlide);
            }
        }

        internal static void SetLightStatusBar(bool light)
        {
#if ANDROID
            Android.Views.Window? window = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window;
            if (window == null)
            {
                return;
            }
            Android.Graphics.Color color = Android.Graphics.Color.ParseColor(
                light ? "#FFFFFF" : "#3629B7");
            if (OperatingSystem.IsAndroidVersionAtLeast(35))
            {
                window.DecorView?.SetBackgroundColor(color);
            }
            else
            {
                window.SetStatusBarColor(color);
            }
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                int flag = (int)Android.Views.WindowInsetsControllerAppearance.LightStatusBars;
                window.InsetsController?.SetSystemBarsAppearance(light ? flag : 0, flag);
            }
#endif
        }

        private async Task ApplyMutationAsync(
            Func<CancellationToken, Task<ApiResult<OrderResponse>>> operation)
        {
            if (_busy)
            {
                return;
            }
            PageRequestLease lease = _requests.Capture();
            _busy = true;
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = "กำลังส่งคำขอ...";
            try
            {
                ApiResult<OrderResponse> result = await operation(lease.Token);
                if (!_requests.IsCurrent(lease))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = result.FailureKind == ApiFailureKind.Network
                        ? "ยังไม่ทราบผลคำขอ กรุณาโหลดสถานะล่าสุดก่อนทำซ้ำ"
                        : FlowUi.Error(result);
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, lease.Token);
                    return;
                }
                await RenderAsync(result.Data, lease.Token);
                if (_requests.IsCurrent(lease))
                {
                    Message.Text = "ระบบบันทึกข้อมูลแล้ว";
                }
            }
            catch (OperationCanceledException) when (lease.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(lease))
                {
                    Message.Text = "ยังไม่ทราบผลคำขอ กรุณาโหลดสถานะล่าสุด";
                }
            }
            finally
            {
                if (_requests.IsCurrent(lease))
                {
                    _busy = false;
                    Loading.IsRunning = false;
                    Loading.IsVisible = false;
                }
            }
        }

        private async void OnRefreshClicked(object? sender, EventArgs e)
        {
            await LoadAsync();
        }

        private async void OnTermsClicked(object? sender, EventArgs e)
        {
            if (_terms != null)
            {
                await Navigation.PushAsync(new DealTermsPage(_client, _terms),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private async void OnShipClicked(object? sender, EventArgs e)
        {
            if (_busy || _order?.ViewerRole != "seller" ||
                !_order.AllowedActions.Contains("submit_shipment"))
            {
                return;
            }
            CarrierResponse[] carriers = _client.Bootstrap?.Carriers ?? [];
            int index = CarrierPicker.SelectedIndex;
            string tracking = TrackingEntry.Text?.Trim() ?? "";
            if (index < 0 || index >= carriers.Length ||
                tracking.Length < 5 || tracking.Length > (_client.Bootstrap?.Limits.MaxTrackingNumberLength ?? 60))
            {
                Message.Text = "กรุณาเลือกขนส่งและกรอกเลขพัสดุที่ถูกต้อง";
                return;
            }
            CarrierResponse selected = carriers[index];
            PageRequestLease lease = _requests.Capture();
            bool confirmed = await DisplayAlertAsync("ยืนยันการจัดส่ง",
                $"ส่งโดย {selected.Label} เลข {tracking}? " +
                (selected.DeliveryTrackingSupported ? "" : "การกรอกเลขนี้ไม่ยืนยันว่าส่งถึงและยังไม่เริ่มตรวจรับ"),
                "ยืนยัน", "กลับ");
            if (confirmed && _requests.IsCurrent(lease))
            {
                await ApplyMutationAsync(token =>
                {
                    return _client.SubmitShipmentAsync(_orderId, selected.Code, tracking, token);
                });
            }
        }

        private void OnConfirmClicked(object? sender, EventArgs e)
        {
            if (_busy || !OrderActionAvailability.IsAllowed(_order, "confirm_receipt"))
            {
                return;
            }
            ConfirmOverlay.IsVisible = true;
            NativeMotion.Enter(ConfirmOverlay, _overlayTransition);
        }

        private void OnCloseConfirmClicked(object? sender, EventArgs e)
        {
            ConfirmOverlay.IsVisible = false;
        }

        private async void OnSubmitConfirmClicked(object? sender, EventArgs e)
        {
            ConfirmOverlay.IsVisible = false;
            if (_busy || !OrderActionAvailability.IsAllowed(_order, "confirm_receipt"))
            {
                return;
            }
            PageRequestLease lease = _requests.Capture();
            if (_requests.IsCurrent(lease))
            {
                await ApplyMutationAsync(token =>
                {
                    return _client.ConfirmReceiptAsync(_orderId, token);
                });
            }
        }

        private void OnShowIssueClicked(object? sender, EventArgs e)
        {
            if (_busy || !OrderActionAvailability.IsAllowed(_order, "report_issue"))
            {
                return;
            }
            IssueModalMessage.Text = "";
            IssueOverlay.IsVisible = true;
            NativeMotion.Enter(IssueOverlay, _overlayTransition);
        }

        private void OnCloseIssueClicked(object? sender, EventArgs e)
        {
            IssueOverlay.IsVisible = false;
        }

        private async void OnIssueClicked(object? sender, EventArgs e)
        {
            if (_busy || !OrderActionAvailability.IsAllowed(_order, "report_issue"))
            {
                return;
            }
            string description = IssueEntry.Text?.Trim() ?? "";
            if (description.Length < 1 ||
                description.Length > (_client.Bootstrap?.Limits.MaxIssueLength ?? 1500))
            {
                IssueModalMessage.Text = "กรุณาระบุรายละเอียดปัญหา";
                return;
            }
            PageRequestLease lease = _requests.Capture();
            if (await DisplayAlertAsync("แจ้งปัญหา", "ยืนยันการแจ้งปัญหาและพักการจ่ายผู้ขาย?", "ยืนยัน", "กลับ") &&
                _requests.IsCurrent(lease))
            {
                IssueOverlay.IsVisible = false;
                await ApplyMutationAsync(token =>
                {
                    return _client.ReportIssueAsync(_orderId, description, token);
                });
            }
        }

        private async void OnPayClicked(object? sender, EventArgs e)
        {
            if (_busy || _order?.ViewerRole != "buyer" ||
                !_order.AllowedActions.Contains("pay") || _paymentAttempt.Key != null)
            {
                return;
            }
            string[] methods = (_client.Bootstrap?.PaymentMethods ?? [])
                .Where(item => item == "card" || item == "promptpay").ToArray();
            if (methods.Length == 0)
            {
                Message.Text = "ระบบชำระเงินยังไม่พร้อมใช้งาน (5002)";
                return;
            }
            PageRequestLease lease = _requests.Capture();
            string selected = await DisplayActionSheetAsync("เลือกวิธีชำระจากระบบ", "กลับ", null, methods);
            if (!methods.Contains(selected) || !_requests.IsCurrent(lease))
            {
                return;
            }
            if (!await DisplayAlertAsync("เริ่มการชำระเงิน", $"สร้างคำขอชำระด้วย {selected}? สถานะจะยืนยันโดยระบบเท่านั้น",
                "ยืนยัน", "กลับ") || !_requests.IsCurrent(lease))
            {
                return;
            }
            if (_paymentAttempt.Key != null)
            {
                return;
            }
            _paymentAttempt.BeginNew(selected);
            await StartPaymentAsync();
        }

        private async Task StartPaymentAsync()
        {
            if (_busy || _paymentAttempt.Key == null || _paymentAttempt.Method == null)
            {
                return;
            }
            PageRequestLease lease = _requests.Capture();
            _busy = true;
            Message.Text = "กำลังขอสถานะชำระเงิน...";
            try
            {
                ApiResult<PaymentActionResponse> result = await _client.StartPaymentAsync(
                    _orderId, _paymentAttempt.Method, _paymentAttempt.Key.Value, lease.Token);
                if (!_requests.IsCurrent(lease))
                {
                    return;
                }
                await ShowPaymentResultAsync(result, lease.Token);
            }
            catch (OperationCanceledException) when (lease.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(lease))
                {
                    Message.Text = "ผลการเริ่มชำระยังไม่ทราบแน่ชัด ห้ามสร้างคำขอใหม่ กรุณาโหลดรายการล่าสุด";
                }
            }
            finally
            {
                if (_requests.IsCurrent(lease))
                {
                    _busy = false;
                }
            }
        }

        private async void OnRetryPaymentClicked(object? sender, EventArgs e)
        {
            if (_order?.ViewerRole == "buyer" && _order.AllowedActions.Contains("pay") &&
                _paymentAttempt.Key != null && _paymentAttempt.Method != null)
            {
                await StartPaymentAsync();
            }
        }

        private async void OnResumeClicked(object? sender, EventArgs e)
        {
            if (_busy || _order?.ViewerRole != "buyer" ||
                !_order.AllowedActions.Contains("resume_payment") || _order.Payment == null)
            {
                return;
            }
            PageRequestLease lease = _requests.Capture();
            _busy = true;
            Message.Text = "กำลังอ่านผลการชำระเดิม...";
            try
            {
                ApiResult<PaymentActionResponse> result = await _client.ResumePaymentAsync(
                    _orderId, _order.Payment.Id, lease.Token);
                if (_requests.IsCurrent(lease))
                {
                    await ShowPaymentResultAsync(result, lease.Token);
                }
            }
            catch (OperationCanceledException) when (lease.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(lease))
                {
                    Message.Text = "อ่านผลเดิมไม่สำเร็จ กรุณาโหลดสถานะล่าสุด";
                }
            }
            finally
            {
                if (_requests.IsCurrent(lease))
                {
                    _busy = false;
                }
            }
        }

        private async Task ShowPaymentResultAsync(
            ApiResult<PaymentActionResponse> result, CancellationToken cancellationToken)
        {
            _nextAction = null;
            NextActionButton.IsVisible = false;
            if (!result.IsSuccess || result.Data == null)
            {
                Message.Text = result.FailureKind == ApiFailureKind.Network
                    ? "ผลการชำระยังไม่ทราบแน่ชัด กรุณาอ่าน attempt เดิม ห้ามสร้างใหม่"
                    : FlowUi.Error(result);
                await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, cancellationToken);
                return;
            }
            PaymentActionResponse action = result.Data;
            Message.Text = $"สถานะผู้ให้บริการ: {action.Payment.Status}" +
                (action.RetryAfterSeconds.HasValue ? $" · ลองตรวจอีกครั้งใน {action.RetryAfterSeconds} วินาที" : "") +
                "\nคำสั่งจ่ายไม่ใช่หลักฐานว่ารับเงินจริง กรุณาโหลดสถานะรายการอีกครั้ง";
            if (PaymentRedirect.TryGetHttpsUri(action.NextAction, out _))
            {
                _nextAction = action.NextAction;
                NextActionButton.IsVisible = true;
            }
        }

        private async void OnNextActionClicked(object? sender, EventArgs e)
        {
            if (PaymentRedirect.TryGetHttpsUri(_nextAction, out Uri? address) && address != null)
            {
                await Launcher.Default.OpenAsync(address);
            }
        }
    }
}
