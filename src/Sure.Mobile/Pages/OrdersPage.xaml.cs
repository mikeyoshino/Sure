using Sure.Mobile.Core;
using Sure.Mobile.Controls;

namespace Sure.Mobile.Pages
{
    public partial class OrdersPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private readonly ProductListLoadState _loads = new ProductListLoadState();
        private readonly string _role;
        private string _productType = "all";
        private OrderStatusGroup _statusGroup = OrderStatusGroup.All;
        private bool _readyDigitalOnly;
        private bool _active;

        public OrdersPage(SureApiClient client, bool sellerFirst = false, bool readyDigitalFirst = false)
        {
            _client = client;
            _role = sellerFirst ? "seller" : "buyer";
            _readyDigitalOnly = readyDigitalFirst;
            if (readyDigitalFirst)
            {
                _productType = "digital";
            }

            InitializeComponent();
            BottomNavigation.Select(MainTab.Orders);
            BottomNavigation.TabRequested += OnTabRequested;
#if DEBUG
            DevBanner.IsVisible = true;
#endif
            BottomNavigation.SetMode(sellerFirst ? "seller" : "buyer");
            OrdersHeaderTitle.Text = sellerFirst ? "รายการขาย" : "รายการซื้อ";
            OrdersHeading.Text = sellerFirst ? "รายการขาย" : "รายการซื้อ";
            OrdersSubtitle.Text = sellerFirst
                ? "ติดตามการส่งมอบและยอดรับ"
                : "ติดตามสินค้าและข้อมูลส่งมอบ";
            UpdateFilterTabs();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            OrderDetailPage.SetLightStatusBar(true);
            _requests.Activate();
            _loads.Activate();
            _active = true;
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            OrdersModeControl.IsVisible = mainPage?.CanSwitchMode == true;
            OrdersModeText.Text = _role == "buyer" ? "ซื้อ" : "ขาย";
            OrdersNotifications.IsVisible = true;
            await LoadAsync(false);
        }

        protected override void OnDisappearing()
        {
            _active = false;
            OrderDetailPage.SetLightStatusBar(false);
            _loads.Deactivate();
            _requests.Deactivate();
            Loading.IsVisible = false;
            Loading.IsRunning = false;
            base.OnDisappearing();
        }

