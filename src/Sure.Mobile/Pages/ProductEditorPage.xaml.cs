using Sure.Mobile.Core;
using System.Text;

namespace Sure.Mobile.Pages
{
    public partial class ProductEditorPage : ContentPage
    {
        private readonly SureApiClient _client;
        private readonly Guid _productId;
        private readonly PageRequestLifetime _requests = new PageRequestLifetime();
        private readonly VisualTransition _stepTransition = new VisualTransition();
        private ProductResponse? _product;
        private ProductShareLink? _shareLink;
        private ProductEditFields? _baseline;
        private readonly Dictionary<Guid, CheckBox> _defectSelections = [];
        private readonly Dictionary<Guid, Entry> _captionEntries = [];
        private CancellationTokenSource? _gameSearchCancellation;
        private Guid? _selectedGameId;
        private bool _suppressGameSearch;
        private bool _busy;
        private int _step;

        public ProductEditorPage(SureApiClient client, Guid productId)
        {
            _client = client;
            _productId = productId;
            InitializeComponent();
            ShowStep(0);
#if DEBUG
            DevBanner.IsVisible = true;
#endif
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            _requests.Activate();
            _busy = false;
            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            EditorModeControl.IsVisible = mainPage?.CanSwitchMode == true;
            if (_product == null || !HasUnsavedChanges())
            {
                await ReloadAsync();
            }
            else
            {
                Message.Text = "ยังมีข้อมูลที่ไม่ได้บันทึก กรุณาบันทึกหรือเลือกโหลดข้อมูลล่าสุด";
            }
        }

        protected override void OnDisappearing()
        {
            _gameSearchCancellation?.Cancel();
            _gameSearchCancellation?.Dispose();
            _gameSearchCancellation = null;
            ClearPrivateDraft();
            _requests.Deactivate();
            _busy = false;
            Loading.IsVisible = false;
            Loading.IsRunning = false;
            base.OnDisappearing();
        }

        public void ClearPrivateDraft()
        {
            DeliveryContentEditor.Text = "";
        }

        private async Task ReloadAsync()
        {
            if (_busy)
            {
                return;
            }

            PageRequestLease operation = Begin("");
            try
            {
                ApiResult<ProductResponse> result = await _client.GetProductAsync(_productId, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = FlowUi.Error(result);
                    return;
                }

                await RenderAsync(result.Data, operation);
                Message.Text = "";
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (_requests.IsCurrent(operation))
                {
                    Message.Text = "โหลดสินค้าไม่สำเร็จ กรุณาลองอีกครั้ง";
                }
            }
            finally
            {
                End(operation);
            }
        }

