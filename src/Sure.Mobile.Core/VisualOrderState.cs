namespace Sure.Mobile.Core
{
    public enum OrderRootTab
    {
        None,
        Home,
        Account
    }

    public static class VisualOrderNavigation
    {
        public static OrderRootTab RootTabFor(string tabName)
        {
            if (string.Equals(tabName, "Account", StringComparison.Ordinal))
            {
                return OrderRootTab.Account;
            }
            if (string.Equals(tabName, "Home", StringComparison.Ordinal))
            {
                return OrderRootTab.Home;
            }
            return OrderRootTab.None;
        }
    }

    public sealed class VisualOrderStep
    {
        public string Title { get; set; } = "";
        public string Detail { get; set; } = "";
        public bool Complete { get; set; }
        public bool Current { get; set; }
    }

    public sealed class VisualOrderState
    {
        public string Heading { get; private set; } = "";
        public string MoneyStatus { get; private set; } = "";
        public DateTimeOffset? DeadlineAt { get; private set; }
        public bool CanConfirm { get; private set; }
        public bool CanReportIssue { get; private set; }
        public bool PayoutConfirmed { get; private set; }
        public VisualOrderStep[] Steps { get; private set; } = [];

        public static string ListStatusTitle(OrderListItemResponse order)
        {
            ArgumentNullException.ThrowIfNull(order);

            switch (order.Status)
            {
                case "awaiting_payment": return "รอชำระเงิน";
                case "awaiting_shipment":
                {
                    if (order.ProductType == "digital")
                    {
                        if (order.DigitalDelivery?.Status == "ready")
                        {
                            return "พร้อมรับข้อมูล";
                        }
                        if (order.DigitalDelivery?.Status == "unavailable")
                        {
                            return "ยังไม่พร้อมให้บริการ";
                        }
                        return "รอข้อมูลส่งมอบ";
                    }
                    return "รอจัดส่ง";
                }
                case "shipped": return "กำลังจัดส่ง";
                case "inspection": return "รอตรวจรับ";
                case "issue_open": return "กำลังตรวจสอบปัญหา";
                case "cancelled": return "ยกเลิกรายการ";
                case "completed":
                {
                    if (order.PayoutStatus == "succeeded")
                    {
                        return "จ่ายให้ผู้ขายแล้ว";
                    }
                    if (order.PayoutStatus == "failed")
                    {
                        return "จ่ายไม่สำเร็จ · รอตรวจสอบ";
                    }
                    if (order.PayoutStatus == "processing")
                    {
                        return "กำลังดำเนินการจ่ายเงิน";
                    }
                    if (order.PayoutStatus == "pending")
                    {
                        return "รอผลจ่ายผู้ขาย";
                    }
                    return "ตรวจรับแล้ว · รอผลจ่ายผู้ขาย";
                }
                default: return "ตรวจสอบสถานะ";
            }
        }

        public static VisualOrderState ForOrder(OrderResponse order)
        {
            ArgumentNullException.ThrowIfNull(order);

            bool issueOpen = order.Issue != null && order.Issue.ResolvedAt == null;
            bool completed = order.Status == "completed";
            bool paid = order.Payment?.AppliedAt != null;
            bool digital = order.ProductType == "digital" ||
                order.Agreement.Product.ProductType == "digital";
            bool shipped = digital ? order.DigitalDelivery?.FirstRevealedAt != null
                : order.Shipment?.ShippedAt != null;
            bool confirmed = order.BuyerConfirmedAt != null;
            bool inspectionFinished = confirmed ||
                (completed && order.ReleaseEligibleAt != null);
            bool payoutPaid = order.Payout?.PaidAt != null &&
                order.Payout.Status == "succeeded";
            bool payoutFailed = completed && order.Payout?.Status == "failed";
            bool payoutPending = completed && order.Payout?.Status == "pending";

            VisualOrderState visual = new VisualOrderState
            {
                DeadlineAt = order.InspectionDeadlineAt,
                CanConfirm = OrderActionAvailability.IsAllowed(order, "confirm_receipt"),
                CanReportIssue = OrderActionAvailability.IsAllowed(order, "report_issue"),
                PayoutConfirmed = payoutPaid
            };

            if (issueOpen || order.Status == "issue_open")
            {
                visual.Heading = "กำลังตรวจสอบปัญหา";
                visual.MoneyStatus = "ระงับการจ่ายระหว่างตรวจสอบ";
            }
            else if (payoutPaid)
            {
                visual.Heading = "จ่ายให้ผู้ขายแล้ว";
                visual.MoneyStatus = "จ่ายให้ผู้ขายแล้ว";
            }
            else if (payoutFailed)
            {
                visual.Heading = order.ViewerRole == "seller"
                    ? "การจ่ายผู้ขายไม่สำเร็จ" : "ตรวจรับแล้ว";
                visual.MoneyStatus = "จ่ายไม่สำเร็จ · รอตรวจสอบ";
            }
            else if (completed)
            {
                visual.Heading = order.ViewerRole == "seller"
                    ? "กำลังจ่ายให้ผู้ขาย" : "ตรวจรับแล้ว";
                if (order.Payout?.Status == "processing")
                {
                    visual.MoneyStatus = "กำลังดำเนินการจ่ายเงิน";
                }
                else if (payoutPending)
                {
                    visual.MoneyStatus = "รอผลจ่ายผู้ขาย";
                }
                else
                {
                    visual.MoneyStatus = "ยังไม่จ่ายให้ผู้ขาย";
                }
            }
            else if (order.Status == "inspection")
            {
                visual.Heading = "รอตรวจรับ";
                visual.MoneyStatus = "ระงับการจ่ายระหว่างตรวจสอบ";
            }
            else if (order.Status == "shipped")
            {
                visual.Heading = "กำลังจัดส่ง";
                visual.MoneyStatus = "รอการยืนยันส่งถึง";
            }
            else if (order.Status == "awaiting_shipment" && digital)
            {
                visual.Heading = order.DigitalDelivery?.Status == "ready"
                    ? "พร้อมรับข้อมูล" : "รอข้อมูลส่งมอบ";
                visual.MoneyStatus = "ระงับการจ่ายจนกว่าจะตรวจรับ";
            }
            else if (order.Status == "awaiting_shipment")
            {
                visual.Heading = "รอจัดส่ง";
                visual.MoneyStatus = "ระงับการจ่ายระหว่างจัดส่ง";
            }
            else if (order.Status == "awaiting_payment")
            {
                visual.Heading = "รอชำระเงิน";
                visual.MoneyStatus = "ยังไม่มีการชำระเงินที่ยืนยัน";
            }
            else if (order.Status == "cancelled")
            {
                visual.Heading = "ยกเลิกรายการ";
                visual.MoneyStatus = order.RefundPending
                    ? "กำลังดำเนินการคืนเงิน" : "ยังไม่มีผลยืนยันการคืนเงิน";
            }
            else
            {
                visual.Heading = "ติดตามรายการ";
                visual.MoneyStatus = "รอผลยืนยันจากระบบ";
            }

            string thirdTitle = "ตรวจรับ " + order.Agreement.InspectionHours + " ชั่วโมง";
            string thirdDetail;
            if (digital)
            {
                thirdDetail = order.DigitalDelivery?.FirstRevealedAt == null
                    ? "เริ่มตรวจรับเมื่อเปิดข้อมูลครั้งแรก"
                    : "เปิดข้อมูลแล้ว · ครบกำหนดตามข้อตกลง";
            }
            else
            {
                thirdDetail = order.Shipment?.DeliveredAt == null
                    ? "รอหลักฐานส่งถึงจากขนส่ง"
                    : "ส่งถึงแล้ว · ครบกำหนดตามข้อตกลง";
            }
            if (confirmed)
            {
                thirdTitle = "ตรวจรับแล้ว";
                thirdDetail = "ผู้ซื้อยืนยันตรวจรับ";
            }
            else if (inspectionFinished)
            {
                thirdTitle = "ครบกำหนดตรวจรับ";
                thirdDetail = "ครบกำหนดตามข้อตกลงและระบบอนุญาตให้เริ่มจ่าย";
            }
            if (issueOpen)
            {
                thirdTitle = "แจ้งปัญหาแล้ว";
                thirdDetail = order.Issue!.Description;
            }

            string payoutDetail = "เมื่อยืนยัน หรือครบกำหนดโดยไม่มีปัญหา";
            if (payoutPaid)
            {
                payoutDetail = "ผู้ให้บริการยืนยันจ่ายเงินแล้ว";
            }
            else if (issueOpen)
            {
                payoutDetail = "พักการจ่ายระหว่างตรวจสอบปัญหา";
            }
            else if (payoutFailed)
            {
                payoutDetail = "ผู้ให้บริการแจ้งว่าจ่ายไม่สำเร็จ · รอตรวจสอบ";
            }
            else if (payoutPending)
            {
                payoutDetail = "รอผลยืนยันจากผู้ให้บริการ";
            }
            else if (completed)
            {
                payoutDetail = "กำลังดำเนินการ · ไม่ใช่หลักฐานจ่ายสำเร็จ";
            }

            visual.Steps =
            [
                new VisualOrderStep
                {
                    Title = paid ? "ชำระแล้ว" : "รอชำระเงิน",
                    Detail = paid ? "ผู้ให้บริการยืนยันรับเงินสำหรับรายการนี้" : "รอผลยืนยันจากผู้ให้บริการ",
                    Complete = paid,
                    Current = order.Status == "awaiting_payment"
                },
                new VisualOrderStep
                {
                    Title = digital
                        ? (shipped ? "เปิดข้อมูลแล้ว" : order.DigitalDelivery?.Status == "ready"
                            ? "พร้อมรับข้อมูล" : "รอข้อมูลส่งมอบ")
                        : (shipped ? "จัดส่งแล้ว" : "รอจัดส่ง"),
                    Detail = digital
                        ? (shipped ? "เปิดข้อมูลแล้ว · เริ่มนับเวลาตรวจรับ"
                            : "ยังไม่เปิดข้อมูล · ยังไม่เริ่มนับเวลาตรวจรับ")
                        : (shipped ? (order.Shipment?.Carrier ?? "ขนส่ง") + " · " +
                            (order.Shipment?.TrackingNumber ?? "ไม่มีเลขพัสดุ")
                            : "ผู้ขายยังไม่ได้แจ้งเลขพัสดุ"),
                    Complete = shipped,
                    Current = order.Status == "awaiting_shipment"
                },
                new VisualOrderStep
                {
                    Title = thirdTitle,
                    Detail = thirdDetail,
                    Complete = inspectionFinished,
                    Current = issueOpen || order.Status == "inspection" || order.Status == "shipped"
                },
                new VisualOrderStep
                {
                    Title = "จ่ายให้ผู้ขาย",
                    Detail = payoutDetail,
                    Complete = payoutPaid,
                    Current = completed && !payoutPaid
                }
            ];
            return visual;
        }
    }
}
