namespace Sure.Api.Features.Members
{
    public sealed class DashboardOrderState
    {
        public long SellerTotalMinor { get; }
        public bool HasAppliedPayment { get; }
        public bool IsRefunded { get; }
        public bool HasOpenIssueOrPendingRefund { get; }
        public string? PayoutStatus { get; }

        public DashboardOrderState(
            long sellerTotalMinor,
            bool hasAppliedPayment,
            bool isRefunded,
            bool hasOpenIssueOrPendingRefund,
            string? payoutStatus)
        {
            SellerTotalMinor = sellerTotalMinor;
            HasAppliedPayment = hasAppliedPayment;
            IsRefunded = isRefunded;
            HasOpenIssueOrPendingRefund = hasOpenIssueOrPendingRefund;
            PayoutStatus = payoutStatus;
        }
    }

    public sealed class DashboardTotals
    {
        public long PendingAmountMinor { get; }
        public long HeldForIssueMinor { get; }
        public long PayoutProcessingMinor { get; }
        public int PendingOrderCount { get; }

        public DashboardTotals(
            long pendingAmountMinor,
            long heldForIssueMinor,
            long payoutProcessingMinor,
            int pendingOrderCount)
        {
            PendingAmountMinor = pendingAmountMinor;
            HeldForIssueMinor = heldForIssueMinor;
            PayoutProcessingMinor = payoutProcessingMinor;
            PendingOrderCount = pendingOrderCount;
        }
    }

    public static class DashboardAccounting
    {
        public static bool IsConfirmedRefund(
            string appliedPaymentStatus, DateTimeOffset? refundedAt)
        {
            if (appliedPaymentStatus == "succeeded" && refundedAt == null)
            {
                return false;
            }

            if (appliedPaymentStatus == "refunded" && refundedAt.HasValue)
            {
                return true;
            }

            throw new InvalidOperationException(
                "Applied payment status requires reconciliation before reporting funds.");
        }

        public static string? GetPayoutStatus(IReadOnlyList<string> statuses)
        {
            foreach (string status in statuses)
            {
                if (status == "succeeded")
                {
                    return status;
                }
            }

            foreach (string status in statuses)
            {
                if (status == "pending" || status == "processing")
                {
                    return status;
                }
            }

            if (statuses.Count == 0)
            {
                return null;
            }

            return statuses[0];
        }

        public static DashboardTotals Calculate(IEnumerable<DashboardOrderState> orders)
        {
            long pending = 0;
            long held = 0;
            long processing = 0;
            int count = 0;
            const long clientSafeInteger = 9007199254740991;

            foreach (DashboardOrderState order in orders)
            {
                if (!order.HasAppliedPayment || order.IsRefunded ||
                    order.PayoutStatus == "succeeded")
                {
                    continue;
                }

                if (order.SellerTotalMinor < 0 ||
                    order.SellerTotalMinor > clientSafeInteger)
                {
                    throw new InvalidOperationException("Dashboard amount is outside client-safe range.");
                }

                if (order.HasOpenIssueOrPendingRefund)
                {
                    held = checked(held + order.SellerTotalMinor);
                }
                else if (order.PayoutStatus == "pending" ||
                    order.PayoutStatus == "processing")
                {
                    processing = checked(processing + order.SellerTotalMinor);
                }
                else
                {
                    pending = checked(pending + order.SellerTotalMinor);
                    count = checked(count + 1);
                }

                if (pending > clientSafeInteger ||
                    held > clientSafeInteger ||
                    processing > clientSafeInteger)
                {
                    throw new InvalidOperationException("Dashboard total is outside client-safe range.");
                }
            }

            return new DashboardTotals(pending, held, processing, count);
        }
    }
}
