using System.Xml.Linq;

namespace Sure.Mobile.Core.Tests
{
    public sealed class VisualShellTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2009/xaml";

        [Fact]
        public void MainPage_UsesNativeHeaderRoundedContentAndFixedBottomNavigation()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement root = document.Root!;
            XElement layout = Assert.Single(root.Elements(), element => element.Name.LocalName == "Grid");
            string rows = (string?)layout.Attribute("RowDefinitions") ?? "";

            Assert.Equal("Auto,*,Auto", rows);
            Assert.Contains(document.Descendants(), element => (string?)element.Attribute(Xaml + "Name") == "PageHeader");
            Assert.Contains(document.Descendants(), element => (string?)element.Attribute(Xaml + "Name") == "BottomNavigation");
            Assert.Contains(document.Descendants(), element => (string?)element.Attribute(Xaml + "Name") == "PageScroll");
        }

        [Fact]
        public void PhonePanel_UsesSuppliedArtworkAndRetainsOtpAndPolicyActions()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement phone = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PhonePanel");

            Assert.Contains(phone.Descendants(), element =>
                element.Name.LocalName == "Image" && (string?)element.Attribute("Source") == "auth_phone_art.png");
            Assert.Contains(phone.Descendants(), element => (string?)element.Attribute(Xaml + "Name") == "PhoneEntry");
            Assert.Contains(phone.Descendants(), element =>
                element.Name.LocalName == "SureFlatEntry" &&
                (string?)element.Attribute(Xaml + "Name") == "PhoneEntry");
            Assert.Contains(phone.Descendants(), element =>
                (string?)element.Attribute("Clicked") == "OnRequestOtpClicked");
            Assert.Contains(phone.Descendants(), element =>
                (string?)element.Attribute("Clicked") == "OnOpenPrivacyClicked");
        }

        [Fact]
        public void AccountView_UsesMaskedReadinessWithoutBankInput()
        {
            XDocument document = LoadMobileXaml("Pages/AccountPage.xaml");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BankAccountLast4Label");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BankReadinessLabel");
            Assert.DoesNotContain(document.Descendants(), element =>
                element.Name.LocalName == "Entry");
        }

        [Fact]
        public void RegistrationSuccess_ShowsNativeArtworkOnlyAfterConfirmedMember()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement success = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SuccessPanel");

            Assert.Contains(success.Descendants(), element =>
                element.Name.LocalName == "Image" &&
                (string?)element.Attribute("Source") == "auth_success_art.png");
            Assert.Contains(success.Descendants(), element =>
                (string?)element.Attribute("Clicked") == "OnStartUsingClicked");
        }

        [Fact]
        public void OtpCountdown_AndResendShareOneRow()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement expiry = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "OtpExpiryLabel");
            XElement resend = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ResendButton");

            Assert.Same(expiry.Parent, resend.Parent);
            Assert.Equal("Grid", expiry.Parent!.Name.LocalName);
        }

        [Fact]
        public void HomeShortcut_OpensSellerOrdersAndRetainsBuyerOrderButton()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement home = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "HomePanel");

            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute("Text") == "รายการขาย");
            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute("Clicked") == "OnOrdersClicked");
            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute("Tapped") == "OnSellerOrdersTapped");
        }

        [Fact]
        public void SellerShortcut_OpensSellerOrdersWhileBottomTabKeepsBuyerDefault()
        {
            string home = LoadMobileSource("MainPage.xaml.cs");
            string orders = LoadMobileSource("Pages/OrdersPage.xaml.cs");

            Assert.Contains("new OrdersPage(_apiClient, sellerFirst: true)", home);
            Assert.Contains("new OrdersPage(_apiClient)", home);
            Assert.Contains("_role = sellerFirst ? \"seller\" : \"buyer\";", orders);
        }

        [Fact]
        public void AndroidBack_UsesTheSameRootAccountNavigationAsHeaderBack()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");

            Assert.Contains("protected override bool OnBackButtonPressed()", source);
            Assert.Contains("OnHeaderBackRequested(this, EventArgs.Empty);", source);
        }

        [Fact]
        public void TabsAndBankShortcut_ResetTheSharedScrollPosition()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");
            int tabStart = source.IndexOf("private async void OnTabRequested(", StringComparison.Ordinal);
            int accountStart = source.IndexOf("private async void OnAccountClicked(", StringComparison.Ordinal);
            int phoneStart = source.IndexOf("private void OnPhoneModeClicked(", StringComparison.Ordinal);

            Assert.True(tabStart >= 0 && accountStart > tabStart && phoneStart > accountStart);
            string tabHandler = source[tabStart..accountStart];
            string bankHandler = source[accountStart..phoneStart];
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(
                tabHandler, @"PageScroll\.ScrollToAsync\(0, 0, false\)").Count);
            Assert.Contains("PageScroll.ScrollToAsync(0, 0, false)", bankHandler);
        }

        [Fact]
        public void CreateTab_AsksForProductTypeBeforeMakingAnyDraft()
        {
            string home = LoadMobileSource("MainPage.xaml.cs");
            string products = LoadMobileSource("Pages/ProductsPage.xaml.cs");

            Assert.Contains("new ProductsPage(_apiClient, startCreate: true)", home);
            Assert.Contains("if (_createNavigationPending)", home);
            Assert.Contains("if (_startCreate && !_createAttempted)", products);
            Assert.Contains("_createAttempted = true;", products);
            Assert.Contains("await ChooseProductTypeAsync();", products);
            Assert.DoesNotContain("DisplayActionSheetAsync(", products);
            Assert.Contains("new ProductTypeChooserPage(_client)", products);
            string chooser = LoadMobileSource("Pages/ProductTypeChooserPage.xaml.cs");
            Assert.Contains("_client.CreateProductAsync(productType, operation.Token)", chooser);
        }

        [Fact]
        public void CreateProduct_UsesReferenceStyleNativeTypeCardsBeforeCallingApi()
        {
            XDocument document = LoadMobileXaml("Pages/ProductTypeChooserPage.xaml");
            XElement physical = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PhysicalTypeCard");
            XElement digital = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DigitalTypeCard");

            Assert.Equal("OnPhysicalClicked", (string?)physical.Attribute("Clicked"));
            Assert.Equal("OnDigitalClicked", (string?)digital.Attribute("Clicked"));
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute("ImageSource") == "icon_package_filter_selected.png");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute("ImageSource") == "icon_gamepad_filter.png");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute("Text") == "ประเภทสินค้า");
            Assert.DoesNotContain(document.Descendants(), element =>
                element.Name.LocalName == "WebView");
        }

        [Fact]
        public void CreateProduct_AmbiguousNetworkFailureCannotBeRetriedWithoutRefreshingList()
        {
            string source = LoadMobileSource("Pages/ProductTypeChooserPage.xaml.cs");

            Assert.Contains("if (_busy || _creationUncertain)", source);
            Assert.Contains("result.FailureKind == ApiFailureKind.Network ||", source);
            Assert.Contains("result.FailureKind == ApiFailureKind.Protocol ||", source);
            Assert.Contains("(int?)result.StatusCode >= 500", source);
            Assert.Contains("PhysicalTypeCard.IsEnabled = !_creationUncertain;", source);
            Assert.Contains("DigitalTypeCard.IsEnabled = !_creationUncertain;", source);
            Assert.Contains("Navigation.InsertPageBefore(", source);
        }

        [Fact]
        public void CreateProduct_BlocksSystemBackDuringPostAndMarksCanceledPostUncertain()
        {
            string source = LoadMobileSource("Pages/ProductTypeChooserPage.xaml.cs");

            Assert.Contains("protected override bool OnBackButtonPressed()", source);
            Assert.Contains("if (_busy)", source);
            Assert.Contains("catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)",
                source);
            Assert.Contains("_creationUncertain = true;", source);
        }

        [Fact]
        public void CreateProduct_WhenResultIsUncertain_CannotSwitchModeWithoutReconciliation()
        {
            string source = LoadMobileSource("Pages/ProductTypeChooserPage.xaml.cs");
            string mode = source.Split("private async void OnModeClicked(")[1]
                .Split("private async void OnPhysicalClicked(")[0];

            Assert.Contains("if (_busy || _creationUncertain)", mode);
            Assert.Contains("ModeControl.IsEnabled = !_creationUncertain;", source);
        }

        [Fact]
        public void AccountSettings_ShowThreeFlatInformationRowsAndHeaderHelp()
        {
            XDocument account = LoadMobileXaml("Pages/AccountPage.xaml");
            XDocument header = LoadMobileXaml("Controls/SureHeader.xaml");
            foreach (string row in new[] { "TermsRow", "PrivacyRow", "HelpRow" })
            {
                Assert.Contains(account.Descendants(), element =>
                    element.Name.LocalName == "Grid" &&
                    (string?)element.Attribute(Xaml + "Name") == row);
            }

            Assert.DoesNotContain(account.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "TermsButton");
            Assert.Contains(header.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "HelpButton");
        }

        [Fact]
        public void SellerPreview_UsesReferenceSizedVisualBeforeSecondaryCounters()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement home = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "HomePanel");
            XElement photo = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductPreviewVisual");

            Assert.Equal("150", (string?)photo.Attribute("HeightRequest"));
            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductPreviewStatus");
        }

        [Fact]
        public void HomeEmptyState_SeparatesEmptyCardFromListingAndSecondaryActions()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement home = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "HomePanel");
            XElement empty = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "EmptySellingCard");

            Assert.Contains(empty.Descendants(), element =>
                element.Name.LocalName == "Image" &&
                (string?)element.Attribute("Source") == "icon_package_empty.png");
            Assert.Contains(empty.Descendants(), element =>
                (string?)element.Attribute("Text") == "ยังไม่มีรายการขาย");
            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SellingHeader");
            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductPreviewCard");
            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SecondaryHomeContent");
        }

        [Fact]
        public void V13Entry_OffersOnlyBuyerAndSellerChoicesWithoutOldHeading()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            XDocument orders = LoadMobileXaml("Pages/OrdersPage.xaml");
            XElement chooser = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ModeChoicePanel");

            Assert.Contains(chooser.Descendants(), element =>
                (string?)element.Attribute("Text") == "ซื้อ");
            Assert.Contains(chooser.Descendants(), element =>
                (string?)element.Attribute("Text") == "ขาย");
            Assert.DoesNotContain(home.Descendants(), element =>
                (string?)element.Attribute("Text") == "วันนี้อยากทำอะไร?");
            Assert.DoesNotContain(orders.Descendants(), element =>
                (string?)element.Attribute("Text") == "เปิดลิงก์ผู้ซื้อ");
        }

        [Fact]
        public void V13Entry_UsesCenteredOutlineCardsWithSeparateBuyerSellerIcons()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            XElement chooser = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ModeChoicePanel");

            Assert.Contains(chooser.Descendants(), element =>
                (string?)element.Attribute("Source") == "sure_mode_mark.png");
            Assert.Contains(chooser.Descendants(), element =>
                (string?)element.Attribute("Source") == "icon_bag_mode.png");
            Assert.Contains(chooser.Descendants(), element =>
                (string?)element.Attribute("Source") == "icon_package_mode.png");
            foreach (string name in new[] { "BuyerChoiceCard", "SellerChoiceCard" })
            {
                XElement card = Assert.Single(chooser.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == name);
                Assert.Equal("Border", card.Name.LocalName);
                Assert.Equal("76", (string?)card.Attribute("HeightRequest"));
            }
        }

        [Fact]
        public void V13BuyerHome_ShowsThreeCountersAndRecentOrderState()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            XElement buyer = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerHomePanel");
            XElement stats = Assert.Single(buyer.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerStatusGrid");
            Assert.Equal("*,*,*", (string?)stats.Attribute("ColumnDefinitions"));
            Assert.Contains(buyer.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerLatestOrders");
            Assert.Contains(buyer.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DigitalReadyButton");
            string source = LoadMobileSource("MainPage.xaml.cs");
            Assert.Contains("VisualOrderState.ListStatusTitle(order)", source);
            Assert.Contains("new OrderDetailPage(_apiClient, order.Id)", source);
        }

        [Fact]
        public void V13BuyerHeader_PlacesModeAndDeliveryNoticesInHeader()
        {
            XDocument header = LoadMobileXaml("Controls/SureHeader.xaml");
            XElement buyerControls = Assert.Single(header.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerControls");

            Assert.Equal("False", (string?)buyerControls.Attribute("IsVisible"));
            Assert.Contains(buyerControls.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerModeButton" &&
                (string?)element.Attribute("Clicked") == "OnModeClicked");
            Assert.Contains(buyerControls.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerNotificationsButton" &&
                (string?)element.Attribute("Clicked") == "OnNotificationsClicked");
            string home = LoadMobileSource("MainPage.xaml.cs");
            Assert.Contains("PageHeader.ModeRequested += OnSwitchModeClicked;", home);
            Assert.Contains("PageHeader.NotificationsRequested += OnNotificationsRequested;", home);
            Assert.Contains("PageHeader.PresentBuyer(", home);
        }

        [Fact]
        public void V13ModeNavigation_UsesThreeLabeledTabsForBuyerAndSeller()
        {
            XDocument navigation = LoadMobileXaml("Controls/SureBottomNavigation.xaml");
            XElement buyer = Assert.Single(navigation.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerTabs");
            XElement seller = Assert.Single(navigation.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SellerTabs");

            Assert.Equal("False", (string?)buyer.Attribute("IsVisible"));
            Assert.Equal(3, buyer.Descendants().Count(element => element.Name.LocalName == "Button"));
            Assert.Equal(3, seller.Descendants().Count(element => element.Name.LocalName == "Button"));
            Assert.Contains(buyer.Descendants(), element => (string?)element.Attribute("Text") == "รายการซื้อ");
            Assert.Contains(seller.Descendants(), element => (string?)element.Attribute("Text") == "รายการขาย");
            Assert.DoesNotContain(seller.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "CreatePill");
            string home = LoadMobileSource("MainPage.xaml.cs");
            Assert.Contains("BottomNavigation.SetMode(_activeMode);", home);
        }

        [Fact]
        public void V13SellerNavigation_SelectedPackageUsesIndigoOnPaleBackground()
        {
            string source = LoadMobileSource("Controls/SureBottomNavigation.xaml.cs");

            Assert.Contains("\"icon_package_nav_active\"", source);
            string path = FindMobilePath("Resources/Images/icon_package_nav_active.svg");
            Assert.True(File.Exists(path));
            string icon = File.ReadAllText(path);
            Assert.Contains("stroke=\"#3629B7\"", icon);
            Assert.Contains("Color.FromArgb(\"#F0ECFB\")", source);
        }

        [Fact]
        public void V13OrdersPage_UsesBuyerTabsForPurchasesAndSellerTabsForSales()
        {
            string source = LoadMobileSource("Pages/OrdersPage.xaml.cs");

            Assert.Contains("_role = sellerFirst ? \"seller\" : \"buyer\";", source);
            Assert.Contains("BottomNavigation.SetMode(sellerFirst ? \"seller\" : \"buyer\");", source);
        }

        [Fact]
        public void V13OrderDetailPage_RevealsTabsOnlyAfterViewerRoleIsKnown()
        {
            XDocument document = LoadMobileXaml("Pages/OrderDetailPage.xaml");
            XElement navigation = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BottomNavigation");
            Assert.Equal("False", (string?)navigation.Attribute("IsVisible"));

            string source = LoadMobileSource("Pages/OrderDetailPage.xaml.cs");
            Assert.Contains("BottomNavigation.SetMode(order.ViewerRole);", source);
            Assert.Contains("BottomNavigation.IsVisible = true;", source);
        }

        [Fact]
        public void V13OrderDetailPage_OrdersTabOpensListWhenEnteredFromHome()
        {
            string source = LoadMobileSource("Pages/OrderDetailPage.xaml.cs");

            Assert.Contains("Navigation.NavigationStack.OfType<OrdersPage>().Any()", source);
            Assert.Contains("new OrdersPage(_client, sellerFirst: _order?.ViewerRole == \"seller\")",
                source);
        }

        [Fact]
        public void V13OrdersList_UsesCompactRowsAndModeSpecificHeading()
        {
            XDocument document = LoadMobileXaml("Pages/OrdersPage.xaml");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "OrdersHeading");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "OrdersSubtitle");

            string source = LoadMobileSource("Pages/OrdersPage.xaml.cs");
            Assert.Contains("OrdersHeading.Text = sellerFirst ? \"รายการขาย\" : \"รายการซื้อ\";", source);
            Assert.Contains("HeightRequest = 62", source);
            Assert.Contains("icon_gamepad_buyer.png", source);
            Assert.Contains("icon_chevron.png", source);
            Assert.Contains("new TapGestureRecognizer()", source);
            Assert.DoesNotContain("Text = \"ติดตามรายการ  ›\"", source);
        }

        [Fact]
        public void V13OrdersTypeFilters_ShowReferenceIconsWithSelectedContrast()
        {
            XDocument document = LoadMobileXaml("Pages/OrdersPage.xaml");
            XElement physical = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PhysicalTypeButton");
            XElement digital = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DigitalTypeButton");

            Assert.Equal("icon_package_filter.png", (string?)physical.Attribute("ImageSource"));
            Assert.Equal("icon_gamepad_filter.png", (string?)digital.Attribute("ImageSource"));
            Assert.Equal("Left,4", (string?)physical.Attribute("ContentLayout"));
            Assert.Equal("Left,4", (string?)digital.Attribute("ContentLayout"));
            Assert.Equal("10,7", (string?)physical.Attribute("Padding"));
            Assert.Equal("10,7", (string?)digital.Attribute("Padding"));

            XDocument project = XDocument.Load(FindMobilePath("Sure.Mobile.csproj"));
            string[] filterImages =
            [
                "icon_package_filter.svg", "icon_package_filter_selected.svg",
                "icon_gamepad_filter.svg", "icon_gamepad_filter_selected.svg"
            ];
            foreach (string image in filterImages)
            {
                Assert.Contains(project.Descendants(), element =>
                    element.Name.LocalName == "MauiImage" &&
                    ((string?)element.Attribute("Update"))?.EndsWith(image,
                        StringComparison.Ordinal) == true &&
                    (string?)element.Attribute("BaseSize") == "16,16");
            }

            string source = LoadMobileSource("Pages/OrdersPage.xaml.cs");
            Assert.Contains("icon_package_filter_selected.png", source);
            Assert.Contains("icon_gamepad_filter_selected.png", source);
        }

        [Fact]
        public void V13OrdersList_HidesLoadMessageAfterSuccessfulResponse()
        {
            XDocument document = LoadMobileXaml("Pages/OrdersPage.xaml");
            XElement message = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "Message");

            Assert.Equal("False", (string?)message.Attribute("IsVisible"));
            string source = LoadMobileSource("Pages/OrdersPage.xaml.cs");
            Assert.Contains("Message.IsVisible = !string.IsNullOrEmpty(Message.Text);", source);
        }

        [Fact]
        public void V13BuyerOrdersHeader_OffersModeSwitchAndNotificationList()
        {
            XDocument document = LoadMobileXaml("Pages/OrdersPage.xaml");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "OrdersModeControl" &&
                (string?)element.Attribute("IsVisible") == "False");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "OrdersNotificationsButton" &&
                (string?)element.Attribute("Clicked") == "OnNotificationsClicked");
            string source = LoadMobileSource("Pages/OrdersPage.xaml.cs");
            Assert.Contains("await mainPage.SwitchModeFromNavigationAsync();", source);
            Assert.Contains("new NotificationsPage(_client, _role)", source);
        }

        [Fact]
        public void V13BuyerHeader_HidesModeSwitchWhenMemberHasOnlyBuyerMode()
        {
            string header = LoadMobileSource("Controls/SureHeader.xaml.cs");
            string home = LoadMobileSource("MainPage.xaml.cs");
            XDocument document = LoadMobileXaml("MainPage.xaml");

            Assert.Contains("BuyerModeCard.IsVisible = canSwitch;", header);
            Assert.Contains("PageHeader.PresentBuyer(greeting, canSwitch);", home);
            Assert.DoesNotContain(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerModeSwitchButton");
        }

        [Fact]
        public void V13BuyerHeader_UsesTranslucentWhiteInsteadOfOpaqueYellow()
        {
            XDocument document = LoadMobileXaml("Controls/SureHeader.xaml");
            XElement buyerMode = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerModeCard");
            XElement border = Assert.Single(buyerMode.Elements(), element =>
                element.Name.LocalName == "Border");

            Assert.Equal("#14FFFFFF", (string?)border.Attribute("BackgroundColor"));
            Assert.Equal("#33FFFFFF", (string?)border.Attribute("Stroke"));
        }

        [Fact]
        public void V13BuyerDashboard_MatchesCounterIconsAndTwoLineDeliveryNotice()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement buyer = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerHomePanel");

            foreach (string icon in new[]
            {
                "icon_truck_buyer.png",
                "icon_package_check_buyer.png",
                "icon_issue_buyer.png"
            })
            {
                Assert.Contains(buyer.Descendants(), element =>
                    (string?)element.Attribute("Source") == icon);
            }

            XElement notice = Assert.Single(buyer.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DigitalReadyNotice");
            Assert.Equal("False", (string?)notice.Attribute("IsVisible"));
            Assert.Contains(notice.Descendants(), element =>
                (string?)element.Attribute("Text") == "เปิดดูข้อมูลส่งมอบ");
        }

        [Fact]
        public void V13BuyerDashboard_UsesReferenceLucideIconShapes()
        {
            Assert.Contains("M14 18V6a2 2 0 0 0-2-2H4", LoadMobileSource(
                "Resources/Images/icon_truck_buyer.svg"));
            Assert.Contains("m16 17 2 2 4-4", LoadMobileSource(
                "Resources/Images/icon_package_check_buyer.svg"));
            Assert.Contains("M22 17a2 2 0 0 1-2 2H6.828", LoadMobileSource(
                "Resources/Images/icon_issue_buyer.svg"));
            Assert.Contains("M2.586 17.414", LoadMobileSource(
                "Resources/Images/icon_key_buyer.svg"));
            Assert.Contains("M17.32 5H6.68", LoadMobileSource(
                "Resources/Images/icon_gamepad_buyer.svg"));
        }

        [Fact]
        public void V13BuyerDashboard_ShowsRetryOnlyForFailedLoads()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            XElement retry = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerRetryButton");
            Assert.Equal("False", (string?)retry.Attribute("IsVisible"));

            string source = LoadMobileSource("MainPage.xaml.cs");
            Assert.Contains("BuyerRetryButton.IsVisible = false;", source);
            Assert.Contains("BuyerRetryButton.IsVisible = true;", source);
        }

        [Fact]
        public void V13BuyerLatestOrder_UsesReferenceSizedPhotoAndTrailingArrow()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");

            Assert.Contains("HeightRequest = 62", source);
            Assert.Contains("icon_gamepad_buyer.png", source);
            Assert.Contains("icon_chevron.png", source);
            Assert.Contains("order.Title.StartsWith(\"[DEV TEST]\"", source);
        }

        [Fact]
        public void V13Lists_OfferTypeFiltersSeparateFromStatusFilters()
        {
            XDocument products = LoadMobileXaml("Pages/ProductsPage.xaml");
            XElement productTypes = Assert.Single(products.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductTypeChips");
            Assert.Contains(productTypes.Descendants(), element =>
                (string?)element.Attribute("Text") == "สิ่งของ");
            Assert.Contains(productTypes.Descendants(), element =>
                (string?)element.Attribute("Text") == "ดิจิทัล");
            Assert.Contains(products.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "StatusPicker");

            XDocument orders = LoadMobileXaml("Pages/OrdersPage.xaml");
            XElement types = Assert.Single(orders.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductTypeChips");
            XElement statuses = Assert.Single(orders.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "OrderStatusChips");
            Assert.Contains(types.Descendants(), element =>
                (string?)element.Attribute("Text") == "สิ่งของ");
            Assert.Contains(types.Descendants(), element =>
                (string?)element.Attribute("Text") == "ดิจิทัล");
            Assert.Contains(statuses.Descendants(), element =>
                (string?)element.Attribute("Text") == "กำลังดำเนินการ");
            Assert.Contains(statuses.Descendants(), element =>
                (string?)element.Attribute("Text") == "เสร็จแล้ว");
            string source = LoadMobileSource("Pages/OrdersPage.xaml.cs");
            Assert.Contains("VisualOrderGroupFilter.Matches(order.Status, _statusGroup)", source);
            Assert.Contains("role, null, productType, deliveryStatus", source);
        }

        [Fact]
        public void V13SellerProducts_UsesCompactLinkedRowsAndReferenceEmptyState()
        {
            XDocument document = LoadMobileXaml("Pages/ProductsPage.xaml");
            XElement empty = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "EmptyProducts");
            XElement retry = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "RetryButton");
            string source = LoadMobileSource("Pages/ProductsPage.xaml.cs");

            Assert.Equal("False", (string?)empty.Attribute("IsVisible"));
            Assert.Equal("False", (string?)retry.Attribute("IsVisible"));
            Assert.Contains(empty.Descendants(), element =>
                (string?)element.Attribute("Text") == "เริ่มจากลิงก์แรกของคุณ");
            Assert.Contains(empty.Descendants(), element =>
                (string?)element.Attribute("Source") == "icon_link_empty.png");
            Assert.Contains("new ColumnDefinition { Width = 52 }", source);
            Assert.Contains("HeightRequest = 62", source);
            Assert.Contains("icon_chevron.png", source);
            Assert.DoesNotContain("revision {product.Revision}", source);
            Assert.Contains("EmptyProducts.IsVisible = Items.Children.Count == 0", source);
            Assert.Contains("RetryButton.IsVisible = true;", source);
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BottomNavigation");
        }

        [Fact]
        public void V13SellerProducts_FilteredEmptyStateDoesNotClaimNoLinksExist()
        {
            XDocument document = LoadMobileXaml("Pages/ProductsPage.xaml");
            string source = LoadMobileSource("Pages/ProductsPage.xaml.cs");

            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "EmptyHeading");
            Assert.Contains("if (_productType == \"all\" && StatusPicker.SelectedIndex == 0)", source);
            Assert.Contains("EmptyHeading.Text = \"ยังไม่มีรายการในหมวดนี้\";", source);
        }

        [Fact]
        public void V13SellerProducts_SalesTabDoesNotReactivateRootBeforeOpeningOrders()
        {
            string source = LoadMobileSource("Pages/ProductsPage.xaml.cs");

            Assert.Contains(
                "Navigation.InsertPageBefore(new OrdersPage(_client, sellerFirst: true), this);",
                source);
            Assert.DoesNotContain(
                "await Navigation.PopToRootAsync(VisualTransition.UsePlatformSlide);\r\n" +
                "                await Navigation.PushAsync(new OrdersPage",
                source);
        }

        [Fact]
        public void V13SellerLinks_LeavesFooterUnselectedOutsideTheThreeRootTabs()
        {
            string products = LoadMobileSource("Pages/ProductsPage.xaml.cs");
            string footer = LoadMobileSource("Controls/SureBottomNavigation.xaml.cs");

            Assert.Contains("BottomNavigation.Select(null);", products);
            Assert.Contains("public void Select(MainTab? tab)", footer);
        }

        [Fact]
        public void V13SellerLinks_CancelingCreateTabLoadsExistingProducts()
        {
            string source = LoadMobileSource("Pages/ProductsPage.xaml.cs");

            Assert.Contains("bool started = await ChooseProductTypeAsync();", source);
            Assert.Contains("if (!started && _active)", source);
            Assert.Contains("private async Task<bool> ChooseProductTypeAsync()", source);
        }

        [Fact]
        public void V13SellerLinks_RetryOfNextPageRetainsCursorAndExistingRows()
        {
            string source = LoadMobileSource("Pages/ProductsPage.xaml.cs");

            Assert.Contains("_retryMore = more;", source);
            Assert.Contains("await LoadAsync(_retryMore);", source);
        }

        [Fact]
        public void V13SellerLinks_ListCompletesBeforeCoverRequestsFinish()
        {
            string source = LoadMobileSource("Pages/ProductsPage.xaml.cs");
            int finish = source.IndexOf("_loads.Finish(load, result.Data.NextCursor, true);",
                StringComparison.Ordinal);
            int photos = source.IndexOf("await Task.WhenAll(coverTasks);",
                StringComparison.Ordinal);

            Assert.True(finish > 0 && photos > finish);
            Assert.Contains("Loading.IsRunning = false;", source[finish..photos]);
            Assert.Contains("Items.Children.Contains(item)", source);
        }

        [Fact]
        public void V13SellerLinks_UsesReadableDarkStatusIconsOnWhitePage()
        {
            string source = LoadMobileSource("Pages/ProductsPage.xaml.cs");

            Assert.Contains("OrderDetailPage.SetLightStatusBar(true);", source);
            Assert.Contains("OrderDetailPage.SetLightStatusBar(false);", source);
        }

        [Fact]
        public void V13SellerHome_CreateShortcutOpensProductTypeChooser()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");
            int start = source.IndexOf("private void OnProductsTapped(", StringComparison.Ordinal);
            int end = source.IndexOf("private async void OnSellerOrdersTapped(", StringComparison.Ordinal);

            Assert.True(start >= 0 && end > start);
            Assert.Contains("OnTabRequested(sender, MainTab.Create);", source[start..end]);
        }

        [Fact]
        public void V13SellerHome_PutsModeSwitchInHeaderWithoutExtraContentRow()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            XDocument header = LoadMobileXaml("Controls/SureHeader.xaml");
            XElement seller = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "HomePanel");
            XElement sellerMode = Assert.Single(header.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SellerModeButton");

            Assert.DoesNotContain(seller.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SellerModeSwitchButton");
            Assert.Equal("OnModeClicked", (string?)sellerMode.Attribute("Clicked"));
            Assert.Contains("PageHeader.PresentSeller(greeting, canSwitch);",
                LoadMobileSource("MainPage.xaml.cs"));
        }

        [Fact]
        public void V13SellerHome_ShortcutsHaveReferenceTileShadows()
        {
            XDocument styles = LoadMobileXaml("Resources/Styles/Styles.xaml");
            XElement shortcut = Assert.Single(styles.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Key") == "ShortcutTileStyle");

            Assert.Contains(shortcut.Descendants(), element =>
                element.Name.LocalName == "Shadow" &&
                (string?)element.Attribute("Opacity") == "0.08");
        }

        [Fact]
        public void V13SellerHome_HidesDuplicateFinancialDetailsBelowPreview()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");
            int start = source.IndexOf("private void SetHomeSalesState(", StringComparison.Ordinal);
            int end = source.IndexOf("private void ", start + 1, StringComparison.Ordinal);

            Assert.True(start >= 0 && end > start);
            Assert.Contains("SecondaryHomeContent.IsVisible = false;", source[start..end]);
        }

        [Fact]
        public void V13SellerHome_UsesCompactReferenceSizedProductPreview()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            XElement preview = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductPreviewVisual");
            XElement title = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductPreviewTitle");
            XElement price = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductPreviewPrice");

            Assert.Equal("150", (string?)preview.Attribute("HeightRequest"));
            Assert.Equal("12", (string?)title.Attribute("FontSize"));
            Assert.Equal("12", (string?)price.Attribute("FontSize"));
        }

        [Fact]
        public void V13SellerHome_ShowsReferenceChecklistOnlyWithActivePreviewAndLabelsTestCard()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            string source = LoadMobileSource("MainPage.xaml.cs");
            XElement checklist = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SellerChecklistPrompt");
            XElement badge = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SellerDemoBadge");

            Assert.Equal("False", (string?)checklist.Attribute("IsVisible"));
            Assert.Equal("False", (string?)badge.Attribute("IsVisible"));
            Assert.Contains(checklist.Descendants(), element =>
                (string?)element.Attribute("Clicked") == "OnAccountClicked");
            Assert.Contains("SellerChecklistPrompt.IsVisible = active;", source);
            Assert.Contains("SellerDemoBadge.IsVisible = member.DisplayName.StartsWith", source);
        }

        [Fact]
        public void SellerBalance_RetainsConfirmedValueDuringRefreshAndClearsOnIdentityChange()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");
            int member = source.IndexOf("private void ShowMember(", StringComparison.Ordinal);
            int state = source.IndexOf("private void SetHomeSalesState(", StringComparison.Ordinal);
            int dashboard = source.IndexOf("private async Task LoadDashboardAsync(", StringComparison.Ordinal);
            int buyer = source.IndexOf("private async Task LoadBuyerDashboardAsync(", StringComparison.Ordinal);

            Assert.Contains("ResetSellerBalance();", source[member..state]);
            Assert.DoesNotContain("ResetSellerBalance();", source[dashboard..buyer]);
            Assert.Contains("BalanceAmountLabel.Text = \"—\";", source);
            Assert.Contains("BalanceAmountLoading.IsRunning = true;", source[dashboard..buyer]);
            Assert.Contains("if (!_sellerBalanceLoad.HasConfirmed)", source[dashboard..buyer]);
        }

        [Fact]
        public void HomeDashboards_LoadValuesInsideCardsWithoutGlobalLoadingCopy()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            XElement amount = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BalanceAmountLabel");
            XElement balanceSpinner = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BalanceAmountLoading");
            XElement buyer = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "BuyerStatusGrid");

            Assert.Same(amount.Parent, balanceSpinner.Parent);
            Assert.DoesNotContain("กำลังโหลด", (string?)amount.Attribute("Text") ?? "");
            foreach (string name in new[] { "Awaiting", "Inspection", "Issue" })
            {
                XElement value = Assert.Single(buyer.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == "Buyer" + name + "Label");
                XElement spinner = Assert.Single(buyer.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == "Buyer" + name + "Loading");
                Assert.Same(value.Parent, spinner.Parent);
            }

            string source = LoadMobileSource("MainPage.xaml.cs");
            Assert.DoesNotContain("BuyerHomeLoading.IsVisible = true;", source);
            Assert.Contains("LoadingStrip.IsVisible = busy && IsActionProgressScreen(_activeScreen);",
                source);
            Assert.Contains("LoadingStrip.IsVisible = _busy && IsActionProgressScreen(screen);",
                source);
        }

        [Fact]
        public void SellerBalance_StopsSpinnerWhenAmountArrivesBeforePreviewPhotoFetch()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");
            int amount = source.IndexOf("BalanceAmountLabel.Text = Money(dashboard.PendingAmountMinor);",
                StringComparison.Ordinal);
            int preview = source.IndexOf("await LoadProductPreviewAsync(operation,", amount,
                StringComparison.Ordinal);

            Assert.True(amount >= 0 && preview > amount);
            string afterAmount = source[amount..preview];
            Assert.Contains("BalanceAmountLoading.IsRunning = false;", afterAmount);
            Assert.Contains("BalanceAmountLoading.IsVisible = false;", afterAmount);
        }

        [Fact]
        public void BootstrapAndPolicy_ShowLocalSpinnersWithoutVisibleLoadingText()
        {
            XDocument document = LoadMobileXaml("MainPage.xaml");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "StartupLoading");
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PolicyLoading");
            Assert.DoesNotContain(document.Descendants(), element =>
                ((string?)element.Attribute("Text"))?.Contains("กำลังโหลด") == true);

            string source = LoadMobileSource("MainPage.xaml.cs");
            Assert.Contains("PolicyContentLabel.Text = \"\";", source);
            Assert.Contains("PolicyLoading.IsRunning = true;", source);
            Assert.Contains("PolicyLoading.IsRunning = false;", source);
            Assert.Contains("private static bool IsActionProgressScreen(Screen screen)", source);
            Assert.DoesNotContain("DashboardMessage.Text = \"กำลังโหลด", source);
            Assert.DoesNotContain("SetBusy(true, \"กำลังโหลด", source);
        }

        [Fact]
        public void SellerBalance_DoesNotDescribeAppliedBuyerPaymentsAsUnpaid()
        {
            string source = LoadMobileSource("MainPage.xaml.cs");

            Assert.Contains("ยังไม่จ่ายถึงบัญชีผู้ขาย", source);
            Assert.DoesNotContain("ไม่ใช่เงินที่จ่ายแล้ว", source);
        }

        [Fact]
        public void SellerPreview_PhotoFetchFailureShowsRetryRatherThanClaimingNoPhoto()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            XElement retry = Assert.Single(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PreviewRetryButton");
            string source = LoadMobileSource("MainPage.xaml.cs");

            Assert.Equal("False", (string?)retry.Attribute("IsVisible"));
            Assert.Contains("PreviewRetryButton.IsVisible = true;", source);
            Assert.Contains("PreviewRetryButton.IsVisible = false;", source);
            Assert.Contains("โหลดรูปสินค้าไม่สำเร็จ", source);
        }

        [Fact]
        public void V13SellerHome_RecentOrderUsesApiSnapshotAndOpensItsTracking()
        {
            XDocument home = LoadMobileXaml("MainPage.xaml");
            string source = LoadMobileSource("MainPage.xaml.cs");

            Assert.Contains(home.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "ProductPreviewNumber");
            Assert.Contains("dashboard.LatestOrders.FirstOrDefault()", source);
            Assert.Contains("ProductPreviewNumber.Text = order?.OrderNumber", source);
            Assert.Contains("VisualOrderState.ListStatusTitle(order)", source);
            Assert.Contains("new OrderDetailPage(_apiClient, _previewOrderId.Value)", source);
        }

        [Fact]
        public void V13SellerHeader_BellOpensApiBackedNotifications()
        {
            XDocument header = LoadMobileXaml("Controls/SureHeader.xaml");
            string source = LoadMobileSource("MainPage.xaml.cs");

            Assert.Contains(header.Descendants(), element =>
                (string?)element.Attribute("Source") == "icon_bell_white.png" &&
                element.Ancestors().Any(ancestor =>
                    (string?)ancestor.Attribute(Xaml + "Name") == "SellerControls"));
            Assert.Contains("new NotificationsPage(_apiClient, _activeMode)", source);
        }

        [Fact]
        public void V13Notifications_SeparatesLoadingEmptyErrorAndPagination()
        {
            XDocument notifications = LoadMobileXaml("Pages/NotificationsPage.xaml");
            string source = LoadMobileSource("Pages/NotificationsPage.xaml.cs");

            foreach (string name in new[] { "NoticeItems", "NoticeEmpty", "NoticeError",
                         "NoticeLoading", "NoticeMore" })
            {
                Assert.Contains(notifications.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == name);
            }

            Assert.Contains(notifications.Descendants(), element =>
                (string?)element.Attribute("Text") == "ข้อมูลการส่งมอบจะแสดงที่นี่");
            Assert.Contains(notifications.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "NoticeModeControl");
            Assert.Contains("NoticePresentation.IsRelevant(order, _role)", source);
            Assert.Contains("GetOrdersAsync(", source);
            Assert.Contains("new OrderDetailPage(_client, order.Id)", source);
            Assert.Contains("await mainPage.SwitchModeFromNavigationAsync();", source);
            Assert.Contains("nav_orders_buyer_active.png", source);
            Assert.Contains("icon_key_buyer.png", source);
            Assert.Contains("new BoxView", source);
            Assert.Contains(notifications.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "NoticeNextHint");
            Assert.DoesNotContain("while (relevantCount == 0 && cursor != null)", source);
            Assert.Contains("NoticeNextHint.IsVisible = NoticeItems.Children.Count == 0 && _nextCursor != null;", source);
        }

        [Fact]
        public void V13Notifications_BellsAndReadyDeliveryOpenTheNotificationList()
        {
            string main = LoadMobileSource("MainPage.xaml.cs");
            string orders = LoadMobileSource("Pages/OrdersPage.xaml.cs");

            Assert.Contains("new NotificationsPage(_apiClient, _activeMode)", main);
            Assert.Contains("new NotificationsPage(_client, _role)", orders);
        }

        [Fact]
        public void V13DigitalEditor_KeepsPrivateDeliverySeparateFromPublicFields()
        {
            XDocument document = LoadMobileXaml("Pages/ProductEditorPage.xaml");
            XElement secret = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "DeliveryContentEditor");
            XElement search = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "GameSearchEntry");

            Assert.Equal("Editor", secret.Name.LocalName);
            Assert.Equal("SureFlatEntry", search.Name.LocalName);
            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "SaveDeliveryButton");
            Assert.DoesNotContain(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PlatformEntry");
        }

        [Fact]
        public void V13DigitalOrder_HasExplicitRevealAndPrivateOverlay()
        {
            XDocument document = LoadMobileXaml("Pages/OrderDetailPage.xaml");
            XElement overlay = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "RevealOverlay");

            Assert.Contains(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "RevealButton" &&
                (string?)element.Attribute("Clicked") == "OnRevealClicked");
            Assert.Contains(overlay.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "RevealedContent");
            string source = LoadMobileSource("Pages/OrderDetailPage.xaml.cs");
            Assert.Contains("ClearRevealedContent();", source);
            Assert.Contains("RevealDigitalDeliveryAsync(", source);
        }

        [Fact]
        public void V13DigitalOrder_RevealCanOpenWithoutShowingIssueDialog()
        {
            XDocument document = LoadMobileXaml("Pages/OrderDetailPage.xaml");
            XElement pageGrid = Assert.Single(document.Root!.Elements(), element =>
                element.Name.LocalName == "Grid");
            XElement reveal = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "RevealOverlay");
            XElement issue = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "IssueOverlay");

            Assert.Same(pageGrid, reveal.Parent);
            Assert.Same(pageGrid, issue.Parent);
            Assert.Equal("False", (string?)reveal.Attribute("IsVisible"));
            Assert.True((int?)reveal.Attribute("ZIndex") > (int?)issue.Attribute("ZIndex"));
        }

        [Fact]
        public void V13DigitalCheckout_SeparatesRecipientAndPhotoFields()
        {
            XDocument checkout = LoadMobileXaml("Pages/CheckoutPage.xaml");
            XElement recipient = Assert.Single(checkout.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "RecipientFields");
            XElement imagery = Assert.Single(checkout.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "PhysicalPhoto");

            Assert.Contains(recipient.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "AddressEntry");
            Assert.Contains(imagery.Descendants(), element =>
                (string?)element.Attribute(Xaml + "Name") == "Photos");
            string source = LoadMobileSource("Pages/CheckoutPage.xaml.cs");
            Assert.Contains("deal.Product.ProductType == \"digital\"", source);
        }

        [Fact]
        public void V13ExternalDealLink_UsesAndroidShareTargetWithoutAnOpenLinkMenu()
        {
            string activity = LoadMobileSource("Platforms/Android/MainActivity.cs");
            string root = LoadMobileSource("MainPage.xaml.cs");
            XDocument orders = LoadMobileXaml("Pages/OrdersPage.xaml");

            Assert.Contains("Intent.ActionSend", activity);
            Assert.Contains("ProductShareLink.TryCreate", root);
            Assert.Contains("new DealPage(_apiClient, link.Url)", root);
            Assert.DoesNotContain(orders.Descendants(), element =>
                (string?)element.Attribute("Text") == "เปิดลิงก์ผู้ซื้อ");
        }

        [Fact]
        public void AndroidInputControls_RemoveTheNativeUnderlineForEveryFieldType()
        {
            string activity = LoadMobileSource("Platforms/Android/MainActivity.cs");

            foreach (string handler in new[] { "EntryHandler", "PickerHandler", "EditorHandler" })
            {
                Assert.Contains($"{handler}.Mapper.AppendToMapping(", activity);
            }

            Assert.DoesNotContain("view is SureFlatEntry", activity);
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(
                activity, @"handler\.PlatformView\.BackgroundTintList\s*=").Count);
        }

        [Fact]
        public void FieldsWithoutNativeUnderline_KeepVisibleBordersForShippingAndPhotoCaptions()
        {
            XDocument order = LoadMobileXaml("Pages/OrderDetailPage.xaml");
            string editorSource = LoadMobileSource("Pages/ProductEditorPage.xaml.cs");

            foreach (string field in new[] { "CarrierPicker", "TrackingEntry" })
            {
                XElement input = Assert.Single(order.Descendants(), element =>
                    (string?)element.Attribute(Xaml + "Name") == field);
                Assert.Equal("Border", input.Parent!.Name.LocalName);
            }

            Assert.Contains("Style = (Style)Resources[\"FieldFrame\"]", editorSource);
            Assert.Contains("Content = caption", editorSource);
        }

        private static string LoadMobileSource(string relativePath)
        {
            return File.ReadAllText(FindMobilePath(relativePath));
        }

        private static XDocument LoadMobileXaml(string relativePath)
        {
            return XDocument.Load(FindMobilePath(relativePath));
        }

        private static string FindMobilePath(string relativePath)
        {
            DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "src", "Sure.Mobile")))
            {
                directory = directory.Parent;
            }

            Assert.NotNull(directory);
            return Path.Combine(directory!.FullName, "src", "Sure.Mobile",
                relativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
