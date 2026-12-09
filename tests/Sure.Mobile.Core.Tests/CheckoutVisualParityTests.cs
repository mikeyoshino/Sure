using System.Xml.Linq;

namespace Sure.Mobile.Core.Tests
{
    public sealed class CheckoutVisualParityTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2009/xaml";

        [Fact]
        public void Checkout_ProductSummaryKeepsPhysicalPhotoDigitalIconAndAccessibleDetailsAction()
        {
            XDocument page = LoadCheckoutXaml();
            XElement row = Named(page, "ProductSummary");

            Assert.Equal("76,*,Auto", (string?)row.Attribute("ColumnDefinitions"));
            Assert.Contains(row.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PhysicalPhoto");
            Assert.Contains(row.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DigitalProductIcon" &&
                (string?)element.Attribute("IsVisible") == "False");
            Assert.Contains(row.Descendants(), element =>
                element.Name.LocalName == "Button" &&
                (string?)element.Attribute("Clicked") == "OnBackClicked" &&
                (string?)element.Attribute("Text") == "ดูสินค้า");
            Assert.Contains("DigitalProductIcon.IsVisible = digital;", LoadCheckoutSource());
        }

        [Fact]
        public void Checkout_DigitalDeliveryExplainsExplicitLaterRevealWithoutRequestingRecipient()
        {
            XDocument page = LoadCheckoutXaml();
            XElement panel = Named(page, "DigitalDeliveryPanel");

            Assert.Equal("False", (string?)panel.Attribute("IsVisible"));
            Assert.Contains(panel.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DigitalGameLabel");
            Assert.Contains(panel.Descendants(), element =>
                ((string?)element.Attribute("Text"))?.Contains("รายการซื้อ", StringComparison.Ordinal) == true);
            string source = LoadCheckoutSource();
            Assert.Contains("DigitalDeliveryPanel.IsVisible = digital;", source);
            Assert.Contains("RecipientFields.IsVisible = !digital;", source);
            Assert.Contains("DigitalGameLabel.Text = deal.Product.DigitalDetails?.GameName", source);
        }

        [Fact]
        public void Checkout_BreakdownSeparatesServerAmountsAndOmitsShippingForDigital()
        {
            XDocument page = LoadCheckoutXaml();
            XElement breakdown = Named(page, "PriceBreakdown");

            foreach (string row in new[] { "ItemPriceLabel", "ShippingRow", "ShippingFeeLabel",
                "BuyerFeeLabel", "BuyerTotalLabel" })
            {
                Assert.Contains(breakdown.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == row);
            }

            XElement total = Named(page, "BuyerTotalLabel");
            Assert.Equal("#F42F69", (string?)total.Attribute("TextColor"));
            string source = LoadCheckoutSource();
            Assert.Contains("ShippingRow.IsVisible = !digital;", source);
            Assert.Contains("FlowUi.Baht(deal.Amounts.ItemPriceMinor)", source);
            Assert.Contains("FlowUi.Baht(deal.Amounts.ShippingFeeMinor)", source);
            Assert.Contains("FlowUi.Baht(deal.Amounts.BuyerFeeMinor)", source);
            Assert.Contains("FlowUi.Baht(deal.Amounts.BuyerTotalMinor)", source);
        }

        [Fact]
        public void Checkout_InspectionAndQuoteAreServerDrivenAndRetryIsNotShownOverLoadedForm()
        {
            XDocument page = LoadCheckoutXaml();
            Assert.Contains(Named(page, "InspectionTermsRow").Descendants(), element =>
                (string?)element.Attribute("Clicked") == "OnTermsClicked");
            Assert.Contains(Named(page, "InspectionTermsRow").Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "InspectionLabel");
            Assert.Contains(page.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "QuoteExpiresLabel");
            Assert.Equal("False", (string?)Named(page, "ReloadButton").Attribute("IsVisible"));

            string source = LoadCheckoutSource();
            Assert.Contains("InspectionLabel.Text = $\"ตรวจรับ {deal.InspectionHours} ชั่วโมง\";", source);
            Assert.Contains("FlowUi.ThaiTime(deal.Quote!.ExpiresAt)", source);
            Assert.Contains("ReloadButton.IsVisible = true;", source);
            Assert.Contains("ReloadButton.IsVisible = false;", source);
        }

        [Fact]
        public void Checkout_RejectedOrderOffersReloadingAQuoteWithoutLosingTheError()
        {
            string source = LoadCheckoutSource();
            int rejectedOrder = source.IndexOf("_submissionUncertain = false;", StringComparison.Ordinal);
            int refresh = source.IndexOf("await FlowUi.RefreshCsrfAsync", rejectedOrder, StringComparison.Ordinal);

            Assert.True(rejectedOrder >= 0 && refresh > rejectedOrder);
            string failureHandler = source[rejectedOrder..refresh];
            Assert.Contains("Message.Text = FlowUi.Error(result);", failureHandler);
            Assert.Contains("ReloadButton.IsVisible = true;", failureHandler);
        }

        [Fact]
        public void Checkout_SubmissionErrorIsVisibleNextToConfirmationAndClearedOnRetry()
        {
            XDocument page = LoadCheckoutXaml();
            XElement inlineError = Named(page, "SubmitError");
            XElement createButton = Named(page, "CreateButton");

            Assert.Same(createButton.Parent, inlineError.Parent);
            Assert.Equal("False", (string?)inlineError.Attribute("IsVisible"));
            Assert.Equal("checkoutSubmitError", (string?)inlineError.Attribute("AutomationId"));

            string source = LoadCheckoutSource();
            Assert.Contains("SubmitError.IsVisible = false;", source);
            int validation = source.IndexOf("if ((!digital && (name.Length", StringComparison.Ordinal);
            int confirmation = source.IndexOf("PageRequestLease confirmation", validation, StringComparison.Ordinal);
            Assert.True(validation >= 0 && confirmation > validation);
            Assert.Contains("SubmitError.Text = Message.Text;", source[validation..confirmation]);
            int rejectedOrder = source.IndexOf("_submissionUncertain = false;", StringComparison.Ordinal);
            int refresh = source.IndexOf("await FlowUi.RefreshCsrfAsync", rejectedOrder, StringComparison.Ordinal);
            Assert.Contains("SubmitError.Text = Message.Text;", source[rejectedOrder..refresh]);
        }

        [Fact]
        public void Checkout_ShowsRecognizablePaymentNamesWithoutInventingSelectableMethods()
        {
            XDocument page = LoadCheckoutXaml();
            Assert.Contains(page.Descendants(), element =>
                (string?)element.Attribute("Text") == "วิธีชำระเงินที่ระบบรองรับ");
            Assert.DoesNotContain(Named(page, "PaymentMethods").Descendants(), element =>
                element.Name.LocalName == "Button");

            string source = LoadCheckoutSource();
            Assert.Contains("foreach (string method in deal.Quote!.AvailablePaymentMethods)", source);
            Assert.Contains("Text = PaymentMethodText(method)", source);
            Assert.Contains("case \"promptpay\":", source);
            Assert.Contains("return \"PromptPay\";", source);
            Assert.Contains("case \"card\":", source);
            Assert.Contains("return \"บัตรเครดิต / เดบิต\";", source);
            Assert.Contains("return method;", source);
        }

        private static XElement Named(XDocument document, string name)
        {
            return Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == name);
        }

        private static XDocument LoadCheckoutXaml()
        {
            return XDocument.Load(MobilePath("CheckoutPage.xaml"));
        }

        private static string LoadCheckoutSource()
        {
            return File.ReadAllText(MobilePath("CheckoutPage.xaml.cs"));
        }

        private static string MobilePath(string name)
        {
            DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null &&
                !Directory.Exists(Path.Combine(directory.FullName, "src", "Sure.Mobile")))
            {
                directory = directory.Parent;
            }

            Assert.NotNull(directory);
            return Path.Combine(directory!.FullName, "src", "Sure.Mobile", "Pages", name);
        }
    }
}
