namespace Sure.Api.Features.Members
{
    public sealed class DashboardResponse
    {
        public string Currency { get; } = "THB";
        public string Role { get; } = "seller";
        public long PendingAmountMinor { get; }
        public long HeldForIssueMinor { get; }
        public long PayoutProcessingMinor { get; }
        public int PendingOrderCount { get; }
        public OrderListItemResponse[] LatestOrders { get; }

        public DashboardResponse(
            long pendingAmountMinor,
            long heldForIssueMinor,
            long payoutProcessingMinor,
            int pendingOrderCount,
            OrderListItemResponse[] latestOrders)
        {
            PendingAmountMinor = pendingAmountMinor;
            HeldForIssueMinor = heldForIssueMinor;
            PayoutProcessingMinor = payoutProcessingMinor;
            PendingOrderCount = pendingOrderCount;
            LatestOrders = latestOrders;
        }
    }

    public sealed class BuyerDashboardResponse
    {
        public string Role { get; } = "buyer";
        public int AwaitingPaymentCount { get; init; }
        public int AwaitingShipmentCount { get; init; }
        public int ShippedCount { get; init; }
        public int InspectionCount { get; init; }
        public int OpenIssueCount { get; init; }
        public int DigitalReadyCount { get; init; }
        public required OrderListItemResponse[] LatestOrders { get; init; }
    }

    public sealed class OrderListItemResponse
    {
        public Guid Id { get; }
        public string OrderNumber { get; }
        public string ViewerRole { get; }
        public string Status { get; }
        public string Title { get; }
        public string? CoverPhotoUrl { get; }
        public string ProductType { get; }
        public long ItemPriceMinor { get; }
        public long BuyerTotalMinor { get; }
        public long SellerTotalMinor { get; }
        public string Currency { get; } = "THB";
        public string? PayoutStatus { get; }
        public DateTimeOffset CreatedAt { get; }

        public OrderListItemResponse(
            Guid id, string orderNumber, string status, string title,
            string? coverPhotoUrl, long itemPriceMinor, long buyerTotalMinor,
            long sellerTotalMinor, string? payoutStatus, DateTimeOffset createdAt,
            string productType = "physical", string viewerRole = "seller")
        {
            Id = id;
            OrderNumber = orderNumber;
            Status = status;
            Title = title;
            CoverPhotoUrl = coverPhotoUrl;
            ProductType = productType;
            ViewerRole = viewerRole;
            ItemPriceMinor = itemPriceMinor;
            BuyerTotalMinor = buyerTotalMinor;
            SellerTotalMinor = sellerTotalMinor;
            PayoutStatus = payoutStatus;
            CreatedAt = createdAt;
        }
    }
}