        private async Task RenderAsync(ProductResponse product, PageRequestLease operation)
        {
            _product = product;
            _baseline = ProductEditFields.FromProduct(product);
            bool digital = product.ProductType == "digital";
            PhysicalTypeCard.BackgroundColor = digital
                ? Color.FromArgb("#F9F7FD") : Color.FromArgb("#3629B7");
            DigitalTypeCard.BackgroundColor = digital
                ? Color.FromArgb("#3629B7") : Color.FromArgb("#F9F7FD");
            PhysicalTypeIcon.Source = ImageSource.FromFile(digital
                ? "icon_package_filter.png" : "icon_package_filter_selected.png");
            DigitalTypeIcon.Source = ImageSource.FromFile(digital
                ? "icon_gamepad_filter_selected.png" : "icon_gamepad_filter.png");
            PhysicalTypeCard.Stroke = new SolidColorBrush(Color.FromArgb(
                digital ? "#E6E1F0" : "#3629B7"));
            DigitalTypeCard.Stroke = new SolidColorBrush(Color.FromArgb(
                digital ? "#3629B7" : "#E6E1F0"));
            PhysicalTypeLabel.TextColor = Color.FromArgb(digital ? "#756B86" : "#FFFFFF");
            DigitalTypeLabel.TextColor = Color.FromArgb(digital ? "#FFFFFF" : "#756B86");
            SemanticProperties.SetDescription(ProductTypeSummary,
                digital ? "ประเภทสินค้า ดิจิทัล เปลี่ยนประเภทไม่ได้ในรายการนี้"
                        : "ประเภทสินค้า สิ่งของ เปลี่ยนประเภทไม่ได้ในรายการนี้");
            PhysicalPhotos.IsVisible = !digital;
            PriceDigitalIcon.IsVisible = digital;
            PreviewDigitalVisual.IsVisible = digital;
            PhysicalCondition.IsVisible = !digital;
            PhysicalDefectsHint.IsVisible = !digital;
            DigitalDetailsPanel.IsVisible = digital;
            DigitalDeliveryPanel.IsVisible = digital;
            ShippingPriceField.IsVisible = !digital;
            DigitalPriceNote.IsVisible = digital;
            PriceFields.ColumnDefinitions[0].Width = digital ? GridLength.Star : new GridLength(1, GridUnitType.Star);
            PriceFields.ColumnDefinitions[1].Width = digital ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            _suppressGameSearch = true;
            DigitalCategoryPicker.SelectedIndex = product.DigitalDetails?.DigitalCategory switch
            {
                "game_account" => 0,
                "game_item" => 1,
                "digital_code" => 2,
                _ => -1
            };
            _selectedGameId = product.DigitalDetails?.GameId;
            GameSearchEntry.Text = product.DigitalDetails?.GameName ?? "";
            GameSelectedLabel.Text = _selectedGameId.HasValue
                ? $"เลือกเกมแล้ว: {product.DigitalDetails?.GameName}" : "";
            GameSelector.IsVisible = digital && DigitalCategoryPicker.SelectedIndex != 2;
            GameResults.Children.Clear();
            GameSearchMessage.Text = "";
            AddGameButton.IsVisible = false;
            RetryGameSearchButton.IsVisible = false;
            DeliveryContentEditor.Text = "";
            DeliveryStatus.IsVisible = false;
            DeliverySavedLabel.Text = product.DigitalDeliveryDraft?.HasContent == true
                ? $"บันทึกข้อมูลแล้ว · เวอร์ชัน {product.DigitalDeliveryDraft.PayloadVersion} · " +
                  FlowUi.ThaiTime(product.DigitalDeliveryDraft.UpdatedAt)
                : "ยังไม่ได้บันทึกข้อมูล";
            SaveDeliveryButton.IsEnabled = digital &&
                (product.Status == "draft" || product.Status == "active");
            _suppressGameSearch = false;
            Editor.IsVisible = true;
            RevisionLabel.Text = $"สถานะ {product.Status} · revision {product.Revision}";
            TitleEntry.Text = product.Title;
            DescriptionEntry.Text = product.Description;
            ConditionPicker.SelectedIndex = product.Condition switch
            {
                "like_new" => 0,
                "good" => 1,
                "fair" => 2,
                _ => -1
            };
            DefectsPicker.SelectedIndex = product.HasDefects switch
            {
                true => 2,
                false => 1,
                null => 0
            };
            DefectsEntry.Text = product.DefectsDescription;
            DefectsFrame.IsVisible = product.HasDefects == true;
            PriceEntry.Text = product.ItemPriceMinor.HasValue
                ? MoneyAmount.FormatBaht(product.ItemPriceMinor.Value) : "";
            ShippingEntry.Text = digital ? "0.00" : product.ShippingFeeMinor.HasValue
                ? MoneyAmount.FormatBaht(product.ShippingFeeMinor.Value) : "";
            ProductShareLink.TryCreate(product.ShareUrl, out _shareLink);
            ShowShareLink();
            bool editable = product.Status == "draft" || product.Status == "active";
            SaveButton.IsEnabled = editable;
            PickPhotoButton.IsEnabled = editable && !digital;
            PickFileButton.IsEnabled = editable && !digital;
            UploadZone.IsEnabled = editable && !digital;
            PublishButton.IsEnabled = editable;
            PhotoCountLabel.Text = $"{product.Photos.Length} / 6";
            UploadZone.IsVisible = product.Photos.Length == 0;
            UploadActions.IsVisible = product.Photos.Length > 0;
            CoverFrame.IsVisible = product.Photos.Length > 0;
            PhotoToolsButton.IsVisible = product.Photos.Length > 0;
            CoverPhoto.Children.Clear();
            PhotoThumbnails.Children.Clear();
            InspectionLabel.Text = digital
                ? $"ตรวจรับ {product.InspectionHours} ชั่วโมงหลังผู้ซื้อเปิดข้อมูลครั้งแรก"
                : $"ตรวจรับ {product.InspectionHours} ชั่วโมง หลังขนส่งยืนยันส่งถึง";
            PricePhoto.Children.Clear();
            PhotoLoader.Children.Clear();
            PhotoResponse[] photos = product.Photos.OrderBy(photo => photo.SortOrder).ToArray();
            Dictionary<Guid, ImageSource?> photoSources = new Dictionary<Guid, ImageSource?>();
            PreviewTitle.Text = product.Title ?? "ยังไม่มีชื่อสินค้า";
            PreviewPrice.Text = product.ItemPriceMinor.HasValue
                ? FlowUi.Baht(product.ItemPriceMinor.Value) : "ยังไม่กำหนดราคา";
            PreviewSeller.Text = $"ผู้ขาย {product.Seller.DisplayName} · {product.Seller.VerificationStatus}";
            PreviewDefects.Text = product.HasDefects == true
                ? $"มีตำหนิ · {product.DefectsDescription}" : "ไม่มีตำหนิที่แจ้ง";
            PreviewDescription.Text = product.Description ?? "";
            PreviewTerms.Text = digital
                ? $"ตรวจรับ {product.InspectionHours} ชั่วโมงหลังผู้ซื้อเปิดข้อมูลครั้งแรก"
                : $"ตรวจรับ {product.InspectionHours} ชั่วโมงหลังขนส่งยืนยันส่งถึง";
            PreviewPhotoCount.Text = digital
                ? "สินค้าดิจิทัล · ไม่มีรูปสินค้า"
                : $"{product.Photos.Length} รูป";
            foreach (PhotoResponse photo in photos)
            {
                PhotoLoader.Children.Clear();
                await FlowUi.AddPhotoAsync(PhotoLoader, _client, photo.Url, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                photoSources[photo.Id] = (PhotoLoader.Children.LastOrDefault() as Image)?.Source;
            }
            PhotoLoader.Children.Clear();
            BuildPreviewGallery(photos, photoSources);
            if (photos.Length > 0)
            {
                ImageSource? coverSource = photoSources[photos[0].Id];
                AddRenderedPhoto(PricePhoto, coverSource, 104);
                AddRenderedPhoto(CoverPhoto, coverSource, 210);
            }
            UpdatePriceAmounts();
            PhotoItems.Children.Clear();
            _defectSelections.Clear();
            _captionEntries.Clear();
            foreach (PhotoResponse photo in photos)
            {
                ImageSource? source = photoSources[photo.Id];
                AddRenderedPhoto(PhotoThumbnails, source, 52, 52);
                VerticalStackLayout card = new VerticalStackLayout { Spacing = 6 };
                PhotoItems.Children.Add(card);
                AddRenderedPhoto(card, source, 190, null, Aspect.AspectFit);
                Entry caption = new Entry
                {
                    Text = photo.Caption,
                    Placeholder = "คำบรรยายรูป",
                    MaxLength = _client.Bootstrap?.Limits.MaxCaptionLength ?? 100,
                    IsEnabled = editable
                };
                _captionEntries.Add(photo.Id, caption);
                card.Children.Add(new Border
                {
                    Style = (Style)Resources["FieldFrame"],
                    Content = caption
                });
                card.Children.Add(new Label
                {
                    Text = photo.IsDefect ? "รูปตำหนิ" : "รูปทั่วไป",
                    Style = (Style)Application.Current!.Resources["SubtitleStyle"]
                });
                CheckBox defect = new CheckBox
                {
                    IsChecked = photo.IsDefect,
                    IsEnabled = editable
                };
                _defectSelections.Add(photo.Id, defect);
                card.Children.Add(new HorizontalStackLayout
                {
                    Children =
                    {
                        defect,
                        new Label { Text = "รูปตำหนิ (บันทึกพร้อมรายละเอียดสินค้า)",
                            VerticalOptions = LayoutOptions.Center }
                    }
                });
                if (!editable)
                {
                    continue;
                }
                Button saveCaption = Secondary("บันทึกคำบรรยายรูป");
                saveCaption.Clicked += async (sender, args) =>
                {
                    await MutatePhotoAsync((revision, token) =>
                        _client.UpdatePhotoAsync(_productId, photo.Id, revision,
                            string.IsNullOrWhiteSpace(caption.Text) ? null : caption.Text.Trim(),
                            photo.IsDefect, token), photo.Id);
                };
                card.Children.Add(saveCaption);
                Button moveUp = Secondary("เลื่อนรูปขึ้น");
                moveUp.IsEnabled = photo.SortOrder > 0;
                moveUp.Clicked += async (sender, args) =>
                {
                    Guid[] ids = photos.Select(item => item.Id).ToArray();
                    int index = Array.IndexOf(ids, photo.Id);
                    (ids[index - 1], ids[index]) = (ids[index], ids[index - 1]);
                    await MutatePhotoAsync((revision, token) =>
                        _client.ReorderPhotosAsync(_productId, revision, ids, token));
                };
                card.Children.Add(moveUp);
                Button remove = Secondary("ลบรูปนี้");
                remove.Clicked += async (sender, args) =>
                {
                    bool confirm = await DisplayAlertAsync("ลบรูป", "ลบรูปออกจากรายการปัจจุบัน?", "ลบ", "ยกเลิก");
                    if (confirm)
                    {
                        await MutatePhotoAsync((revision, token) =>
                            _client.DeletePhotoAsync(_productId, photo.Id, revision, token));
                    }
                };
                card.Children.Add(remove);
            }
            UpdatePriceSummary();
            ShowStep(_step);
        }

        private void BuildPreviewGallery(
            PhotoResponse[] photos, IReadOnlyDictionary<Guid, ImageSource?> photoSources)
        {
            PreviewPhotos.Children.Clear();
            PreviewThumbnailStrip.Children.Clear();
            PreviewPhotos.IsVisible = photos.Length > 0;
            PreviewThumbnailStrip.IsVisible = photos.Length > 3;
            foreach (PhotoResponse photo in photos.Take(3))
            {
                int index = Array.IndexOf(photos, photo);
                ImageSource? source = photoSources[photo.Id];
                View visual = AddRenderedPhoto(PreviewPhotos, source, 238);
                if (index == 0)
                {
                    Grid.SetRowSpan(visual, 2);
                    if (photos.Length == 1)
                    {
                        Grid.SetColumnSpan(visual, 2);
                    }
                }
                else
                {
                    Grid.SetColumn(visual, 1);
                    if (photos.Length == 2)
                    {
                        Grid.SetRowSpan(visual, 2);
                    }
                    else
                    {
                        Grid.SetRow(visual, index - 1);
                    }
                }
                if (visual is Image image)
                {
                    image.HeightRequest = index == 0 || photos.Length == 2 ? 238 : 117;
                }
            }
            foreach (PhotoResponse photo in photos.Skip(3))
            {
                AddRenderedPhoto(PreviewThumbnailStrip, photoSources[photo.Id], 52, 52);
            }
        }

        private static View AddRenderedPhoto(
            Layout parent, ImageSource? source, double height, double? width = null,
            Aspect aspect = Aspect.AspectFill)
        {
            if (source == null)
            {
                Label unavailable = new Label
                {
                    Text = "ไม่สามารถแสดงรูปนี้ได้",
                    TextColor = (Color)Application.Current!.Resources["Error"]
                };
                parent.Children.Add(unavailable);
                return unavailable;
            }
            Image image = new Image
            {
                Source = source,
                HeightRequest = height,
                Aspect = aspect
            };
            if (width.HasValue)
            {
                image.WidthRequest = width.Value;
            }
            SemanticProperties.SetDescription(image, "รูปสินค้า");
            parent.Children.Add(image);
            return image;
        }

        private static Button Secondary(string label)
        {
            return new Button
            {
                Text = label,
                Style = (Style)Application.Current!.Resources["SecondaryButtonStyle"]
            };
        }

        private async Task MutatePhotoAsync(
            Func<int, CancellationToken, Task<ApiResult<PhotoMutationResponse>>> mutation,
            Guid? savingCaptionId = null)
        {
            if (_busy || _product == null)
            {
                return;
            }
            if (!await ConfirmDiscardAsync(savingCaptionId))
            {
                return;
            }
            PageRequestLease operation = Begin("กำลังบันทึกรูป...");
            try
            {
                ApiResult<PhotoMutationResponse> result = await mutation(_product.Revision, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (!result.IsSuccess)
                {
                    Message.Text = FlowUi.Error(result);
                    await ProductScroll.ScrollToAsync(0, 0, false);
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return;
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                Message.Text = "ไม่สามารถบันทึกรูปได้ กรุณาลองอีกครั้ง";
                return;
            }
            finally
            {
                End(operation);
            }
            await ReloadAsync();
        }

        private async void OnReloadClicked(object? sender, EventArgs e)
        {
            if (await ConfirmDiscardAsync())
            {
                await ReloadAsync();
            }
        }

        private async void OnSaveClicked(object? sender, EventArgs e)
        {
            await SaveAsync();
        }

        private async Task<bool> SaveAsync()
        {
            if (_busy || _product == null)
            {
                return false;
            }
            if (!string.IsNullOrEmpty(DeliveryContentEditor.Text))
            {
                ShowStep(0);
                Message.Text = "กรุณาบันทึกข้อมูลส่งมอบส่วนตัวก่อนบันทึกสินค้า โดยใช้ปุ่มบันทึกในช่องข้อมูลส่งมอบ";
                DeliveryStatus.Text = "กรุณาบันทึกข้อมูลส่งมอบส่วนตัวก่อน";
                DeliveryStatus.TextColor = (Color)Application.Current!.Resources["Error"];
                DeliveryStatus.IsVisible = true;
                return false;
            }
            if (_baseline != null &&
                _captionEntries.Any(entry => _baseline.Captions.TryGetValue(entry.Key, out string? original) &&
                    (entry.Value.Text?.Trim() ?? "") != (original?.Trim() ?? "")) &&
                !await DisplayAlertAsync("คำบรรยายที่ยังไม่บันทึก",
                    "การบันทึกข้อมูลสินค้าจะโหลดรูปใหม่และทิ้งคำบรรยายรูปที่ยังไม่บันทึก ดำเนินการต่อ?",
                    "ทิ้งคำบรรยาย", "กลับไปบันทึกรูป"))
            {
                return false;
            }
            long? price;
            long? shipping;
            try
            {
                price = string.IsNullOrWhiteSpace(PriceEntry.Text)
                    ? null : MoneyAmount.ParseMinor(PriceEntry.Text);
                shipping = string.IsNullOrWhiteSpace(ShippingEntry.Text)
                    ? null : MoneyAmount.ParseNonNegativeMinor(ShippingEntry.Text);
            }
            catch (FormatException ex)
            {
                Message.Text = ex.Message;
                await ProductScroll.ScrollToAsync(0, 0, false);
                return false;
            }

            bool? hasDefects = DefectsPicker.SelectedIndex switch
            {
                1 => false,
                2 => true,
                _ => null
            };
            ProductUpdateRequest update = new ProductUpdateRequest
            {
                ExpectedRevision = _product.Revision,
                Title = EmptyToNull(TitleEntry.Text),
                Description = EmptyToNull(DescriptionEntry.Text),
                Condition = ConditionPicker.SelectedIndex switch
                {
                    0 => "like_new",
                    1 => "good",
                    2 => "fair",
                    _ => null
                },
                HasDefects = hasDefects,
                DefectsDescription = hasDefects == true ? EmptyToNull(DefectsEntry.Text) : null,
                DefectPhotoIds = hasDefects == true
                    ? _defectSelections.Where(selection => selection.Value.IsChecked)
                        .Select(selection => selection.Key).ToArray()
                    : [],
                ItemPriceMinor = price,
                ShippingFeeMinor = _product.ProductType == "digital" ? 0 : shipping,
                ProductType = _product.ProductType,
                DigitalDetails = _product.ProductType == "digital"
                    ? new DigitalDetailsRequest
                    {
                        DigitalCategory = DigitalCategoryPicker.SelectedIndex switch
                        {
                            0 => "game_account",
                            1 => "game_item",
                            2 => "digital_code",
                            _ => null
                        },
                        GameId = DigitalCategoryPicker.SelectedIndex == 2 ? null : _selectedGameId
                    }
                    : null
            };
            if (_product.ProductType == "digital")
            {
                update.Condition = null;
                update.DefectPhotoIds = [];
            }
            PageRequestLease operation = Begin("กำลังบันทึกข้อมูล...");
            try
            {
                ApiResult<ProductResponse> result = await _client.UpdateProductAsync(
                    _productId, update, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return false;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = FlowUi.Error(result);
                    await ProductScroll.ScrollToAsync(0, 0, false);
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return false;
                }
                await RenderAsync(result.Data, operation);
                Message.Text = "บันทึกแล้ว";
                return true;
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception)
            {
                Message.Text = "บันทึกไม่สำเร็จ กรุณาโหลดข้อมูลล่าสุดก่อนลองอีกครั้ง";
                return false;
            }
            finally
            {
                End(operation);
            }
        }

        private static string? EmptyToNull(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private async void OnPickPhotoClicked(object? sender, EventArgs e)
        {
            if (_product == null || (_product.Status != "draft" && _product.Status != "active"))
            {
                return;
            }
            try
            {
                IReadOnlyList<FileResult> files = await MediaPicker.Default.PickPhotosAsync();
                foreach (FileResult file in files)
                {
                    await UploadAsync(file);
                }
            }
            catch (Exception)
            {
                Message.Text = "ไม่สามารถเลือกรูปได้ กรุณาตรวจสอบสิทธิ์เข้าถึงรูป";
            }
        }

        private async void OnPickFileClicked(object? sender, EventArgs e)
        {
            if (_product == null || (_product.Status != "draft" && _product.Status != "active"))
            {
                return;
            }
            try
            {
                FileResult? file = await FilePicker.Default.PickAsync(new PickOptions
                {
                    FileTypes = FilePickerFileType.Images,
                    PickerTitle = "เลือกรูปสินค้า"
                });
                await UploadAsync(file);
            }
            catch (Exception)
            {
                Message.Text = "ไม่สามารถเลือกไฟล์ได้ กรุณาลองอีกครั้ง";
            }
        }

        private async Task UploadAsync(FileResult? file)
        {
            if (_busy || _product == null || file == null ||
                (_product.Status != "draft" && _product.Status != "active"))
            {
                return;
            }
            string mime = file.ContentType?.ToLowerInvariant() ?? "";
            if (mime != "image/jpeg" && mime != "image/png" && mime != "image/webp")
            {
                Message.Text = "รองรับเฉพาะ JPEG, PNG และ WebP";
                return;
            }
            if (!await ConfirmDiscardAsync())
            {
                return;
            }

            PageRequestLease operation = Begin("กำลังอัปโหลดรูป...");
            try
            {
                await using Stream input = await file.OpenReadAsync();
                using MemoryStream data = new MemoryStream();
                byte[] buffer = new byte[8192];
                int count;
                int maxBytes = Math.Min(10 * 1024 * 1024,
                    _client.Bootstrap?.Limits.MaxPhotoBytes ?? 10 * 1024 * 1024);
                while ((count = await input.ReadAsync(buffer, operation.Token)) > 0)
                {
                    if (data.Length + count > maxBytes)
                    {
                        Message.Text = "รูปใหญ่เกินขนาดที่ระบบอนุญาต";
                        return;
                    }
                    data.Write(buffer, 0, count);
                }
                data.Position = 0;
                ApiResult<PhotoMutationResponse> result = await _client.UploadPhotoAsync(
                    _productId, _product.Revision, data, file.FileName, mime, null, false, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (!result.IsSuccess)
                {
                    Message.Text = FlowUi.Error(result);
                    await ProductScroll.ScrollToAsync(0, 0, false);
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return;
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                Message.Text = "อัปโหลดไม่สำเร็จ กรุณาโหลดข้อมูลล่าสุดก่อนลองอีกครั้ง";
                return;
            }
            finally
            {
                End(operation);
            }
            await ReloadAsync();
        }

        private async void OnPublishClicked(object? sender, EventArgs e)
        {
            if (_busy || _product == null)
            {
                return;
            }
            if (!string.IsNullOrEmpty(DeliveryContentEditor.Text))
            {
                ShowStep(0);
                Message.Text = "กรุณาบันทึกข้อมูลส่งมอบส่วนตัวก่อนสร้างลิงก์";
                DeliveryStatus.Text = Message.Text;
                DeliveryStatus.TextColor = (Color)Application.Current!.Resources["Error"];
                DeliveryStatus.IsVisible = true;
                return;
            }
            if (HasUnsavedChanges())
            {
                Message.Text = "กรุณาบันทึกข้อมูลและคำบรรยายรูปก่อนสร้างลิงก์";
                await ProductScroll.ScrollToAsync(0, 0, false);
                return;
            }
            PageRequestLease operation = Begin("กำลังสร้างลิงก์...");
            bool published = false;
            try
            {
                ApiResult<PublishResponse> result = await _client.PublishProductAsync(
                    _productId, _product.Revision, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }
                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = FlowUi.Error(result);
                    await ProductScroll.ScrollToAsync(0, 0, false);
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return;
                }
                _product.Revision = result.Data.Revision;
                _product.Status = result.Data.Status;
                published = true;
                if (!ProductShareLink.TryCreate(result.Data.ShareUrl, out _shareLink))
                {
                    Message.Text = "ระบบคืนลิงก์สินค้าที่ไม่รองรับ กรุณาโหลดข้อมูลใหม่";
                }
                else
                {
                    ShowShareLink();
                    Message.Text = result.Data.CanCheckout
                        ? "สร้างลิงก์แล้ว · ผู้ซื้อสามารถสั่งซื้อได้"
                        : $"สร้างลิงก์แล้ว แต่ยังซื้อไม่ได้ (รหัส {result.Data.CheckoutBlockCode})";
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                Message.Text = "สร้างลิงก์ไม่สำเร็จ กรุณาโหลดข้อมูลล่าสุดก่อนลองอีกครั้ง";
            }
            finally
            {
                End(operation);
            }
            if (published)
            {
                string publishNotice = Message.Text;
                await ReloadAsync();
                if (_requests.IsCurrent(operation) && _shareLink != null)
                {
                    if (string.IsNullOrEmpty(Message.Text))
                    {
                        Message.Text = publishNotice;
                    }
                    ShowStep(3);
                }
            }
        }

        private async void OnViewDealClicked(object? sender, EventArgs e)
        {
            if (_shareLink != null)
            {
                await Navigation.PushAsync(new DealPage(_client, _shareLink.Url),
                    VisualTransition.UsePlatformSlide);
            }
        }

        private void ShowShareLink()
        {
            ShareLabel.Text = _shareLink == null ? "" : $"ลิงก์สินค้า: {_shareLink.Url}";
            LocalhostWarning.IsVisible = _shareLink?.Url.Contains("localhost", StringComparison.OrdinalIgnoreCase) == true;
            ShareStep.IsEnabled = _shareLink != null;
            ExistingLinkButton.IsVisible = _shareLink != null;
            ViewShareButton.IsVisible = _shareLink != null;
        }

        private void ShowStep(int step)
        {
            bool changed = _step != step;
            _step = step;
            ProductStep.IsVisible = step == 0;
            PriceStep.IsVisible = step == 1;
            PreviewStep.IsVisible = step == 2 || step == 3;
            ShareStep.IsVisible = step == 3;
            ShareOverlay.IsVisible = step == 3 && _shareLink != null;
            Stepper.IsVisible = step < 2;
            HeaderTitle.Text = step switch
            {
                0 => "สร้างลิงก์ขาย",
                1 => "ราคาขาย",
                2 => "ตัวอย่างลิงก์ขาย",
                _ => "ลิงก์สินค้าของคุณ"
            };
            ProductDot.BackgroundColor = Color.FromArgb(step == 0 ? "#3629B7" : "#F0EDFB");
            PriceDot.BackgroundColor = Color.FromArgb(step == 1 ? "#3629B7" : "#F0EDFB");
            ProductStepLabel.TextColor = Color.FromArgb(step == 0 ? "#3629B7" : "#73717E");
            PriceStepLabel.TextColor = Color.FromArgb(step == 1 ? "#3629B7" : "#73717E");
            PriceDotText.TextColor = Color.FromArgb(step == 1 ? "#FFFFFF" : "#73717E");
            NextButton.IsVisible = step == 0 && Editor.IsVisible;
            PreviewButton.IsVisible = step == 1 && Editor.IsVisible;
            PublishButton.IsVisible = step == 2 && Editor.IsVisible;
            _ = ProductScroll.ScrollToAsync(0, 0, false);
            if (changed && Handler != null)
            {
                VisualElement panel = step switch
                {
                    0 => ProductStep,
                    1 => PriceStep,
                    _ => PreviewStep
                };
                NativeMotion.Enter(panel, _stepTransition);
            }
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            if (_step > 0)
            {
                ShowStep(_step == 3 ? 2 : _step - 1);
                return;
            }
            if (await ConfirmDiscardAsync())
            {
                await Navigation.PopAsync(VisualTransition.UsePlatformSlide);
            }
        }

        protected override bool OnBackButtonPressed()
        {
            OnBackClicked(this, EventArgs.Empty);
            return true;
        }

        private void OnNextClicked(object? sender, EventArgs e)
        {
            UpdatePriceSummary();
            ShowStep(1);
        }

        private void UpdatePriceSummary()
        {
            PriceProductTitle.Text = string.IsNullOrWhiteSpace(TitleEntry.Text)
                ? "ยังไม่มีชื่อสินค้า" : TitleEntry.Text.Trim();
            PriceCondition.Text = _product?.ProductType == "digital"
                ? DigitalCategoryPicker.SelectedItem?.ToString() ?? "สินค้าดิจิทัล"
                : ConditionPicker.SelectedItem?.ToString() ?? "ยังไม่ระบุสภาพ";
            PriceDraftNotice.IsVisible = HasUnsavedChanges();
        }

        private void OnProductFieldChanged(object? sender, TextChangedEventArgs e)
        {
            if (_product != null)
            {
                UpdatePriceSummary();
            }
        }

        private void OnConditionChanged(object? sender, EventArgs e)
        {
            if (_product != null)
            {
                UpdatePriceSummary();
            }
        }

        private async void OnModeClicked(object? sender, EventArgs e)
        {
            if (_busy)
            {
                return;
            }

            MainPage? mainPage = Navigation.NavigationStack.OfType<MainPage>().FirstOrDefault();
            if (mainPage == null || !mainPage.CanSwitchMode)
            {
                Message.Text = "กลับสู่หน้าหลักเพื่อสลับโหมด";
                return;
            }

            EditorModeControl.IsEnabled = false;
            try
            {
                if (!await ConfirmDiscardAsync())
                {
                    return;
                }

                await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);
                await mainPage.SwitchModeFromNavigationAsync();
            }
            finally
            {
                EditorModeControl.IsEnabled = true;
            }
        }

        private void OnHeaderBackTapped(object? sender, TappedEventArgs e)
        {
            OnBackClicked(sender, e);
        }

        private void OnCloseShareTapped(object? sender, TappedEventArgs e)
        {
            ShowStep(2);
        }

        private void OnCloseShareClicked(object? sender, EventArgs e)
        {
            ShowStep(2);
        }

        private void OnEditProductClicked(object? sender, EventArgs e)
        {
            ShowStep(0);
        }

        private void OnViewShareClicked(object? sender, EventArgs e)
        {
            if (_shareLink != null)
            {
                ShowStep(3);
            }
        }

        private async void OnSaveAndPreviewClicked(object? sender, EventArgs e)
        {
            if (_product == null)
            {
                return;
            }
            if (HasUnsavedChanges() && !await SaveAsync())
            {
                return;
            }
            ShowStep(2);
        }

        private void OnDefectsChanged(object? sender, EventArgs e)
        {
            DefectsFrame.IsVisible = DefectsPicker.SelectedIndex == 2;
        }

        private void OnDigitalCategoryChanged(object? sender, EventArgs e)
        {
            GameSelector.IsVisible = DigitalCategoryPicker.SelectedIndex != 2;
            if (DigitalCategoryPicker.SelectedIndex == 2)
            {
                _selectedGameId = null;
                GameSelectedLabel.Text = "";
            }
        }

        private async void OnGameSearchChanged(object? sender, TextChangedEventArgs e)
        {
            if (_suppressGameSearch)
            {
                return;
            }

            _selectedGameId = null;
            GameSelectedLabel.Text = "";
            await SearchGamesAsync();
        }

        private async void OnRetryGameSearchClicked(object? sender, EventArgs e)
        {
            await SearchGamesAsync();
        }

        private async Task SearchGamesAsync()
        {
            _gameSearchCancellation?.Cancel();
            _gameSearchCancellation?.Dispose();
            _gameSearchCancellation = null;
            GameResults.Children.Clear();
            AddGameButton.IsVisible = false;
            RetryGameSearchButton.IsVisible = false;
            GameSearchMessage.Text = "";

            string query = GameSearchEntry.Text?.Trim() ?? "";
            if (query.Length == 0 || _client.Bootstrap == null)
            {
                return;
            }

            int limit = _client.Bootstrap.Limits.MaxGameNameLength;
            if (limit < 1 || query.EnumerateRunes().Count() > limit)
            {
                GameSearchMessage.Text = "ชื่อเกมยาวเกินจำนวนที่ระบบอนุญาต";
                return;
            }

            PageRequestLease lease = _requests.Capture();
            CancellationTokenSource search = CancellationTokenSource.CreateLinkedTokenSource(lease.Token);
            _gameSearchCancellation = search;
            GameSearchLoading.IsVisible = true;
            GameSearchLoading.IsRunning = true;
            try
            {
                await Task.Delay(250, search.Token);
                ApiResult<GameListResponse> result = await _client.GetGamesAsync(
                    query, 20, null, search.Token);
                if (search.IsCancellationRequested || !_requests.IsCurrent(lease))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    GameSearchMessage.Text = FlowUi.Error(result);
                    RetryGameSearchButton.IsVisible = true;
                    return;
                }

                foreach (GameResponse game in result.Data.Items)
                {
                    Button option = new Button
                    {
                        Text = game.Name,
                        Style = (Style)Application.Current!.Resources["TextButtonStyle"],
                        HorizontalOptions = LayoutOptions.Fill
                    };
                    option.Clicked += (source, args) =>
                    {
                        _selectedGameId = game.Id;
                        _suppressGameSearch = true;
                        GameSearchEntry.Text = game.Name;
                        _suppressGameSearch = false;
                        GameSelectedLabel.Text = $"เลือกเกมแล้ว: {game.Name}";
                        GameResults.Children.Clear();
                        AddGameButton.IsVisible = false;
                    };
                    GameResults.Children.Add(option);
                }

                bool exactMatch = result.Data.Items.Any(game =>
                    string.Equals(game.Name.Normalize(NormalizationForm.FormKC),
                        query.Normalize(NormalizationForm.FormKC),
                        StringComparison.OrdinalIgnoreCase));
                AddGameButton.IsVisible = !exactMatch;
                AddGameButton.Text = $"เพิ่มชื่อเกมนี้: {query}";
                if (result.Data.Items.Length == 0)
                {
                    GameSearchMessage.Text = "ไม่พบชื่อเกมที่ค้นหา";
                }
            }
            catch (OperationCanceledException) when (search.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (!search.IsCancellationRequested)
                {
                    GameSearchMessage.Text = "ค้นหาชื่อเกมไม่ได้ กรุณาลองอีกครั้ง";
                    RetryGameSearchButton.IsVisible = true;
                }
            }
            finally
            {
                if (ReferenceEquals(_gameSearchCancellation, search))
                {
                    GameSearchLoading.IsRunning = false;
                    GameSearchLoading.IsVisible = false;
                }
            }
        }

        private async void OnAddGameClicked(object? sender, EventArgs e)
        {
            if (_busy || string.IsNullOrWhiteSpace(GameSearchEntry.Text))
            {
                return;
            }

            PageRequestLease operation = Begin("กำลังเพิ่มชื่อเกม...");
            try
            {
                ApiResult<GameResponse> result = await _client.AddGameAsync(
                    GameSearchEntry.Text, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    GameSearchMessage.Text = FlowUi.Error(result);
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return;
                }

                _selectedGameId = result.Data.Id;
                _suppressGameSearch = true;
                GameSearchEntry.Text = result.Data.Name;
                _suppressGameSearch = false;
                GameSelectedLabel.Text = $"เลือกเกมแล้ว: {result.Data.Name}";
                GameResults.Children.Clear();
                AddGameButton.IsVisible = false;
                GameSearchMessage.Text = "";
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                GameSearchMessage.Text = "เพิ่มชื่อเกมไม่สำเร็จ กรุณาลองอีกครั้ง";
            }
            finally
            {
                End(operation);
            }
        }

        private async void OnSaveDeliveryClicked(object? sender, EventArgs e)
        {
            if (_busy || _product?.ProductType != "digital")
            {
                return;
            }

            string content = DeliveryContentEditor.Text ?? "";
            DeliveryStatus.Text = "กำลังบันทึกข้อมูลส่งมอบ...";
            DeliveryStatus.TextColor = (Color)Application.Current!.Resources["Muted"];
            DeliveryStatus.IsVisible = true;
            PageRequestLease operation = Begin("กำลังบันทึกข้อมูลส่งมอบ...");
            DeliveryContentEditor.IsEnabled = false;
            try
            {
                ApiResult<DigitalDeliveryDraftMutationResponse> result =
                    await _client.SaveDigitalDeliveryAsync(
                        _productId, _product.Revision, content, operation.Token);
                if (!_requests.IsCurrent(operation))
                {
                    return;
                }

                if (!result.IsSuccess || result.Data == null)
                {
                    Message.Text = result.FailureKind == ApiFailureKind.Network
                        ? "ยังไม่ทราบผลบันทึก กรุณาโหลดข้อมูลล่าสุดก่อนส่งใหม่"
                        : FlowUi.Error(result);
                    DeliveryStatus.Text = Message.Text;
                    DeliveryStatus.TextColor = (Color)Application.Current!.Resources["Error"];
                    await FlowUi.RefreshCsrfAsync(_client, result.ErrorCode, operation.Token);
                    return;
                }

                _product.Revision = result.Data.Revision;
                _product.DigitalDeliveryDraft = result.Data.DigitalDeliveryDraft;
                RevisionLabel.Text = $"สถานะ {_product.Status} · revision {_product.Revision}";
                DeliverySavedLabel.Text = $"บันทึกข้อมูลแล้ว · เวอร์ชัน " +
                    $"{result.Data.DigitalDeliveryDraft.PayloadVersion} · " +
                    FlowUi.ThaiTime(result.Data.DigitalDeliveryDraft.UpdatedAt);
                if (string.Equals(DeliveryContentEditor.Text, content, StringComparison.Ordinal))
                {
                    DeliveryContentEditor.Text = "";
                    Message.Text = "บันทึกข้อมูลส่งมอบแล้ว";
                    DeliveryStatus.Text = "บันทึกข้อมูลส่งมอบแล้ว";
                    DeliveryStatus.TextColor = (Color)Application.Current!.Resources["Primary"];
                }
                else
                {
                    Message.Text = "บันทึกข้อความก่อนหน้าแล้ว · ข้อความที่แก้ใหม่ยังไม่บันทึก";
                    DeliveryStatus.Text = Message.Text;
                    DeliveryStatus.TextColor = (Color)Application.Current!.Resources["Error"];
                }
            }
            catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
            {
                DeliveryStatus.IsVisible = false;
            }
            catch (Exception)
            {
                Message.Text = "บันทึกข้อมูลส่งมอบไม่ได้ กรุณาตรวจสอบสถานะก่อนลองอีกครั้ง";
                DeliveryStatus.Text = Message.Text;
                DeliveryStatus.TextColor = (Color)Application.Current!.Resources["Error"];
            }
            finally
            {
                DeliveryContentEditor.IsEnabled = true;
                End(operation);
            }
        }

        private void OnPhotoToolsClicked(object? sender, EventArgs e)
        {
            PhotoItems.IsVisible = !PhotoItems.IsVisible;
            PhotoToolsButton.Text = PhotoItems.IsVisible
                ? "ซ่อนเครื่องมือแก้ไขรูป" : "แก้ไขรูปภาพ คำบรรยาย และตำหนิ";
        }

        private async void OnUploadZoneTapped(object? sender, TappedEventArgs e)
        {
            if (!UploadZone.IsEnabled)
            {
                return;
            }
            string choice = await DisplayActionSheetAsync(
                "เลือกรูปสินค้า", "ยกเลิก", null, "เลือกรูปจากเครื่อง", "เลือกจากไฟล์");
            if (choice == "เลือกรูปจากเครื่อง")
            {
                OnPickPhotoClicked(sender, e);
            }
            else if (choice == "เลือกจากไฟล์")
            {
                OnPickFileClicked(sender, e);
            }
        }

        private void OnPriceChanged(object? sender, TextChangedEventArgs e)
        {
            UpdatePriceAmounts();
        }

        private void UpdatePriceAmounts()
        {
            bool current = _product != null &&
                (PriceEntry.Text?.Trim() ?? "") ==
                (_product.ItemPriceMinor.HasValue ? MoneyAmount.FormatBaht(_product.ItemPriceMinor.Value) : "") &&
                (ShippingEntry.Text?.Trim() ?? "") ==
                (_product.ShippingFeeMinor.HasValue ? MoneyAmount.FormatBaht(_product.ShippingFeeMinor.Value) : "");
            AmountResponse? amounts = current ? _product?.Amounts : null;
            PriceBuyerFee.Text = amounts == null
                ? "บันทึกราคาเพื่อดูยอดที่ระบบคำนวณ"
                : $"ค่าบริการผู้ซื้อ {FlowUi.Baht(amounts.BuyerFeeMinor)}";
            PriceBuyerTotal.Text = amounts == null ? ""
                : $"ผู้ซื้อชำระทั้งหมด {FlowUi.Baht(amounts.BuyerTotalMinor)}";
            PriceSellerTotal.Text = amounts == null ? ""
                : $"คุณจะได้รับ {FlowUi.Baht(amounts.SellerTotalMinor)}";
            PreviewAmounts.Text = amounts == null ? "ยอดจากระบบยังไม่พร้อม"
                : $"ค่าจัดส่ง {FlowUi.Baht(amounts.ShippingFeeMinor)} · " +
                  $"ค่าบริการผู้ซื้อ {FlowUi.Baht(amounts.BuyerFeeMinor)} · " +
                  $"ผู้ซื้อชำระ {FlowUi.Baht(amounts.BuyerTotalMinor)}";
        }

        private async void OnCopyLinkClicked(object? sender, EventArgs e)
        {
            if (_shareLink == null)
            {
                return;
            }
            try
            {
                await Clipboard.Default.SetTextAsync(_shareLink.Url);
                CopyLinkButton.Text = "คัดลอกลิงก์แล้ว";
                SemanticScreenReader.Announce("คัดลอกลิงก์สินค้าแล้ว");
            }
            catch (Exception)
            {
                Message.Text = "คัดลอกลิงก์ไม่สำเร็จ กรุณาลองอีกครั้ง";
                await ProductScroll.ScrollToAsync(0, 0, false);
            }
        }

        private async void OnShareLinkClicked(object? sender, EventArgs e)
        {
            if (_shareLink == null)
            {
                return;
            }
            try
            {
                await Share.Default.RequestAsync(new ShareTextRequest
                {
                    Text = _shareLink.Url,
                    Title = "แชร์ลิงก์สินค้า Sure"
                });
            }
            catch (Exception)
            {
                Message.Text = "แชร์ลิงก์ไม่สำเร็จ กรุณาลองอีกครั้ง";
                await ProductScroll.ScrollToAsync(0, 0, false);
            }
        }

        private PageRequestLease Begin(string message)
        {
            _busy = true;
            Loading.IsVisible = true;
            Loading.IsRunning = true;
            Message.Text = message;
            return _requests.Capture();
        }

        private ProductEditFields CaptureFields()
        {
            ProductEditFields fields = new ProductEditFields
            {
                Title = TitleEntry.Text,
                Description = DescriptionEntry.Text,
                Condition = ConditionPicker.SelectedIndex switch
                {
                    0 => "like_new",
                    1 => "good",
                    2 => "fair",
                    _ => null
                },
                HasDefects = DefectsPicker.SelectedIndex switch
                {
                    1 => false,
                    2 => true,
                    _ => null
                },
                DefectsDescription = DefectsEntry.Text,
                PriceText = PriceEntry.Text,
                ShippingText = ShippingEntry.Text,
                DigitalCategory = DigitalCategoryPicker.SelectedIndex switch
                {
                    0 => "game_account",
                    1 => "game_item",
                    2 => "digital_code",
                    _ => null
                },
                GameId = DigitalCategoryPicker.SelectedIndex == 2 ? null : _selectedGameId,
                DefectPhotoIds = _defectSelections.Where(selection => selection.Value.IsChecked)
                    .Select(selection => selection.Key).ToArray()
            };
            foreach (KeyValuePair<Guid, Entry> caption in _captionEntries)
            {
                fields.Captions.Add(caption.Key, caption.Value.Text);
            }
            return fields;
        }

        private bool HasUnsavedChanges()
        {
            return !string.IsNullOrEmpty(DeliveryContentEditor.Text) ||
                (_baseline != null && CaptureFields().HasUnsavedChangesComparedTo(_baseline));
        }

        private async Task<bool> ConfirmDiscardAsync(Guid? savingCaptionId = null)
        {
            if (!string.IsNullOrEmpty(DeliveryContentEditor.Text))
            {
                return await DisplayAlertAsync("ข้อมูลส่งมอบยังไม่บันทึก",
                    "การออกหรือโหลดข้อมูลล่าสุดจะทิ้งข้อมูลส่งมอบส่วนตัวและการแก้ไขอื่นที่ยังไม่บันทึก ดำเนินการต่อ?",
                    "ทิ้งการแก้ไข", "กลับไปบันทึก");
            }
            if (_baseline == null)
            {
                return true;
            }
            ProductEditFields current = CaptureFields();
            if (savingCaptionId.HasValue &&
                _baseline.Captions.TryGetValue(savingCaptionId.Value, out string? savedCaption))
            {
                current.Captions[savingCaptionId.Value] = savedCaption;
            }
            if (!current.HasUnsavedChangesComparedTo(_baseline))
            {
                return true;
            }
            return await DisplayAlertAsync("ข้อมูลยังไม่บันทึก",
                "การโหลดรูป/ข้อมูลล่าสุดจะทิ้งการแก้ไขสินค้าและคำบรรยายรูปที่ยังไม่บันทึก ดำเนินการต่อ?",
                "ทิ้งการแก้ไข", "กลับไปบันทึก");
        }

        private void End(PageRequestLease operation)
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
