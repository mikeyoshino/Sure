using Sure.Api.Features.Orders;

namespace Sure.Api.Features.Fulfillment
{
    public interface IFulfillmentService
    {
        Task<OrderResponse> SubmitShipmentAsync(
            Guid memberId, Guid orderId, SubmitShipmentRequest request, CancellationToken cancellationToken);

        Task<OrderResponse> ConfirmReceiptAsync(
            Guid memberId, Guid orderId, ConfirmReceiptRequest request, CancellationToken cancellationToken);

        Task<ReportIssueResult> ReportIssueAsync(
            Guid memberId, Guid orderId, ReportIssueRequest request, CancellationToken cancellationToken);
    }
}
