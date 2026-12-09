using Sure.Mobile.Controls;
using Sure.Mobile.Core;

namespace Sure.Mobile.Pages
{
    public partial class NotificationsPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly string _role;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private string? _nextCursor;
        private bool _active;
        private bool _busy;

        public NotificationsPage(SureApiClient client, string role)
        {
            ArgumentNullException.ThrowIfNull(client);
            if (role != "buyer" && role != "seller")
            {
                throw new ArgumentOutOfRangeException(nameof(role));
            }

            _client = client;
            _role = role;
            InitializeComponent();
            BottomNavigation.SetMode(role);
            BottomNavigation.Select(null);
            BottomNavigation.TabRequested += OnTabRequested;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            _active = true;
            _requests.Activate();
            OrderDetailPage.SetLightStatusBar(true);
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            NoticeModeControl.IsVisible = mainPage?.CanSwitchMode == true;
            NoticeModeText.Text = _role == "seller" ? "ขาย" : "ซื้อ";
            await LoadAsync(false);
        }

        protected override void OnDisappearing()
        {
            _active = false;
            _requests.Deactivate();
            _busy = false;
            NoticeLoading.IsRunning = false;
            NoticeLoading.IsVisible = false;
            OrderDetailPage.SetLightStatusBar(false);
            base.OnDisappearing();
        }

        private async Task LoadAsync(bool more)
        {
            if (!_active || _busy)
            {
                return;
            }

            if (more && _nextCursor == null)
            {
                return;
            }

            PageRequestLease operation = _requests.Capture();
            string? cursor = more ? _nextCursor : null;
            if (!more)
            {
                NoticeItems.Children.Clear();
                _nextCursor = null;
            }

            _busy = true;
            NoticeLoading.IsVisible = true;
            NoticeLoading.IsRunning = true;
            NoticeEmpty.IsVisible = false;
            NoticeNextHint.IsVisible = false;
            NoticeError.IsVisible = false;
            NoticeMore.IsVisible = false;
            try
            {
                ApiResult<OrderListResponse> result = await _client.GetOrdersAsync(
                    _role, null, 50, cursor, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    NoticeErrorText.Text = FlowUi.Error(result);
                    NoticeError.IsVisible = true;
                    _nextCursor = cursor;
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return;
                }

                foreach (OrderListItemResponse order in result.Data.Items)
                {
                    if (!NoticePresentation.IsRelevant(order, _role))
                    {
                        continue;
                    }

                    NoticeItems.Children.Add(CreateRow(order));
                }

                _nextCursor = result.Data.NextCursor;
                NoticeEmpty.IsVisible = NoticeItems.Children.Count == 0 && _nextCursor == null;
                NoticeNextHint.IsVisible = NoticeItems.Children.Count == 0 && _nextCursor != null;
                NoticeMore.IsVisible = _nextCursor != null;
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            finally
            {
                if (_requests.IsCurrent(operation))
                {
                    _busy = false;
                    NoticeLoading.IsRunning = false;
                    NoticeLoading.IsVisible = false;
                }
            }
        }

        private VerticalStackLayout CreateRow(OrderListItemResponse order)
        {
            Border row = new Border
            {
                BackgroundColor = Colors.White,
                StrokeThickness = 0,
                Padding = new Thickness(0, 14)
            };
            Grid layout = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = 36 },
                    new ColumnDefinition { Width = GridLength.Star },
                    new ColumnDefinition { Width = 16 }
                },
                ColumnSpacing = 11,
                MinimumHeightRequest = 82
            };
            Border icon = new Border
            {
                BackgroundColor = Color.FromArgb("#F0ECFB"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                {
                    CornerRadius = new CornerRadius(9)
                },
                HeightRequest = 36,
                WidthRequest = 36,
                Content = new Image
                {
                    Source = _role == "buyer"
                        ? "icon_key_buyer.png" : "nav_orders_buyer_active.png",
                    HeightRequest = 18,
                    WidthRequest = 18
                }
            };
            layout.Add(icon, 0, 0);

            VerticalStackLayout details = new VerticalStackLayout { Spacing = 2 };
            details.Children.Add(new Label
            {
                Text = NoticePresentation.Title(order, _role),
                FontSize = 13,
                FontAttributes = FontAttributes.Bold
            });
            details.Children.Add(new Label
            {
                Text = order.Title,
                FontSize = 12,
                TextColor = (Color)Application.Current!.Resources["Muted"]
            });
            details.Children.Add(new Label
            {
                Text = order.OrderNumber,
                FontSize = 11,
                TextColor = Color.FromArgb("#6F687E")
            });

            string eventText = "สร้างรายการ " + FlowUi.ThaiTime(order.CreatedAt);
            if (_role == "buyer" && order.DigitalDelivery?.ReadyAt is DateTimeOffset readyAt)
            {
                eventText = "พร้อมรับ " + FlowUi.ThaiTime(readyAt);
            }

            details.Children.Add(new Label
            {
                Text = eventText,
                FontSize = 11,
                TextColor = Color.FromArgb("#6F687E")
            });
            layout.Add(details, 1, 0);
            layout.Add(new Image
            {
                Source = "icon_chevron.png",
                WidthRequest = 16,
                HeightRequest = 16,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(0, 8, 0, 0)
            }, 2, 0);
            row.Content = layout;
            SemanticProperties.SetDescription(row,
                $"{NoticePresentation.Title(order, _role)} {order.Title} {order.OrderNumber}");
            TapGestureRecognizer tap = new TapGestureRecognizer();
            tap.Tapped += async (sender, args) =>
            {
                await Navigation.PushAsync(new OrderDetailPage(_client, order.Id),
                    VisualTransition.UsePlatformSlide);
            };
            row.GestureRecognizers.Add(tap);
            VerticalStackLayout item = new VerticalStackLayout { Spacing = 0 };
            item.Children.Add(row);
            item.Children.Add(new BoxView
            {
                HeightRequest = 1,
                BackgroundColor = Color.FromArgb("#E8E2F4")
            });
            return item;
        }

        private async void OnModeClicked(object? sender, EventArgs e)
        {
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            if (mainPage == null)
            {
                NoticeErrorText.Text = "กลับสู่หน้าหลักเพื่อสลับโหมด";
                NoticeError.IsVisible = true;
                return;
            }

            await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
            await mainPage.SwitchModeFromNavigationAsync();
        }

        private async void OnRetryClicked(object? sender, EventArgs e)
        {
            await LoadAsync(_nextCursor != null);
        }

        private async void OnMoreClicked(object? sender, EventArgs e)
        {
            await LoadAsync(true);
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
        }

        private async void OnTabRequested(object? sender, MainTab tab)
        {
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            if (tab == MainTab.Home || tab == MainTab.Account)
            {
                await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
                if (tab == MainTab.Account && mainPage != null)
                {
                    await mainPage.OpenAccountTabAsync();
                }
            }
            else if (tab == MainTab.Orders)
            {
                await Navigation.PushAsync(
                    new OrdersPage(_client, sellerFirst: _role == "seller"),
                    VisualTransition.UsePlatformSlide);
            }
        }
    }
}
