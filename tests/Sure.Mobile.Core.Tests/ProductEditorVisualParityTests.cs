using System.Xml.Linq;

namespace Sure.Mobile.Core.Tests
{
    public sealed class ProductEditorVisualParityTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2009/xaml";

        [Fact]
        public void ProductStep_ShowsReadOnlyPhysicalOrDigitalTypeBeforeTheRelevantFields()
        {
            XDocument document = LoadEditor();
            XElement step = Named(document, "ProductStep");
            XElement type = Named(step, "ProductTypeSummary");
            XElement photos = Named(step, "PhysicalPhotos");
            XElement digitalFields = Named(step, "DigitalDetailsPanel");

            Assert.True(type.ElementsBeforeSelf().Count() < photos.ElementsBeforeSelf().Count());
            Assert.Contains(type.Descendants(), element =>
                (string?)element.Attribute("Text") == "ประเภทสินค้า · เปลี่ยนประเภทไม่ได้ในรายการนี้");
            Assert.Contains(type.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PhysicalTypeCard");
            Assert.Contains(type.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DigitalTypeCard");
            Assert.DoesNotContain(type.Descendants(), element =>
                element.Name.LocalName is "Button" or "TapGestureRecognizer");
            Assert.Contains(digitalFields.Descendants(), element =>
                (string?)element.Attribute("Text") == "ข้อมูลดิจิทัล");

            string source = ReadEditor();
            Assert.Contains("PhysicalTypeCard.BackgroundColor = digital", source);
            Assert.Contains("DigitalTypeCard.BackgroundColor = digital", source);
            Assert.Contains("SemanticProperties.SetDescription(ProductTypeSummary,", source);
        }

        [Fact]
        public void ProductStep_MatchesReferenceTypeIconsAndCompactTypography()
        {
            XDocument document = LoadEditor();
            XElement header = Named(document, "HeaderTitle");
            XElement type = Named(document, "ProductTypeSummary");
            XElement physical = Named(type, "PhysicalTypeCard");
            XElement digital = Named(type, "DigitalTypeCard");
            XElement step = Named(document, "Stepper");
            XElement photos = Named(document, "PhysicalPhotos");

            Assert.Equal("16", (string?)header.Attribute("FontSize"));
            Assert.Equal("12", (string?)Named(type, "ProductTypeCaption").Attribute("FontSize"));
            Assert.Equal("12", (string?)Named(physical, "PhysicalTypeLabel").Attribute("FontSize"));
            Assert.Equal("12", (string?)Named(digital, "DigitalTypeLabel").Attribute("FontSize"));
            Assert.Equal("icon_package_filter_selected.png",
                (string?)Named(physical, "PhysicalTypeIcon").Attribute("Source"));
            Assert.Equal("icon_gamepad_filter.png",
                (string?)Named(digital, "DigitalTypeIcon").Attribute("Source"));
            Assert.Equal("12", (string?)Named(step, "ProductStepLabel").Attribute("FontSize"));
            Assert.Equal("15", (string?)Named(photos, "PhotosHeading").Attribute("FontSize"));
            Assert.Equal("11", (string?)Named(photos, "PhotoCountLabel").Attribute("FontSize"));
            Assert.Equal("14", (string?)Named(photos, "UploadTitle").Attribute("FontSize"));

            string source = ReadEditor();
            Assert.Contains("PhysicalTypeIcon.Source = ImageSource.FromFile(digital", source);
            Assert.Contains("DigitalTypeIcon.Source = ImageSource.FromFile(digital", source);
            Assert.Contains("? \"icon_gamepad_filter_selected.png\" : \"icon_gamepad_filter.png\"", source);
        }

        [Fact]
        public void ProductStep_UsesReferenceSizedFieldLabelsAndInputs()
        {
            XDocument document = LoadEditor();
            XElement captionStyle = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Key") == "FieldCaption");
            XElement fontSize = Assert.Single(captionStyle.Elements(), element =>
                (string?)element.Attribute("Property") == "FontSize");

            Assert.Equal("12", (string?)fontSize.Attribute("Value"));
            Assert.Equal("14", (string?)Named(document, "TitleEntry").Attribute("FontSize"));
            Assert.Equal("14", (string?)Named(document, "DescriptionEntry").Attribute("FontSize"));
            Assert.Equal("76", (string?)Named(document, "DescriptionEntry").Attribute("HeightRequest"));
        }

        [Fact]
        public void EditorHeader_OffersSellerModeControlOnlyForSwitchableAccounts()
        {
            XDocument document = LoadEditor();
            XElement header = Named(document, "EditorHeader");
            XElement mode = Named(header, "EditorModeControl");

            Assert.Equal("32,*,64", (string?)header.Attribute("ColumnDefinitions"));
            Assert.Equal("2", (string?)mode.Attribute("Grid.Column"));
            Assert.Equal("False", (string?)mode.Attribute("IsVisible"));
            Assert.Contains(mode.Descendants(), element =>
                (string?)element.Attribute("Clicked") == "OnModeClicked");

            string source = ReadEditor();
            Assert.Contains("EditorModeControl.IsVisible = mainPage?.CanSwitchMode == true;", source);
        }

        [Fact]
        public void SwitchingEditorMode_ConfirmsUnsavedPrivateTextBeforeLeaving()
        {
            string source = ReadEditor();
            string mode = Between(source, "private async void OnModeClicked(",
                "private void OnHeaderBackTapped(");

            int confirm = mode.IndexOf("await ConfirmDiscardAsync()", StringComparison.Ordinal);
            int pop = mode.IndexOf("Navigation.PopToRootAsync(", StringComparison.Ordinal);
            int switchMode = mode.IndexOf("mainPage.SwitchModeFromNavigationAsync()", StringComparison.Ordinal);
            Assert.True(confirm >= 0 && pop > confirm && switchMode > pop);
            Assert.Contains("if (!await ConfirmDiscardAsync())", mode);
        }

        [Fact]
        public void SwitchingEditorMode_DoesNotAcceptAnotherTapWhileConfirmationIsOpen()
        {
            string mode = Between(ReadEditor(), "private async void OnModeClicked(",
                "private void OnHeaderBackTapped(");

            Assert.Contains("EditorModeControl.IsEnabled = false;", mode);
            Assert.Contains("finally", mode);
            Assert.Contains("EditorModeControl.IsEnabled = true;", mode);
        }

        [Fact]
        public void DigitalEditor_ShowsPrivateDeliveryCardAndOnlinePriceCueWithoutShowingShipping()
        {
            XDocument document = LoadEditor();
            XElement delivery = Named(document, "DigitalDeliveryPanel");
            XElement description = Named(document, "DescriptionEntry");
            XElement card = Named(delivery, "DeliveryPrivacyCard");
            XElement saved = Named(card, "DeliverySavedLabel");
            XElement save = Named(card, "SaveDeliveryButton");
            XElement secret = Named(card, "DeliveryContentEditor");
            XElement hint = Named(card, "DeliveryPrivacyHint");
            XElement price = Named(document, "PriceStep");
            XElement onlineNote = Named(price, "DigitalPriceNote");

            Assert.Equal("Border", card.Name.LocalName);
            Assert.Equal("False", (string?)delivery.Attribute("IsVisible"));
            Assert.True(delivery.ElementsBeforeSelf().Count() <
                description.Parent!.ElementsBeforeSelf().Count());
            Assert.Contains(card.Descendants(), element =>
                (string?)element.Attribute("Text") == "ส่วนตัว");
            Assert.Contains("ไม่แสดงบนหน้าสินค้า", (string?)hint.Attribute("Text"));
            Assert.Equal("False", (string?)secret.Attribute("IsTextPredictionEnabled"));
            Assert.Equal("False", (string?)secret.Attribute("IsSpellCheckEnabled"));
            Assert.Equal("Grid", saved.Parent!.Name.LocalName);
            Assert.Same(saved.Parent, save.Parent);
            Assert.Equal("False", (string?)onlineNote.Attribute("IsVisible"));
            Assert.Contains("ไม่มีค่าส่ง", (string?)onlineNote.Attribute("Text"));
            Assert.NotNull(Named(price, "ShippingPriceField"));

            string source = ReadEditor();
            Assert.Contains("DigitalPriceNote.IsVisible = digital;", source);
            Assert.Contains("ShippingPriceField.IsVisible = !digital;", source);
            Assert.Contains("DeliveryContentEditor.Text = \"\";", source);
            Assert.Contains("DeliverySavedLabel.Text = product.DigitalDeliveryDraft?.HasContent == true", source);
        }

        [Fact]
        public void PrivateDeliveryCard_ReportsSavingFailureAndSavedStateNextToMetadata()
        {
            XElement card = Named(LoadEditor(), "DeliveryPrivacyCard");
            XElement status = Named(card, "DeliveryStatus");
            Assert.Equal("False", (string?)status.Attribute("IsVisible"));

            string source = ReadEditor();
            string save = source.Split("private async void OnSaveDeliveryClicked(", StringSplitOptions.None)[1]
                .Split("private void OnPhotoToolsClicked(", StringSplitOptions.None)[0];
            Assert.Contains("DeliveryStatus.Text = \"กำลังบันทึกข้อมูลส่งมอบ...\";", save);
            Assert.Contains("DeliveryStatus.Text = Message.Text;", save);
            Assert.Contains("DeliveryStatus.Text = \"บันทึกข้อมูลส่งมอบแล้ว\";", save);
            Assert.Contains("DeliveryStatus.IsVisible = true;", save);
            Assert.Contains("DeliveryStatus.IsVisible = false;", source);
            Assert.Contains("DeliveryContentEditor.Text = \"\";", save);
        }

        [Fact]
        public void PrivateDeliveryCard_DoesNotClearNewEditsMadeWhileSaving()
        {
            string save = Between(ReadEditor(), "private async void OnSaveDeliveryClicked(",
                "private void OnPhotoToolsClicked(");

            Assert.Contains("if (string.Equals(DeliveryContentEditor.Text, content, StringComparison.Ordinal))",
                save);
            Assert.Contains("ข้อความที่แก้ใหม่ยังไม่บันทึก", save);
            Assert.Contains("DeliveryContentEditor.IsEnabled = false;", save);
            Assert.Contains("DeliveryContentEditor.IsEnabled = true;", save);
        }

        [Fact]
        public void UnsavedPrivateDelivery_BlocksProductSaveAndPreviewBeforeRerender()
        {
            string source = ReadEditor();
            string save = Between(source, "private async Task<bool> SaveAsync()", "private static string? EmptyToNull(");
            int privateGuard = save.IndexOf("if (!string.IsNullOrEmpty(DeliveryContentEditor.Text))",
                StringComparison.Ordinal);
            int updateCall = save.IndexOf("_client.UpdateProductAsync(", StringComparison.Ordinal);

            Assert.True(privateGuard >= 0 && privateGuard < updateCall,
                "The private draft must be handled before the product API call and RenderAsync.");
            Assert.Contains("กรุณาบันทึกข้อมูลส่งมอบส่วนตัวก่อน", save);
            Assert.Contains("return false;", save[privateGuard..updateCall]);

            string preview = Between(source, "private async void OnSaveAndPreviewClicked(",
                "private void OnDefectsChanged(");
            Assert.Contains("HasUnsavedChanges() && !await SaveAsync()", preview);
            Assert.Contains("!string.IsNullOrEmpty(DeliveryContentEditor.Text)", source);
        }

        [Fact]
        public void UnsavedPrivateDelivery_RequiresExplicitConfirmationBeforeReloadOrLeaving()
        {
            string source = ReadEditor();
            string discard = Between(source, "private async Task<bool> ConfirmDiscardAsync(",
                "private void End(");
            int privateGuard = discard.IndexOf("!string.IsNullOrEmpty(DeliveryContentEditor.Text)",
                StringComparison.Ordinal);
            int baselineCheck = discard.IndexOf("if (_baseline == null)", StringComparison.Ordinal);

            Assert.True(privateGuard >= 0 && privateGuard < baselineCheck,
                "A private draft must be confirmed even when no product baseline exists.");
            Assert.Contains("ทิ้งข้อมูลส่งมอบส่วนตัว", discard);
            Assert.Contains("กลับไปบันทึก", discard);
            Assert.Contains("if (await ConfirmDiscardAsync())", Between(source,
                "private async void OnReloadClicked(", "private async void OnSaveClicked("));
            Assert.Contains("if (await ConfirmDiscardAsync())", Between(source,
                "private async void OnBackClicked(", "protected override bool OnBackButtonPressed()"));
            Assert.Contains("ClearPrivateDraft();", source);
        }

        [Fact]
        public void UnsavedPrivateDelivery_CannotPublishAndReturnsToPrivateEditor()
        {
            string publish = Between(ReadEditor(), "private async void OnPublishClicked(",
                "private async void OnViewDealClicked(");
            int privateGuard = publish.IndexOf("if (!string.IsNullOrEmpty(DeliveryContentEditor.Text))",
                StringComparison.Ordinal);
            int publishCall = publish.IndexOf("_client.PublishProductAsync(", StringComparison.Ordinal);

            Assert.True(privateGuard >= 0 && privateGuard < publishCall);
            Assert.Contains("ShowStep(0);", publish[privateGuard..publishCall]);
            Assert.Contains("กรุณาบันทึกข้อมูลส่งมอบส่วนตัวก่อนสร้างลิงก์",
                publish[privateGuard..publishCall]);
            Assert.Contains("return;", publish[privateGuard..publishCall]);
        }

        [Fact]
        public void PublishSuccess_ReportsServerCheckoutAvailabilityAndKeepsNoticeAfterReload()
        {
            string publish = Between(ReadEditor(), "private async void OnPublishClicked(",
                "private async void OnViewDealClicked(");

            Assert.Contains("Message.Text = result.Data.CanCheckout", publish);
            Assert.Contains("? \"สร้างลิงก์แล้ว · ผู้ซื้อสามารถสั่งซื้อได้\"", publish);
            Assert.Contains("สร้างลิงก์แล้ว แต่ยังซื้อไม่ได้ (รหัส {result.Data.CheckoutBlockCode})", publish);
            Assert.DoesNotContain("การสั่งซื้อยังไม่รองรับในเฟสนี้", publish);
            Assert.Contains("string publishNotice = Message.Text;", publish);
            Assert.Contains("if (string.IsNullOrEmpty(Message.Text))", publish);
            Assert.Contains("Message.Text = publishNotice;", publish);
        }

        private static XElement Named(XContainer parent, string name)
        {
            return Assert.Single(parent.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == name);
        }

        private static XDocument LoadEditor()
        {
            return XDocument.Load(Path.Combine(Pages(), "ProductEditorPage.xaml"));
        }

        private static string ReadEditor()
        {
            return File.ReadAllText(Path.Combine(Pages(), "ProductEditorPage.xaml.cs"));
        }

        private static string Between(string source, string start, string end)
        {
            return source.Split(start, StringSplitOptions.None)[1]
                .Split(end, StringSplitOptions.None)[0];
        }

        private static string Pages()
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