        private async Task LoadAsync(bool more)
        {
            if (!_active)
            {
                return;
            }

            string role = _role;
            string? productType = _productType == "all" ? null : _productType;
            string? deliveryStatus = _readyDigitalOnly && role == "buyer" ? "ready" : null;
            PageRequestLease operation = _requests.Capture();
            string filter = role + "|" + _statusGroup + "|" + productType + "|" + deliveryStatus;
            ProductListLoad load = _loads.Begin(filter, more, operation.Token);
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = "";
            Message.IsVisible = false;
            MoreButton.IsEnabled = false;
            RetryButton.IsVisible = false;
            OrdersEmpty.IsVisible = false;
            if (!more)
            {
                Items.Children.Clear();
                MoreButton.IsVisible = false;
            }

            try
            {
                string? cursor = load.Cursor;
                int pagesRead = 0;
                int matchedCount = 0;
                do
                {
                    List<VerticalStackLayout> pageItems = [];
                    ApiResult<OrderListResponse> result = await _client.GetOrdersAsync(
                        role, null, productType, deliveryStatus, 20, cursor, load.Token);
                    if (!_requests.IsCurrent(operation) || !_loads.IsCurrent(load))
                    {
                        return;
                    }
                    if (!result.IsSuccess || result.Data == null)
                    {
                        Message.Text = FlowUi.Error(result);
                        Message.IsVisible = true;
                        RetryButton.IsVisible = true;
                        await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, load.Token);
                        return;
                    }

                    foreach (OrderListItemResponse order in result.Data.Items)
                    {
                        if (!_loads.IsCurrent(load))
                        {
                            return;
                        }
                        if (!VisualOrderGroupFilter.Matches(order.Status, _statusGroup))
                        {
                            continue;
                        }

                        matchedCount++;
                        VerticalStackLayout item = new VerticalStackLayout();
                        Grid summary = new Grid
                        {
                            ColumnDefinitions =
                            {
                                new ColumnDefinition { Width = 52 },
                                new ColumnDefinition { Width = GridLength.Star },
                                new ColumnDefinition { Width = 16 }
                            },
                            ColumnSpacing = 10,
                            Padding = new Thickness(0, 11)
                        };
                        Border thumbnail = new Border
                        {
                            StrokeThickness = 0,
                            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                            {
                                CornerRadius = new CornerRadius(7)
                            },
                            BackgroundColor = Color.FromArgb("#F1EDFA"),
                            HeightRequest = 62,
                            WidthRequest = 52,
                            Padding = 0
                        };
                        Image photoImage = new Image
                        {
                            Aspect = Aspect.AspectFill,
                            IsVisible = false,
                            HeightRequest = 62,
                            WidthRequest = 52
                        };
                        thumbnail.Content = new Grid
                        {
                            Children =
                            {
                                new Image
                                {
                                    Source = order.ProductType == "digital"
                                        ? "icon_gamepad_buyer.png" : "icon_package_empty.png",
                                    HeightRequest = 27,
                                    WidthRequest = 27,
                                    HorizontalOptions = LayoutOptions.Center,
                                    VerticalOptions = LayoutOptions.Center
                                },
                                photoImage
                            }
                        };
                        summary.Add(thumbnail, 0, 0);
                        VerticalStackLayout info = new VerticalStackLayout
                        {
                            Spacing = 3,
                            VerticalOptions = LayoutOptions.Center
                        };
                        info.Children.Add(new Label
                        {
                            Text = order.Title,
                            FontSize = 13,
                            MaxLines = 2,
                            LineBreakMode = LineBreakMode.TailTruncation,
                            FontAttributes = FontAttributes.Bold
                        });
                        HorizontalStackLayout metadata = new HorizontalStackLayout
                        {
                            Spacing = 4
                        };
                        metadata.Children.Add(new Label
                        {
                            Text = order.OrderNumber,
                            FontSize = 11,
                            TextColor = Color.FromArgb("#79738C")
                        });
                        if (order.Title.StartsWith("[DEV TEST]", StringComparison.Ordinal))
                        {
                            metadata.Children.Add(new Label
                            {
                                Text = "· ตัวอย่าง",
                                FontSize = 11,
                                TextColor = Color.FromArgb("#79738C")
                            });
                        }

                        info.Children.Add(metadata);
                        long total = role == "buyer" ? order.BuyerTotalMinor : order.SellerTotalMinor;
                        info.Children.Add(new Label
                        {
                            Text = role == "buyer"
                                ? FlowUi.Baht(total)
                                : $"ตามข้อตกลง {FlowUi.Baht(total)}",
                            FontSize = 12,
                            FontAttributes = FontAttributes.Bold,
                            TextColor = (Color)Application.Current!.Resources["Primary"]
                        });
                        info.Children.Add(new Label
                        {
                            Text = VisualOrderState.ListStatusTitle(order),
                            FontSize = 10,
                            TextColor = (Color)Application.Current!.Resources["Primary"],
                            BackgroundColor = Color.FromArgb("#F4F1F8"),
                            HorizontalOptions = LayoutOptions.Start,
                            Padding = new Thickness(5, 2)
                        });
                        if (role == "seller" && order.PayoutStatus != null)
                        {
                            info.Children.Add(new Label
                            {
                                Text = $"ผลจ่ายผู้ขาย: {order.PayoutStatus}",
                                FontSize = 10,
                                TextColor = Color.FromArgb("#79738C")
                            });
                        }

                        summary.Add(info, 1, 0);
                        summary.Add(new Image
                        {
                            Source = "icon_chevron.png",
                            HeightRequest = 16,
                            WidthRequest = 16,
                            VerticalOptions = LayoutOptions.Center
                        }, 2, 0);
                        TapGestureRecognizer tap = new TapGestureRecognizer();
                        tap.Tapped += async (sender, args) =>
                        {
                            await Navigation.PushAsync(new OrderDetailPage(_client, order.Id),
                                VisualTransition.UsePlatformSlide);
                        };
                        summary.GestureRecognizers.Add(tap);
                        item.Children.Add(summary);
                        item.Children.Add(new BoxView
                        {
                            HeightRequest = 1,
                            Color = Color.FromArgb("#EBE7F2")
                        });
                        pageItems.Add(item);
                        if (!string.IsNullOrEmpty(order.CoverPhotoUrl))
                        {
                            ApiResult<PhotoBytesResponse> cover = await _client.GetPhotoBytesAsync(
                                order.CoverPhotoUrl, load.Token);
                            if (!_loads.IsCurrent(load))
                            {
                                return;
                            }
                            if (cover.IsSuccess && cover.Data != null)
                            {
                                byte[] bytes = cover.Data.Bytes;
                                photoImage.Source = ImageSource.FromStream(() =>
                                {
                                    return new MemoryStream(bytes, false);
                                });
                                photoImage.IsVisible = true;
                            }
                        }
                    }

                    foreach (VerticalStackLayout item in pageItems)
                    {
                        Items.Children.Add(item);
                    }
                    cursor = result.Data.NextCursor;
                    pagesRead++;
                    if (!_loads.Finish(load, cursor, true))
                    {
                        return;
                    }
                    if (cursor != null && matchedCount < 20 && pagesRead < 4)
                    {
                        load = _loads.Begin(filter, true, operation.Token);
                    }
                }
                while (cursor != null && matchedCount < 20 && pagesRead < 4);

                MoreButton.IsVisible = _loads.Cursor != null;
                OrdersEmpty.IsVisible = Items.Children.Count == 0 && cursor == null;
                Message.Text = Items.Children.Count == 0 && cursor != null
                    ? "ยังไม่พบรายการในหน้านี้ กดดูรายการเพิ่มเติม"
                    : "";
                Message.IsVisible = !string.IsNullOrEmpty(Message.Text);
            }
            catch (OperationCanceledException) when (load.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_loads.IsCurrent(load))
                {
                    Message.Text = "โหลดรายการไม่ได้ กรุณาลองอีกครั้ง";
                    Message.IsVisible = true;
                    RetryButton.IsVisible = true;
                }
            }
            finally
            {
                if (_loads.Finish(load, null, false) || (_active && !_loads.IsBusy))
                {
                    Loading.IsRunning = false;
                    Loading.IsVisible = false;
                    MoreButton.IsEnabled = true;
                }
            }
        }

        private void UpdateFilterTabs()
        {
            Button[] typeButtons = [AllTypeButton, PhysicalTypeButton, DigitalTypeButton];
            string[] typeValues = ["all", "physical", "digital"];
            for (int index = 0; index < typeButtons.Length; index++)
            {
                bool selected = _productType == typeValues[index];
                typeButtons[index].BackgroundColor = selected
                    ? Color.FromArgb("#3629B7") : Color.FromArgb("#F5F3F9");
                typeButtons[index].TextColor = selected
                    ? Colors.White : Color.FromArgb("#6B6279");
                if (index == 1)
                {
                    typeButtons[index].ImageSource = selected
                        ? "icon_package_filter_selected.png" : "icon_package_filter.png";
                }
                else if (index == 2)
                {
                    typeButtons[index].ImageSource = selected
                        ? "icon_gamepad_filter_selected.png" : "icon_gamepad_filter.png";
                }
            }

            Button[] statusButtons = [AllStatusButton, ActiveStatusButton, CompletedStatusButton];
            for (int index = 0; index < statusButtons.Length; index++)
            {
                bool selected = (int)_statusGroup == index;
                statusButtons[index].BackgroundColor = selected
                    ? Color.FromArgb("#3629B7") : Color.FromArgb("#F5F3F9");
                statusButtons[index].TextColor = selected
                    ? Colors.White : Color.FromArgb("#6B6279");
            }
        }

        private async Task SelectTypeAsync(string productType)
        {
            _productType = productType;
            _readyDigitalOnly = false;
            UpdateFilterTabs();
            if (_active)
            {
                await LoadAsync(false);
            }
        }

        private async Task SelectStatusAsync(OrderStatusGroup group)
        {
            _statusGroup = group;
            _readyDigitalOnly = false;
            UpdateFilterTabs();
            if (_active)
            {
                await LoadAsync(false);
            }
        }

        private async void OnAllTypeClicked(object? sender, EventArgs e)
        {
            await SelectTypeAsync("all");
        }

        private async void OnPhysicalTypeClicked(object? sender, EventArgs e)
        {
            await SelectTypeAsync("physical");
        }

        private async void OnDigitalTypeClicked(object? sender, EventArgs e)
        {
            await SelectTypeAsync("digital");
        }

        private async void OnAllStatusClicked(object? sender, EventArgs e)
        {
            await SelectStatusAsync(OrderStatusGroup.All);
        }

        private async void OnActiveStatusClicked(object? sender, EventArgs e)
        {
            await SelectStatusAsync(OrderStatusGroup.Active);
        }

        private async void OnCompletedStatusClicked(object? sender, EventArgs e)
        {
            await SelectStatusAsync(OrderStatusGroup.Completed);
        }

        private async void OnModeClicked(object? sender, EventArgs e)
        {
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            if (mainPage == null)
            {
                Message.Text = "กลับสู่หน้าหลักเพื่อสลับโหมด";
                Message.IsVisible = true;
                return;
            }

            await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
            await mainPage.SwitchModeFromNavigationAsync();
        }

        private async void OnNotificationsClicked(object? sender, EventArgs e)
        {
            await Navigation.PushAsync(new NotificationsPage(_client, _role),
                VisualTransition.UsePlatformSlide);
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
        }

        private async void OnTabRequested(object? sender, MainTab tab)
        {
            OrderRootTab rootTab = VisualOrderNavigation.RootTabFor(tab.ToString());
            if (rootTab != OrderRootTab.None)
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

        private async void OnRefreshClicked(object? sender, EventArgs e)
        {
            await LoadAsync(sender == RetryButton && _loads.Cursor != null);
        }

        private async void OnMoreClicked(object? sender, EventArgs e)
        {
            if (_loads.Cursor != null && !_loads.IsBusy)
            {
                await LoadAsync(true);
            }
        }
    }
}
