using Sure.Mobile.Core;
using Sure.Mobile.Controls;

namespace Sure.Mobile.Pages
{
    public partial class ProductsPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private readonly ProductListLoadState _loads = new ProductListLoadState();
        private readonly bool _startCreate;
        private bool _createAttempted;
        private bool _choosing;
        private bool _active;
        private bool _retryMore;
        private string _productType = "all";

        public ProductsPage(SureApiClient client, bool startCreate = false)
        {
            _client = client;
            _startCreate = startCreate;
            InitializeComponent();
            BottomNavigation.SetMode("seller");
            BottomNavigation.Select(null);
            BottomNavigation.TabRequested += OnTabRequested;
#if DEBUG
            DevBanner.IsVisible = true;
#endif
            StatusPicker.SelectedIndex = 0;
            UpdateTypeChips();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            OrderDetailPage.SetLightStatusBar(true);
            _requests.Activate();
            _loads.Activate();
            _active = true;
            _choosing = false;
            if (_startCreate && !_createAttempted)
            {
                _createAttempted = true;
                bool started = await ChooseProductTypeAsync();
                if (!started && _active)
                {
                    await LoadAsync(false);
                }
            }
            else
            {
                await LoadAsync(false);
            }
        }

        protected override void OnDisappearing()
        {
            OrderDetailPage.SetLightStatusBar(false);
            _requests.Deactivate();
            _loads.Deactivate();
            _active = false;
            _choosing = false;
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

            PageRequestLease operation = _requests.Capture();
            string? status = StatusPicker.SelectedIndex switch
            {
                1 => "draft",
                2 => "active",
                3 => "reserved",
                4 => "sold",
                5 => "archived",
                _ => null
            };
            string? productType = _productType == "all" ? null : _productType;
            ProductListLoad load = _loads.Begin(status + "|" + productType, more, operation.Token);
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = "";
            Message.IsVisible = false;
            RetryButton.IsVisible = false;
            EmptyProducts.IsVisible = false;
            MoreButton.IsEnabled = false;
            try
            {
                if (!more)
                {
                    Items.Children.Clear();
                    MoreButton.IsVisible = false;
                }

                ApiResult<ProductListResponse> result = await _client.GetProductsAsync(
                    status, productType, 20, load.Cursor, load.Token);
                if (!_requests.IsCurrent(operation) || !_loads.IsCurrent(load))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = FlowUi.Error(result);
                    Message.IsVisible = true;
                    _retryMore = more;
                    RetryButton.IsVisible = true;
                    return;
                }

                List<(Image Photo, VerticalStackLayout Item, string Url)> covers = [];
                foreach (ProductListItemResponse product in result.Data.Items)
                {
                    if (!_loads.IsCurrent(load))
                    {
                        return;
                    }
                    VerticalStackLayout item = new VerticalStackLayout();
                    Grid content = new Grid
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
                                Source = product.ProductType == "digital"
                                    ? "icon_gamepad_buyer.png" : "icon_package_empty.png",
                                HeightRequest = 27,
                                WidthRequest = 27,
                                HorizontalOptions = LayoutOptions.Center,
                                VerticalOptions = LayoutOptions.Center
                            },
                            photoImage
                        }
                    };
                    content.Add(thumbnail, 0, 0);
                    VerticalStackLayout details = new VerticalStackLayout
                    {
                        Spacing = 3,
                        VerticalOptions = LayoutOptions.Center
                    };
                    details.Children.Add(new Label
                    {
                        Text = product.Title ?? "ลิงก์ใหม่ของคุณ",
                        FontSize = 13,
                        MaxLines = 2,
                        LineBreakMode = LineBreakMode.TailTruncation,
                        FontAttributes = FontAttributes.Bold
                    });
                    if (product.Status == "draft")
                    {
                        details.Children.Add(new Label
                        {
                            Text = "แบบร่าง · ยังไม่เผยแพร่",
                            FontSize = 11,
                            TextColor = Color.FromArgb("#79738C")
                        });
                    }
                    if (product.ItemPriceMinor.HasValue)
                    {
                        details.Children.Add(new Label
                        {
                            Text = FlowUi.Baht(product.ItemPriceMinor.Value),
                            FontSize = 12,
                            FontAttributes = FontAttributes.Bold,
                            TextColor = (Color)Application.Current!.Resources["Primary"]
                        });
                    }
                    details.Children.Add(new Label
                    {
                        Text = ProductStatusLabel(product.Status),
                        FontSize = 10,
                        TextColor = (Color)Application.Current!.Resources["Primary"],
                        BackgroundColor = Color.FromArgb("#F4F1F8"),
                        HorizontalOptions = LayoutOptions.Start,
                        Padding = new Thickness(5, 2)
                    });
                    content.Add(details, 1, 0);
                    content.Add(new Image
                    {
                        Source = "icon_chevron.png",
                        HeightRequest = 16,
                        WidthRequest = 16,
                        VerticalOptions = LayoutOptions.Center
                    }, 2, 0);
                    TapGestureRecognizer tap = new TapGestureRecognizer();
                    tap.Tapped += async (sender, args) =>
                    {
                        await Navigation.PushAsync(new ProductEditorPage(_client, product.Id),
                            VisualTransition.UsePlatformSlide);
                    };
                    content.GestureRecognizers.Add(tap);
                    item.Children.Add(content);
                    item.Children.Add(new BoxView
                    {
                        HeightRequest = 1,
                        Color = Color.FromArgb("#EBE7F2")
                    });
                    Items.Children.Add(item);
                    if (!string.IsNullOrEmpty(product.CoverPhotoUrl))
                    {
                        covers.Add((photoImage, item, product.CoverPhotoUrl));
                    }
                }

                _loads.Finish(load, result.Data.NextCursor, true);
                _retryMore = false;
                MoreButton.IsVisible = _loads.Cursor != null;
                EmptyProducts.IsVisible = Items.Children.Count == 0 && _loads.Cursor == null;
                if (_productType == "all" && StatusPicker.SelectedIndex == 0)
                {
                    EmptyHeading.Text = "เริ่มจากลิงก์แรกของคุณ";
                    EmptySubtitle.Text = "เพิ่มรูป ใส่ราคา แล้วส่งให้คนซื้อ";
                }
                else
                {
                    EmptyHeading.Text = "ยังไม่มีรายการในหมวดนี้";
                    EmptySubtitle.Text = "ลองเลือกประเภทหรือสถานะอื่น";
                }
                Message.Text = "";
                Message.IsVisible = false;
                Loading.IsRunning = false;
                Loading.IsVisible = false;
                MoreButton.IsEnabled = true;
                List<Task> coverTasks = [];
                foreach ((Image photo, VerticalStackLayout item, string url) in covers)
                {
                    coverTasks.Add(LoadCoverAsync(photo, item, url, operation));
                }
                await Task.WhenAll(coverTasks);
            }
            catch (OperationCanceledException) when (load.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_loads.IsCurrent(load))
                {
                    Message.Text = "โหลดสินค้าไม่สำเร็จ กรุณาลองอีกครั้ง";
                    Message.IsVisible = true;
                    _retryMore = more;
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

        private async Task LoadCoverAsync(Image photo, VerticalStackLayout item,
            string url, PageRequestLease operation)
        {
            try
            {
                ApiResult<PhotoBytesResponse> cover = await _client.GetPhotoBytesAsync(
                    url, operation.Token);
                if (!_requests.IsCurrent(operation) || !Items.Children.Contains(item))
                {
                    return;
                }
                if (cover.IsSuccess && cover.Data != null)
                {
                    byte[] bytes = cover.Data.Bytes;
                    photo.Source = ImageSource.FromStream(() =>
                    {
                        return new MemoryStream(bytes, false);
                    });
                    photo.IsVisible = true;
                }
                else
                {
                    Message.Text = "บางรูปโหลดไม่สำเร็จ";
                    Message.IsVisible = true;
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    "Product cover fetch failed: {0}", ex.GetType().FullName);
                if (_requests.IsCurrent(operation) && Items.Children.Contains(item))
                {
                    Message.Text = "บางรูปโหลดไม่สำเร็จ";
                    Message.IsVisible = true;
                }
            }
        }

        private static string ProductStatusLabel(string status)
        {
            return status switch
            {
                "draft" => "แก้ไขต่อ",
                "active" => "กำลังขาย",
                "reserved" => "จองแล้ว",
                "sold" => "ขายแล้ว",
                "archived" => "เก็บถาวร",
                _ => status
            };
        }

        private void UpdateTypeChips()
        {
            Button[] buttons = [AllTypeButton, PhysicalTypeButton, DigitalTypeButton];
            string[] values = ["all", "physical", "digital"];
            for (int index = 0; index < buttons.Length; index++)
            {
                bool selected = _productType == values[index];
                buttons[index].BackgroundColor = selected
                    ? Color.FromArgb("#3629B7") : Color.FromArgb("#F5F3F9");
                buttons[index].TextColor = selected
                    ? Colors.White : Color.FromArgb("#6B6279");
                if (index == 1)
                {
                    buttons[index].ImageSource = selected
                        ? "icon_package_filter_selected.png" : "icon_package_filter.png";
                }
                else if (index == 2)
                {
                    buttons[index].ImageSource = selected
                        ? "icon_gamepad_filter_selected.png" : "icon_gamepad_filter.png";
                }
            }
        }

        private async Task SelectTypeAsync(string productType)
        {
            _productType = productType;
            UpdateTypeChips();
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

        private async void OnTabRequested(object? sender, MainTab tab)
        {
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            if (tab == MainTab.Home)
            {
                await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
            }
            else if (tab == MainTab.Orders)
            {
                Navigation.InsertPageBefore(new OrdersPage(_client, sellerFirst: true), this);
                await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
            }
            else if (tab == MainTab.Account && mainPage != null)
            {
                await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
                await mainPage.OpenAccountTabAsync();
            }
        }

        private async void OnFilterChanged(object? sender, EventArgs e)
        {
            if (_active)
            {
                await LoadAsync(false);
            }
        }

        private async void OnRefreshClicked(object? sender, EventArgs e)
        {
            await LoadAsync(_retryMore);
        }

        private async void OnMoreClicked(object? sender, EventArgs e)
        {
            if (_loads.Cursor != null && !_loads.IsBusy)
            {
                await LoadAsync(true);
            }
        }

        private async void OnCreateClicked(object? sender, EventArgs e)
        {
            await ChooseProductTypeAsync();
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
        }

        private async Task<bool> ChooseProductTypeAsync()
        {
            if (_choosing || _loads.IsBusy)
            {
                return true;
            }

            _choosing = true;
            try
            {
                await Navigation.PushAsync(new ProductTypeChooserPage(_client),
                    VisualTransition.UsePlatformSlide);
                return true;
            }
            finally
            {
                _choosing = false;
            }
        }
    }
}
