using System.Text.Json.Serialization;
using Sure.Api.Features.Orders;

namespace Sure.Api.Features.Fulfillment
{
    public sealed class SubmitShipmentRequest
    {
        [JsonRequired]
        public string? Carrier { get; set; }

        [JsonRequired]
        public string? TrackingNumber { get; set; }
    }

    public sealed class ConfirmReceiptRequest
    {
        [JsonRequired]
        public bool? Accepted { get; set; }
    }

    public sealed class ReportIssueRequest
    {
        [JsonRequired]
        public string? Description { get; set; }
    }

    public sealed class ReportIssueResult
    {
        public OrderResponse Order { get; }
        public bool Created { get; }

        public ReportIssueResult(OrderResponse order, bool created)
        {
            Order = order;
            Created = created;
        }
    }
}
