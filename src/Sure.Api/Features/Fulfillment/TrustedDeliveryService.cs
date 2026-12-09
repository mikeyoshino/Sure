using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Fulfillment
{
    // Implementations must verify the carrier's authenticated evidence, not accept a client timestamp.
    public interface IVerifiedDeliverySource
    {
        Task<VerifiedDeliveryEvidence?> LookupAsync(
            string carrier, string trackingNumber, CancellationToken cancellationToken);
    }

    public sealed class VerifiedDeliveryEvidence
    {
        public string Carrier { get; }
        public string TrackingNumber { get; }
        public DateTimeOffset DeliveredAt { get; }

        public VerifiedDeliveryEvidence(string carrier, string trackingNumber, DateTimeOffset deliveredAt)
        {
            Carrier = carrier;
            TrackingNumber = trackingNumber;
            DeliveredAt = deliveredAt;
        }
    }

    public sealed class TrustedDeliveryService
    {
        private readonly SureDbContext _db;
        private readonly IVerifiedDeliverySource _source;
        private readonly TimeProvider _clock;

        public TrustedDeliveryService(
            SureDbContext db, IVerifiedDeliverySource source, TimeProvider clock)
        {
            _db = db;
            _source = source;
            _clock = clock;
        }

        public async Task<bool> ApplyVerifiedDeliveryAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            // The source is not registered until a verified carrier adapter is available.
            if (_db.Database.CurrentTransaction != null)
            {
                throw new InvalidOperationException(
                    "Trusted delivery verification must begin outside a database transaction.");
            }

            bool shipped = await _db.Orders.AsNoTracking().AnyAsync(
                item => item.Id == orderId && item.Status == "shipped", cancellationToken);
            if (!shipped)
            {
                return false;
            }

            OrderShipment? candidate = await _db.OrderShipments.AsNoTracking().SingleOrDefaultAsync(
                item => item.OrderId == orderId, cancellationToken);
            if (candidate == null || candidate.DeliveredAt != null ||
                candidate.ShippedAt == null || candidate.Carrier == null ||
                candidate.TrackingNumber == null)
            {
                return false;
            }

            VerifiedDeliveryEvidence? evidence = await _source.LookupAsync(
                candidate.Carrier, candidate.TrackingNumber, cancellationToken);
            if (evidence == null || evidence.Carrier != candidate.Carrier ||
                evidence.TrackingNumber != candidate.TrackingNumber ||
                evidence.DeliveredAt.Offset != TimeSpan.Zero)
            {
                return false;
            }

            await using IDbContextTransaction transaction =
                await _db.Database.BeginTransactionAsync(cancellationToken);
            Order? order = await _db.Orders.FromSqlInterpolated(
                $"SELECT * FROM orders WHERE id = {orderId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (order == null)
            {
                return false;
            }

            await _db.Entry(order).ReloadAsync(cancellationToken);
            if (order.Status != "shipped")
            {
                return false;
            }

            OrderShipment? shipment = await _db.OrderShipments.SingleOrDefaultAsync(
                item => item.OrderId == orderId, cancellationToken);
            if (shipment == null)
            {
                return false;
            }

            await _db.Entry(shipment).ReloadAsync(cancellationToken);
            DateTimeOffset now = _clock.GetUtcNow();
            if (shipment.DeliveredAt != null ||
                shipment.ShippedAt == null ||
                shipment.ShippedAt != candidate.ShippedAt ||
                shipment.Carrier != candidate.Carrier ||
                shipment.TrackingNumber != candidate.TrackingNumber ||
                evidence.DeliveredAt < shipment.ShippedAt ||
                evidence.DeliveredAt > now ||
                !await FulfillmentEligibility.HasAppliedPaymentAsync(
                    _db, orderId, cancellationToken))
            {
                return false;
            }

            shipment.DeliveredAt = evidence.DeliveredAt;
            shipment.UpdatedAt = now;
            order.Status = "inspection";
            order.UpdatedAt = now;
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
    }
}
