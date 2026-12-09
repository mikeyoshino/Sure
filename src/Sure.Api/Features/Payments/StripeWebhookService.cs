using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Payments
{
    public interface IStripeWebhookService
    {
        Task ProcessAsync(byte[] body, string? signature, CancellationToken cancellationToken);
    }

    public sealed class StripeWebhookService : IStripeWebhookService
    {
        private readonly SureDbContext _database;
        private readonly IStripeGateway _gateway;
        private readonly StripeWebhookVerifier _verifier;
        private readonly TimeProvider _clock;
        private readonly DigitalTradingGate? _digitalGate;

        public StripeWebhookService(SureDbContext database, IStripeGateway gateway,
            StripeWebhookVerifier verifier, TimeProvider clock,
            DigitalTradingGate? digitalGate = null)
        {
            _database = database;
            _gateway = gateway;
            _verifier = verifier;
            _clock = clock;
            _digitalGate = digitalGate;
        }

        public async Task ProcessAsync(byte[] body, string? signature, CancellationToken cancellationToken)
        {
            StripeWebhookEvent stripeEvent = _verifier.Verify(body, signature);
            bool isRefund = stripeEvent.Type is "refund.created" or "refund.updated" or "refund.failed";
            bool isCheckout = stripeEvent.Type is "checkout.session.completed" or
                "checkout.session.async_payment_succeeded" or
                "checkout.session.async_payment_failed" or "checkout.session.expired";
            if (!isRefund && !isCheckout)
            {
                return;
            }

            if (isCheckout && !stripeEvent.ObjectId.StartsWith("cs_", StringComparison.Ordinal))
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            if (isRefund && !stripeEvent.ObjectId.StartsWith("re_", StringComparison.Ordinal))
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            StripeSession session;
            if (isRefund)
            {
                session = await _gateway.GetSessionForRefundAsync(
                    stripeEvent.ObjectId, cancellationToken);
            }
            else
            {
                session = await _gateway.GetSessionAsync(
                    stripeEvent.ObjectId, cancellationToken);
            }

            if (stripeEvent.Type == "checkout.session.async_payment_failed" &&
                session.PaymentStatus != "paid" && !session.ConfirmedFailure)
            {
                throw new InvalidOperationException("Stripe asynchronous payment outcome is not final.");
            }

            Guid productId = await _database.Orders.AsNoTracking()
                .Where(candidate => candidate.Id == session.OrderId)
                .Select(candidate => candidate.ProductId)
                .SingleOrDefaultAsync(cancellationToken);
            if (productId == Guid.Empty)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
            Product? product = await _database.Products.FromSqlInterpolated(
                    $"SELECT * FROM products WHERE id = {productId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (product == null)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            await _database.Entry(product).ReloadAsync(cancellationToken);
            Order? order = await _database.Orders.FromSqlInterpolated(
                    $"SELECT * FROM orders WHERE id = {session.OrderId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (order == null)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            await _database.Entry(order).ReloadAsync(cancellationToken);
            if (order.ProductId != productId)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            Payment? payment = await _database.Payments.SingleOrDefaultAsync(
                candidate => candidate.Id == session.PaymentId &&
                    candidate.OrderId == order.Id && candidate.Provider == "stripe",
                cancellationToken);
            if (payment == null ||
                (payment.ProviderPaymentId != null && payment.ProviderPaymentId != session.Id) ||
                session.Method != payment.Method)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            if (session.AmountMinor != payment.AmountMinor && session.PaymentStatus != "paid")
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }

            if (session.Currency != "THB" && session.PaymentStatus == "paid")
            {
                // No durable quarantine is available for foreign-currency receipts.
                throw new InvalidOperationException("Stripe receipt needs durable currency quarantine.");
            }

            if (payment.ProviderPaymentId == null)
            {
                payment.ProviderPaymentId = session.Id;
            }

            DateTimeOffset now = _clock.GetUtcNow();
            PaymentRules.ApplyVerifiedSession(payment, order, product, session, now);
            if (product.ProductType == "digital" && _digitalGate?.IsEnabled == true &&
                payment.AppliedAt != null && payment.PaidAt != null &&
                payment.Status == "succeeded" && payment.RefundedAt == null &&
                order.Status == "awaiting_shipment")
            {
                OrderAgreement agreement = await _database.OrderAgreements.AsNoTracking()
                    .SingleAsync(item => item.OrderId == order.Id, cancellationToken);
                DigitalFulfillment? fulfillment = await _database.DigitalFulfillments
                    .SingleOrDefaultAsync(item => item.OrderId == order.Id, cancellationToken);
                if (fulfillment == null)
                {
                    throw new InvalidOperationException("Digital order is missing its fulfillment.");
                }
                if (payment.Currency.Trim() == "THB" &&
                    payment.AmountMinor == PaymentRules.BuyerTotal(agreement) &&
                    !await _database.OrderIssues.AnyAsync(
                        item => item.OrderId == order.Id && item.ResolvedAt == null, cancellationToken))
                {
                    fulfillment.ReadyAt ??= now;
                }
            }
            payment.UpdatedAt = now;
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }
}
