using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class VisualOrderStateTests
    {
        [Theory]
        [InlineData("inspection", "buyer", "รอตรวจรับ", "ตรวจรับ 24 ชั่วโมง")]
        [InlineData("inspection", "seller", "รอตรวจรับ", "ตรวจรับ 24 ชั่วโมง")]
        [InlineData("issue_open", "buyer", "กำลังตรวจสอบปัญหา", "แจ้งปัญหาแล้ว")]
        [InlineData("issue_open", "seller", "กำลังตรวจสอบปัญหา", "แจ้งปัญหาแล้ว")]
        [InlineData("completed", "buyer", "ตรวจรับแล้ว", "ตรวจรับแล้ว")]
        [InlineData("completed", "seller", "กำลังจ่ายให้ผู้ขาย", "ตรวจรับแล้ว")]
        public void ForOrder_UsesServerStatusAndEvidenceToDescribeTracking(
            string status, string role, string heading, string thirdStep)
        {
            OrderResponse order = MakeOrder(status, role);
            if (status == "issue_open")
            {
                order.Issue = new OrderIssueResponse
                {
                    Description = "สินค้ามีรอย",
                    OpenedAt = order.CreatedAt
                };
            }
            if (status == "completed")
            {
                order.BuyerConfirmedAt = order.CreatedAt;
                order.ReleaseEligibleAt = order.CreatedAt;
            }

            VisualOrderState visual = VisualOrderState.ForOrder(order);

            Assert.Equal(heading, visual.Heading);
            Assert.Equal(thirdStep, visual.Steps[2].Title);
            Assert.Equal(4, visual.Steps.Length);
        }

        [Fact]
        public void ForOrder_WhenDeadlineExpiredOnPhone_ButServerAllowsActions_StillOffersActions()
        {
            OrderResponse order = MakeOrder("inspection", "buyer");
            order.InspectionDeadlineAt = DateTimeOffset.UtcNow.AddDays(-50);
            order.AllowedActions = ["confirm_receipt", "report_issue"];

            VisualOrderState visual = VisualOrderState.ForOrder(order);

            Assert.True(visual.CanConfirm);
            Assert.True(visual.CanReportIssue);
            Assert.Equal(order.InspectionDeadlineAt, visual.DeadlineAt);
        }

        [Theory]
        [InlineData("awaiting_shipment", false, "พร้อมรับข้อมูล", "ยังไม่เปิดข้อมูล")]
        [InlineData("inspection", true, "เปิดข้อมูลแล้ว", "เปิดข้อมูลแล้ว")]
        public void ForOrder_DigitalWithoutShipment_UsesRevealInsteadOfCarrier(
            string status, bool revealed, string stepTitle, string stepDetail)
        {
            OrderResponse order = MakeOrder(status, "buyer");
            order.ProductType = "digital";
            order.Agreement.Product.ProductType = "digital";
            order.Shipment = null;
            order.DigitalDelivery = new DigitalDeliveryResponse
            {
                Status = revealed ? "revealed" : "ready",
                FirstRevealedAt = revealed ? order.CreatedAt : null
            };

            VisualOrderState visual = VisualOrderState.ForOrder(order);

            Assert.Equal(stepTitle, visual.Steps[1].Title);
            Assert.Contains(stepDetail, visual.Steps[1].Detail);
            Assert.Equal(revealed, visual.Steps[1].Complete);
        }

        [Theory]
        [InlineData("ready", "พร้อมรับข้อมูล")]
        [InlineData("locked", "รอข้อมูลส่งมอบ")]
        [InlineData("unavailable", "ยังไม่พร้อมให้บริการ")]
        public void ListStatusTitle_DigitalWaitingForReveal_DoesNotSayShipping(
            string deliveryStatus, string expected)
        {
            OrderListItemResponse order = new OrderListItemResponse
            {
                ProductType = "digital",
                Status = "awaiting_shipment",
                DigitalDelivery = new DigitalDeliveryResponse { Status = deliveryStatus }
            };

            Assert.Equal(expected, VisualOrderState.ListStatusTitle(order));
        }

        [Fact]
        public void ForOrder_WhenCompletedWithoutConfirmedPayout_NeverCallsItPaid()
        {
            OrderResponse order = MakeOrder("completed", "seller");
            order.ReleaseEligibleAt = order.CreatedAt;
            order.Payout = new PayoutSummaryResponse { Status = "processing" };

            VisualOrderState visual = VisualOrderState.ForOrder(order);

            Assert.Equal("กำลังดำเนินการจ่ายเงิน", visual.MoneyStatus);
            Assert.False(visual.Steps[3].Complete);
            Assert.False(visual.PayoutConfirmed);
        }

        [Theory]
        [InlineData("seller", "การจ่ายผู้ขายไม่สำเร็จ")]
        [InlineData("buyer", "ตรวจรับแล้ว")]
        public void ForOrder_WhenProviderReportsFailedPayout_ShowsFailedPendingReview(
            string role, string expectedHeading)
        {
            OrderResponse order = MakeOrder("completed", role);
            order.Payout = new PayoutSummaryResponse { Status = "failed" };

            VisualOrderState visual = VisualOrderState.ForOrder(order);

            Assert.Equal(expectedHeading, visual.Heading);
            Assert.Equal("จ่ายไม่สำเร็จ · รอตรวจสอบ", visual.MoneyStatus);
            Assert.Equal("ผู้ให้บริการแจ้งว่าจ่ายไม่สำเร็จ · รอตรวจสอบ", visual.Steps[3].Detail);
            Assert.False(visual.PayoutConfirmed);
            Assert.False(visual.Steps[3].Complete);
        }

        [Fact]
        public void ForOrder_WhenPayoutStillPending_DoesNotDescribeItAsProcessing()
        {
            OrderResponse order = MakeOrder("completed", "seller");
            order.Payout = new PayoutSummaryResponse { Status = "pending" };

            VisualOrderState visual = VisualOrderState.ForOrder(order);

            Assert.Equal("รอผลจ่ายผู้ขาย", visual.MoneyStatus);
            Assert.Equal("รอผลยืนยันจากผู้ให้บริการ", visual.Steps[3].Detail);
            Assert.False(visual.PayoutConfirmed);
        }

        [Fact]
        public void ForOrder_WhenProviderConfirmsPayout_ShowsPaid()
        {
            OrderResponse order = MakeOrder("completed", "seller");
            order.Payout = new PayoutSummaryResponse
            {
                Status = "succeeded",
                PaidAt = order.CreatedAt
            };

            Assert.True(VisualOrderState.ForOrder(order).PayoutConfirmed);
            Assert.Equal("จ่ายให้ผู้ขายแล้ว", VisualOrderState.ForOrder(order).MoneyStatus);
        }

        [Fact]
        public void ForOrder_WhenInspectionElapsedOnServer_UsesReleaseEligibilityWithoutPhoneClock()
        {
            OrderResponse order = MakeOrder("completed", "seller");
            order.BuyerConfirmedAt = null;
            order.ReleaseEligibleAt = order.CreatedAt;

            VisualOrderState visual = VisualOrderState.ForOrder(order);

            Assert.Equal("ครบกำหนดตรวจรับ", visual.Steps[2].Title);
            Assert.True(visual.Steps[2].Complete);
            Assert.False(visual.PayoutConfirmed);
        }

        [Theory]
        [InlineData("buyer", "succeeded", "จ่ายให้ผู้ขายแล้ว")]
        [InlineData("seller", "succeeded", "จ่ายให้ผู้ขายแล้ว")]
        [InlineData("buyer", "failed", "จ่ายไม่สำเร็จ · รอตรวจสอบ")]
        [InlineData("seller", "failed", "จ่ายไม่สำเร็จ · รอตรวจสอบ")]
        [InlineData("seller", "pending", "รอผลจ่ายผู้ขาย")]
        [InlineData("seller", "processing", "กำลังดำเนินการจ่ายเงิน")]
        [InlineData("buyer", null, "ตรวจรับแล้ว · รอผลจ่ายผู้ขาย")]
        public void ListStatusTitle_WhenCompleted_ReflectsServerPayoutStatus(
            string role, string? payoutStatus, string expectedTitle)
        {
            OrderListItemResponse order = new OrderListItemResponse
            {
                ViewerRole = role,
                Status = "completed",
                PayoutStatus = payoutStatus
            };

            Assert.Equal(expectedTitle, VisualOrderState.ListStatusTitle(order));
        }

        [Fact]
        public void ListStatusTitle_WhenIssueOpen_DoesNotOverrideIssueWithPayoutStatus()
        {
            OrderListItemResponse order = new OrderListItemResponse
            {
                Status = "issue_open",
                PayoutStatus = "succeeded"
            };

            Assert.Equal("กำลังตรวจสอบปัญหา", VisualOrderState.ListStatusTitle(order));
        }

        [Theory]
        [InlineData("Account", OrderRootTab.Account)]
        [InlineData("Home", OrderRootTab.Home)]
        [InlineData("Orders", OrderRootTab.None)]
        [InlineData("Create", OrderRootTab.None)]
        public void RootTabFor_WhenOrdersTabSelected_DistinguishesAccountFromHome(
            string tabName, OrderRootTab expectedRootTab)
        {
            Assert.Equal(expectedRootTab, VisualOrderNavigation.RootTabFor(tabName));
        }

        private static OrderResponse MakeOrder(string status, string role)
        {
            return new OrderResponse
            {
                Id = Guid.NewGuid(),
                ViewerRole = role,
                Status = status,
                CreatedAt = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero),
                Agreement = new OrderAgreementResponse
                {
                    Product = new ProductSnapshotResponse(),
                    Amounts = new AmountResponse(),
                    InspectionHours = 24
                },
                Shipment = new OrderShipmentResponse
                {
                    Carrier = "thai_post",
                    TrackingNumber = "TRACK12345",
                    ShippedAt = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero),
                    DeliveredAt = new DateTimeOffset(2026, 12, 2, 11, 0, 0, TimeSpan.Zero)
                },
                Payment = new PaymentSummaryResponse
                {
                    Status = "succeeded",
                    AppliedAt = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero)
                },
                AllowedActions = []
            };
        }
    }
}
