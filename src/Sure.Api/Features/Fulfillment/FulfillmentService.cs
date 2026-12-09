using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Sure.Api.Contracts;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Fulfillment
{
    public sealed class FulfillmentService : IFulfillmentService
    {
        private readonly SureDbContext _db;
        private readonly IOrderService _orders;
        private readonly IConfiguration _configuration;
        private readonly TimeProvider _clock;
        private readonly DigitalTradingGate? _digitalGate;
        private readonly ISettlementMoneyInspector? _money;

        public FulfillmentService(
            SureDbContext db, IOrderService orders, IConfiguration configuration, TimeProvider clock,
            DigitalTradingGate? digitalGate = null, ISettlementMoneyInspector? money = null)
        {
            _db = db;
            _orders = orders;
            _configuration = configuration;
            _clock = clock;
            _digitalGate = digitalGate;
            _money = money;
        }

        public async Task<OrderResponse> SubmitShipmentAsync(
            Guid memberId, Guid orderId, SubmitShipmentRequest request, CancellationToken cancellationToken)
        {
            await EnsureActiveMemberAsync(memberId, cancellationToken);
            await using IDbContextTransaction? transaction = await BeginOwnedTransactionAsync(cancellationToken);
            Order order = await LockOrderAsync(orderId, cancellationToken);
            await EnsureOwnerAsync(order, memberId, true, cancellationToken);
            if (await _db.DigitalFulfillments.AsNoTracking().AnyAsync(
                    item => item.OrderId == orderId, cancellationToken))
            {
                throw new BusinessException(ApiErrorCode.DigitalDeliveryNotApplicable);
            }

            if (request == null || request.Carrier == null || request.TrackingNumber == null)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            string carrier = request.Carrier.Trim();
            string trackingNumber = request.TrackingNumber.Trim();
            OrderShipment shipment = await _db.OrderShipments
                .SingleAsync(item => item.OrderId == orderId, cancellationToken);
            if (shipment.ShippedAt != null)
            {
                if (shipment.Carrier != carrier || shipment.TrackingNumber != trackingNumber)
                {
                    throw new BusinessException(ApiErrorCode.ShipmentAlreadySubmitted);
                }

                OrderResponse previous = await _orders.GetByIdAsync(memberId, orderId, cancellationToken);
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return previous;
            }

            bool supported = _configuration.GetSection("Sure:Carriers").GetChildren()
                .Any(item => item["Code"] == carrier);
            if (!supported)
            {
                throw new BusinessException(ApiErrorCode.ShipmentCarrierInvalid);
            }

            if (trackingNumber.Length is < 5 or > 60)
            {
                throw new BusinessException(ApiErrorCode.ShipmentTrackingInvalid);
            }

            if (!await FulfillmentEligibility.HasAppliedPaymentAsync(
                    _db, orderId, cancellationToken))
            {
                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }

            if (order.Status != "awaiting_shipment")
            {
                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }

            DateTimeOffset now = _clock.GetUtcNow();
            shipment.Carrier = carrier;
            shipment.TrackingNumber = trackingNumber;
            shipment.ShippedAt = now;
            shipment.UpdatedAt = now;
            order.Status = "shipped";
            order.UpdatedAt = now;
            await _db.SaveChangesAsync(cancellationToken);
            OrderResponse result = await _orders.GetByIdAsync(memberId, orderId, cancellationToken);
            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return result;
        }

        public async Task<OrderResponse> ConfirmReceiptAsync(
            Guid memberId, Guid orderId, ConfirmReceiptRequest request, CancellationToken cancellationToken)
        {
            await EnsureActiveMemberAsync(memberId, cancellationToken);
            await using IDbContextTransaction? transaction = await BeginOwnedTransactionAsync(cancellationToken);
            Order order = await LockOrderAsync(orderId, cancellationToken);
            await EnsureOwnerAsync(order, memberId, false, cancellationToken);
            if (request?.Accepted == null)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            if (!request.Accepted.Value)
            {
                throw new BusinessException(ApiErrorCode.AgreementAcceptanceRequired);
            }

            if (order.Status == "completed" && order.ReleaseEligibleAt != null)
            {
                OrderResponse previous = await _orders.GetByIdAsync(memberId, orderId, cancellationToken);
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return previous;
            }

            OrderIssue? issue = await _db.OrderIssues.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
            if (issue != null && issue.ResolvedAt == null)
            {
                throw new BusinessException(ApiErrorCode.OrderIssueBlocksRelease);
            }

            DateTimeOffset now = _clock.GetUtcNow();
            await FulfillmentEligibility.EnsureInspectionOpenAsync(
                _db, order, now, cancellationToken);
            await FulfillmentEligibility.EnsureReleaseSafeAsync(_db, order, cancellationToken);
            DigitalFulfillment? digital = await _db.DigitalFulfillments.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
            if (digital != null && !await DigitalReleaseSafety.IsSafeAsync(
                _db, order, digital, _digitalGate, _money, now, cancellationToken))
            {
                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }
            order.BuyerConfirmedAt = now;
            order.ReleaseEligibleAt = now;
            order.Status = "completed";
            order.UpdatedAt = now;
            await _db.SaveChangesAsync(cancellationToken);
            OrderResponse result = await _orders.GetByIdAsync(memberId, orderId, cancellationToken);
            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return result;
        }

        public async Task<ReportIssueResult> ReportIssueAsync(
            Guid memberId, Guid orderId, ReportIssueRequest request, CancellationToken cancellationToken)
        {
            await EnsureActiveMemberAsync(memberId, cancellationToken);
            await using IDbContextTransaction? transaction = await BeginOwnedTransactionAsync(cancellationToken);
            Order order = await LockOrderAsync(orderId, cancellationToken);
            await EnsureOwnerAsync(order, memberId, false, cancellationToken);
            if (request?.Description == null)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            string description = request.Description.Trim();
            if (description.Length is < 1 or > 1500)
            {
                throw new BusinessException(ApiErrorCode.OrderIssueDescriptionInvalid);
            }

            OrderIssue? issue = await _db.OrderIssues.AsNoTracking()
                .SingleOrDefaultAsync(item => item.OrderId == orderId, cancellationToken);
            if (issue != null)
            {
                if (issue.ResolvedAt != null)
                {
                    throw new BusinessException(ApiErrorCode.OrderIssueAlreadyResolved);
                }

                if (issue.Description != description)
                {
                    throw new BusinessException(ApiErrorCode.OrderIssueAlreadyOpen);
                }

                OrderResponse previous = await _orders.GetByIdAsync(memberId, orderId, cancellationToken);
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return new ReportIssueResult(previous, false);
            }

            DateTimeOffset now = _clock.GetUtcNow();
            await FulfillmentEligibility.EnsureInspectionOpenAsync(
                _db, order, now, cancellationToken);
            await FulfillmentEligibility.EnsureReleaseSafeAsync(_db, order, cancellationToken);
            _db.OrderIssues.Add(new OrderIssue
            {
                OrderId = orderId,
                Description = description,
                OpenedAt = now
            });
            order.Status = "issue_open";
            order.UpdatedAt = now;
            await _db.SaveChangesAsync(cancellationToken);
            OrderResponse result = await _orders.GetByIdAsync(memberId, orderId, cancellationToken);
            if (transaction != null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return new ReportIssueResult(result, true);
        }

        private async Task<IDbContextTransaction?> BeginOwnedTransactionAsync(
            CancellationToken cancellationToken)
        {
            if (_db.Database.CurrentTransaction != null)
            {
                return null;
            }

            return await _db.Database.BeginTransactionAsync(cancellationToken);
        }

        private async Task EnsureActiveMemberAsync(Guid memberId, CancellationToken cancellationToken)
        {
            string? status = await _db.Users.AsNoTracking()
                .Where(item => item.Id == memberId)
                .Select(item => item.AccountStatus)
                .SingleOrDefaultAsync(cancellationToken);
            if (status == null)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            if (status != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }
        }

        private async Task<Order> LockOrderAsync(Guid orderId, CancellationToken cancellationToken)
        {
            Order? order = await _db.Orders.FromSqlInterpolated(
                $"SELECT * FROM orders WHERE id = {orderId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (order == null)
            {
                throw new BusinessException(ApiErrorCode.OrderNotFound);
            }

            return order;
        }

        private async Task EnsureOwnerAsync(
            Order order, Guid memberId, bool seller, CancellationToken cancellationToken)
        {
            Guid? sellerId = await _db.Products.AsNoTracking()
                .Where(item => item.Id == order.ProductId)
                .Select(item => (Guid?)item.SellerId)
                .SingleOrDefaultAsync(cancellationToken);
            if (sellerId == null)
            {
                throw new InvalidOperationException("Order product is missing.");
            }

            bool participant = memberId == order.BuyerId || memberId == sellerId.Value;
            if (!participant)
            {
                throw new BusinessException(ApiErrorCode.OrderNotFound);
            }

            if ((seller && sellerId.Value != memberId) ||
                (!seller && order.BuyerId != memberId))
            {
                throw new BusinessException(ApiErrorCode.AccessDenied);
            }
        }
    }

    internal static class FulfillmentEligibility
    {
        public static async Task<bool> HasAppliedPaymentAsync(
            SureDbContext db, Guid orderId, CancellationToken cancellationToken)
        {
            return await db.Payments.AsNoTracking().AnyAsync(item =>
                item.OrderId == orderId && item.AppliedAt != null &&
                item.Status == "succeeded" && item.RefundedAt == null, cancellationToken);
        }

        public static async Task EnsureInspectionOpenAsync(
            SureDbContext db, Order order, DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (order.Status != "inspection")
            {
                if (order.Status == "shipped" || order.Status == "awaiting_shipment")
                {
                    throw new BusinessException(ApiErrorCode.InspectionNotStarted);
                }

                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }

            DateTimeOffset? deadline = await GetDeadlineAsync(db, order.Id, cancellationToken);
            if (deadline == null)
            {
                throw new BusinessException(ApiErrorCode.InspectionNotStarted);
            }

            if (now >= deadline.Value)
            {
                throw new BusinessException(ApiErrorCode.InspectionPeriodEnded);
            }
        }

        public static async Task<DateTimeOffset?> GetDeadlineAsync(
            SureDbContext db, Guid orderId, CancellationToken cancellationToken)
        {
            int hours = await db.OrderAgreements.AsNoTracking()
                .Where(item => item.OrderId == orderId).Select(item => item.InspectionHours)
                .SingleAsync(cancellationToken);
            DateTimeOffset? start = await db.OrderShipments.AsNoTracking()
                .Where(item => item.OrderId == orderId).Select(item => item.DeliveredAt)
                .SingleOrDefaultAsync(cancellationToken);
            if (start == null)
            {
                start = await db.DigitalFulfillments.AsNoTracking()
                    .Where(item => item.OrderId == orderId)
                    .Select(item => item.FirstRevealedAt).SingleOrDefaultAsync(cancellationToken);
            }
            if (start == null)
            {
                return null;
            }

            return start.Value.AddHours(hours);
        }

        public static async Task EnsureReleaseSafeAsync(
            SureDbContext db, Order order, CancellationToken cancellationToken)
        {
            if (order.BuyerConfirmedAt != null || order.ReleaseEligibleAt != null ||
                !await HasAppliedPaymentAsync(db, order.Id, cancellationToken) ||
                await db.Payouts.AsNoTracking().AnyAsync(item => item.OrderId == order.Id,
                    cancellationToken))
            {
                throw new BusinessException(ApiErrorCode.OrderStateConflict);
            }
        }
    }
}
