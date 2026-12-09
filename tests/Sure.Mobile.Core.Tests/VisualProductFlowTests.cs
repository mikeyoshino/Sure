using System.Xml.Linq;
using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class VisualProductFlowTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2009/xaml";

        [Fact]
        public void Editor_KeepsFieldValuesInSeparateProductPricePreviewAndShareSteps()
        {
            XDocument document = Load("ProductEditorPage.xaml");
            XElement pageLayout = document.Root!.Elements().First(element =>
                element.Name.LocalName == "Grid");
            Assert.Equal("Auto,Auto,*,72", (string?)pageLayout.Attribute("RowDefinitions"));
            foreach (string step in new[] { "ProductStep", "PriceStep", "PreviewStep", "ShareStep" })
            {
                Assert.Contains(document.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == step);
            }
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "UploadZone" &&
                element.Name.LocalName == "Border");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "CoverPhoto");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PhotoThumbnails");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PriceAmounts");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PreviewPhotos");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ViewShareButton");
            Assert.Contains(document.Descendants(), element =>
                element.Name.LocalName == "SureFlatEntry" &&
                (string?)element.Attribute(Xaml + "Name") == "TitleEntry");

            string source = Read("ProductEditorPage.xaml.cs");
            Assert.Contains("private void ShowStep(", source);
            Assert.Contains("ProductStep.IsVisible = step == 0;", source);
            Assert.Contains("PriceStep.IsVisible = step == 1;", source);
            Assert.Contains("PreviewStep.IsVisible = step == 2 || step == 3;", source);
            Assert.Contains("ShareStep.IsVisible = step == 3;", source);
            Assert.Contains("HasUnsavedChanges()", source);
            Assert.Contains("await _client.PublishProductAsync(", source);
            Assert.Contains("private void OnViewShareClicked(", source);
            Assert.Contains("protected override bool OnBackButtonPressed()", source);
            Assert.Contains("OnBackClicked(this, EventArgs.Empty);", source);
            Assert.Contains("UploadZone.IsEnabled = editable && !digital;", source);
            Assert.Contains("_product.Status != \"draft\" && _product.Status != \"active\"", source);
            string publish = source.Split("private async void OnPublishClicked(", StringSplitOptions.None)[1]
                .Split("private async void OnViewDealClicked(", StringSplitOptions.None)[0];
            Assert.Contains("await ReloadAsync();", publish);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(
                source, @"FlowUi\.AddPhotoAsync\("));
        }

        [Fact]
        public void PublicDeal_DisplaysPinnedPhotosAndServerValuesWithoutOfferingBlockedCheckout()
        {
            XDocument document = Load("DealPage.xaml");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "LookupPanel");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "CheckoutNotice");
            foreach (string name in new[] { "Photos", "TitleLabel", "SellerLabel", "DefectsLabel",
                         "AmountsLabel", "TermsLabel", "StickyCheckoutButton", "CheckoutLabel" })
            {
                Assert.Contains(document.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == name);
            }
            string source = Read("DealPage.xaml.cs");
            Assert.Contains("FlowUi.AddPhotoAsync(", source);
            Assert.Contains("StickyCheckoutButton.IsEnabled = _selection.CanCheckout;", source);
            Assert.Contains("deal.Amounts.BuyerTotalMinor", source);
            Assert.Contains("LookupPanel.IsVisible = false;", source);
            Assert.Contains("case \"good\":", source);
        }

        [Fact]
        public void Checkout_HidesFormWithoutQuoteAndKeepsRealRecipientAndAcceptanceFields()
        {
            XDocument document = Load("CheckoutPage.xaml");
            XElement form = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "CheckoutForm");
            Assert.Equal("False", (string?)form.Attribute("IsVisible"));
            foreach (string name in new[] { "NameEntry", "PhoneEntry", "AddressEntry",
                         "AcceptCheck", "PriceBreakdown", "BuyerTotalLabel", "CreateButton" })
            {
                Assert.Contains(form.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == name);
            }
            string source = Read("CheckoutPage.xaml.cs");
            Assert.Contains("CheckoutSubmission.CanAttempt(deal)", source);
            Assert.Contains("await _client.CreateOrderAsync(deal,", source);
            Assert.Contains("_submissionUncertain", source);
            Assert.Contains("CreateButton.IsEnabled = true;", source);
        }

        [Fact]
        public void Editor_TitleEditThenNext_ShowsCurrentUnsavedTextWithoutFakingServerAmounts()
        {
            XDocument document = Load("ProductEditorPage.xaml");
            XElement title = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "TitleEntry");
            Assert.Equal("OnProductFieldChanged", (string?)title.Attribute("TextChanged"));
            string source = Read("ProductEditorPage.xaml.cs");
            string next = source.Split("private void OnNextClicked(", StringSplitOptions.None)[1]
                .Split("private void OnEditProductClicked(", StringSplitOptions.None)[0];
            Assert.Contains("UpdatePriceSummary();", next);
            Assert.Contains("PriceProductTitle.Text = string.IsNullOrWhiteSpace(TitleEntry.Text)", source);
            Assert.Contains(": TitleEntry.Text.Trim();", source);
            Assert.Contains("PriceDraftNotice.IsVisible = HasUnsavedChanges();", source);
            Assert.Contains("AmountResponse? amounts = current ? _product?.Amounts : null;", source);
        }

        [Fact]
        public void PreviewGallery_UsesBoundedNativeMosaicForOneAndThreeRealPhotos()
        {
            XDocument document = Load("ProductEditorPage.xaml");
            XElement mosaic = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PreviewPhotos");
            Assert.Equal("Grid", mosaic.Name.LocalName);
            Assert.Equal("238", (string?)mosaic.Attribute("HeightRequest"));
            string source = Read("ProductEditorPage.xaml.cs");
            Assert.Contains("if (photos.Length == 1)", source);
            Assert.Contains("Grid.SetColumnSpan(", source);
            Assert.Contains("Grid.SetRowSpan(", source);
            Assert.Contains("photos.Take(3)", source);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(
                source, @"FlowUi\.AddPhotoAsync\("));
        }

        [Fact]
        public void Deal_HasSummaryDetailsAndPersistentBlockedQuoteAction()
        {
            XDocument document = Load("DealPage.xaml");
            foreach (string name in new[] { "DealSummary", "DealDetails", "DetailsImage",
                         "DetailsThumbnails", "StickyTotal", "StickyCheckoutButton" })
            {
                Assert.Contains(document.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == name);
            }
            string source = Read("DealPage.xaml.cs");
            Assert.Contains("private void SelectPhoto(int index)", source);
            Assert.Contains("StickyCheckoutButton.IsEnabled = _selection.CanCheckout;", source);
            Assert.Contains("StickyCheckoutButton.IsVisible = true;", source);
            Assert.Contains("deal.Quote == null", source);
        }

        [Fact]
        public void Deal_BlockedCheckoutActionIsVisuallyMuted()
        {
            string source = Read("DealPage.xaml.cs");
            Assert.Contains("StickyCheckoutButton.BackgroundColor = _selection.CanCheckout", source);
            Assert.Contains("StickyCheckoutButton.TextColor = _selection.CanCheckout", source);
        }

        [Fact]
        public void Deal_DetailsUsesHeaderBackWithoutExtraRowAbovePhoto()
        {
            XDocument document = Load("DealPage.xaml");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "HeaderTitle");
            Assert.DoesNotContain(document.Descendants(), element =>
                (string?)element.Attribute("Text") == "‹  กลับไปดูสรุป");
            string source = Read("DealPage.xaml.cs");
            Assert.Contains("HeaderTitle.Text = \"รายละเอียดสินค้า\";", source);
            Assert.Contains("HeaderTitle.Text = \"ลิงก์ซื้อขาย\";", source);
            Assert.Contains("if (DealDetails.IsVisible)", source);
        }

        [Fact]
        public void Deal_ThreePhotoThumbnailsBindTheirIndexAndNullQuoteBlocksCheckout()
        {
            string source = Read("DealPage.xaml.cs");
            Assert.Contains("for (int index = 0; index < _photos.Length; index++)", source);
            Assert.Contains("int photoIndex = index;", source);
            Assert.Contains("SelectPhoto(photoIndex);", source);
            Assert.Contains("DetailsImage.Source = _photoSources[index];", source);
            Assert.Contains("DetailsPhotoNumber.Text = $\"{index + 1} / {_photos.Length}\";", source);
            Assert.Contains("DetailsPhotoCaption.Text = _photos[index].Caption ?? \"\";", source);

            DealResponse deal = new DealResponse
            {
                ProductId = Guid.NewGuid(),
                Revision = 1,
                Status = "active",
                Product = new ProductSnapshotResponse
                {
                    Photos =
                    [
                        new PhotoResponse { SortOrder = 0, Caption = "Front" },
                        new PhotoResponse { SortOrder = 1, Caption = "Back" },
                        new PhotoResponse { SortOrder = 2, Caption = "Defect", IsDefect = true }
                    ]
                },
                Amounts = new AmountResponse { Currency = "THB", BuyerTotalMinor = 158000 },
                CanCheckout = true,
                Quote = null,
                CheckoutBlockCode = 5002
            };
            DealSelectionState selection = new DealSelectionState();
            long version = selection.Invalidate();
            Assert.True(selection.TrySelect(version, "sample-token", deal));
            Assert.Equal(3, selection.Deal!.Product.Photos.Length);
            Assert.False(selection.CanCheckout);
        }

        [Fact]
        public void PublishedShare_UsesNativeSheetAndActualServerUrl()
        {
            XDocument document = Load("ProductEditorPage.xaml");
            XElement overlay = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ShareOverlay");
            Assert.Equal("Grid", overlay.Name.LocalName);
            Assert.Equal("4", (string?)overlay.Attribute("Grid.RowSpan"));
            Assert.Contains(overlay.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ShareLabel");
            Assert.Contains(overlay.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "LocalhostWarning");
            string source = Read("ProductEditorPage.xaml.cs");
            Assert.Contains("ShareOverlay.IsVisible = step == 3 && _shareLink != null;", source);
            Assert.Contains("LocalhostWarning.IsVisible = _shareLink?.Url.Contains(\"localhost\"", source);
            Assert.Contains("Text = _shareLink.Url,", source);
            Assert.DoesNotContain("sure.example", source);
        }

        [Fact]
        public void FirstViewport_KeepsDevTruthButDoesNotPushHeroBelowUtilityControls()
        {
            XDocument editor = Load("ProductEditorPage.xaml");
            XElement header = Assert.Single(editor.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "EditorHeader");
            Assert.Equal("46", (string?)header.Attribute("HeightRequest"));
            XElement upload = Assert.Single(editor.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "UploadZone");
            XElement actions = Assert.Single(editor.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "UploadActions");
            Assert.True(upload.ElementsBeforeSelf().Count() < actions.ElementsBeforeSelf().Count());
            XDocument deal = Load("DealPage.xaml");
            XElement hero = Assert.Single(deal.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "Photos");
            XElement notice = Assert.Single(deal.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "CheckoutNotice");
            Assert.True(hero.ElementsBeforeSelf().Count() < notice.ElementsBeforeSelf().Count());
        }

        [Fact]
        public void Deal_SuccessHidesEmptyStatusLineButKeepsErrorsVisible()
        {
            string source = Read("DealPage.xaml.cs");
            string clear = source.Split("private long ClearSelection()", StringSplitOptions.None)[1]
                .Split("private async Task LoadAsync()", StringSplitOptions.None)[0];
            Assert.Contains("Message.IsVisible = true;", clear);
            string load = source.Split("private async Task LoadAsync()", StringSplitOptions.None)[1]
                .Split("private void BuildPhotos()", StringSplitOptions.None)[0];
            Assert.Contains("Message.IsVisible = false;", load);
        }

        private static XDocument Load(string file)
        {
            return XDocument.Load(Path.Combine(MobilePages(), file));
        }

        private static string Read(string file)
        {
            return File.ReadAllText(Path.Combine(MobilePages(), file));
        }

        private static string MobilePages()
        {
            DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null &&
                   !Directory.Exists(Path.Combine(directory.FullName, "src", "Sure.Mobile", "Pages")))
            {
                directory = directory.Parent;
            }
            Assert.NotNull(directory);
            return Path.Combine(directory!.FullName, "src", "Sure.Mobile", "Pages");
        }
    }
}
