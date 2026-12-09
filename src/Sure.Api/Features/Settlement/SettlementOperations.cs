using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sure.Api.Persistence;
using Sure.Api.Features.Products;

namespace Sure.Api.Features.Settlement
{
    // Implementations must reconcile ALL receipts and out-of-band refunds/disputes
    // against durable provider state. Unknown results must never be reported as clear.
    public interface ISettlementMoneyInspector
    {
        // The adapter must hold external refunds/disputes until a transfer is
        // reconciled; a point-in-time balance check cannot authorize payout.
        bool SupportsDurablePayoutHold { get; }
        // A reservation may be released only after all payment sessions are
        // irreversibly closed at the provider, not merely absent from a snapshot.
        bool SupportsFinalPaymentSessionClosure { get; }
        Task<SettlementMoneySnapshot> InspectAsync(
            Guid orderId, CancellationToken cancellationToken);
    }

    public sealed record SettlementTransferOutcome(
        string Status, string? ProviderTransferId, long AmountMinor, string Currency,
        bool IsProviderVerified);

    public interface ISettlementPayoutProvider
    {
        string ProviderCode { get; }
        bool SupportsDurableIdempotencyAndReconciliation { get; }
        Task<SettlementTransferOutcome> ReconcileAsync(
            Payout payout, CancellationToken cancellationToken);
        Task<SettlementTransferOutcome> ExecuteAsync(
            Payout payout, CancellationToken cancellationToken);
    }

    public sealed record SettlementRefundOutcome(
        bool IsProviderVerified, bool FullRefundConfirmed,
        Guid PaymentId, long RefundedMinor, string Currency,
        bool NoRefundAttemptConfirmed = false);

    public interface ISettlementRefundProvider
    {
        bool SupportsDurableIdempotencyAndReconciliation { get; }
        // Lookup must reconcile all refunds, including dashboard-initiated ones, without
        // submitting. Ensure must replay the deterministic key after timeout/crash.
        // A provider with finite key retention cannot implement this safely.
        Task<SettlementRefundOutcome> LookupFullRefundAsync(
            Payment payment, string idempotencyKey, CancellationToken cancellationToken);
        Task<SettlementRefundOutcome> EnsureFullRefundAsync(
            Payment payment, string idempotencyKey, CancellationToken cancellationToken);
    }

    public interface IPendingPaymentRecovery
    {
        Task<bool> ReconcileAsync(Guid orderId, CancellationToken cancellationToken);
    }

    public interface ISettlementOperations
    {
        Task<bool> ExpireReservationAsync(Guid orderId, CancellationToken cancellationToken);
        Task<bool> RecoverPendingPaymentAsync(Guid orderId, CancellationToken cancellationToken);
        Task<Payout?> PreparePayoutAsync(Guid orderId, CancellationToken cancellationToken);
        Task<bool> ProcessPayoutAsync(Guid orderId, CancellationToken cancellationToken);
        Task<bool> ProcessFullRefundAsync(Guid orderId, CancellationToken cancellationToken);
    }

    public static class SettlementServiceCollectionExtensions
    {
        public static IServiceCollection AddSureSettlement(this IServiceCollection services)
        {
            services.TryAddSingleton<TimeProvider>(TimeProvider.System);
            services.TryAddScoped<ISettlementOperations, SettlementOperations>();
            services.TryAddScoped<SettlementJobBatch>();
            // No provider, inspector or worker is registered implicitly. Enabling a
            // real-money job requires a durable provider adapter and explicit scheduling.
            return services;
        }

        public static IServiceCollection AddSureSettlementJobs(this IServiceCollection services)
        {
            // External money holds and session closure are provider-specific and not
            // available yet. Keep the scanner disabled even when explicitly requested.
            services.AddSureSettlement();
            return services;
        }
    }

    public sealed class SettlementOperations : ISettlementOperations
    {
        private readonly SureDbContext _database;
        private readonly TimeProvider _clock;
        private readonly ISettlementMoneyInspector? _money;
        private readonly ISettlementPayoutProvider? _payoutProvider;
        private readonly ISettlementRefundProvider? _refundProvider;
        private readonly IPendingPaymentRecovery? _paymentRecovery;
        private readonly DigitalTradingGate? _digitalGate;

        public SettlementOperations(
            SureDbContext database, TimeProvider clock,
            ISettlementMoneyInspector? money = null,
            ISettlementPayoutProvider? payoutProvider = null,
            ISettlementRefundProvider? refundProvider = null,
            IPendingPaymentRecovery? paymentRecovery = null,
            DigitalTradingGate? digitalGate = null)
        {
            _database = database;
            _clock = clock;
            _money = money;
            _payoutProvider = payoutProvider;
            _refundProvider = refundProvider;
            _paymentRecovery = paymentRecovery;
            _digitalGate = digitalGate;
        }

        public async Task<bool> ExpireReservationAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            if (_money == null || !_money.SupportsFinalPaymentSessionClosure)
            {
                return false;
            }

            Payment[] knownAttempts = await _database.Payments.AsNoTracking()
                .Where(candidate => candidate.OrderId == orderId)
                .ToArrayAsync(cancellationToken);
            SettlementMoneySnapshot money = await _money.InspectAsync(orderId, cancellationToken);
            if (!money.IsAuthoritative || money.HasHoldOrUnknownOutcome ||
                money.HasOpenPaymentSession || money.AppliedPaymentId != null ||
                money.ReceivedMinor != 0 || money.RefundedMinor != 0 ||
                money.FullRefundConfirmed || money.Currency != "THB")
            {
                return false;
            }

            await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
            // Checkout locks product before order; use the same order to avoid deadlocks.
            Guid productId = await _database.Orders.AsNoTracking()
                .Where(candidate => candidate.Id == orderId)
                .Select(candidate => candidate.ProductId)
                .SingleOrDefaultAsync(cancellationToken);
            if (productId == Guid.Empty)
            {
                return false;
            }

            Product product = await _database.Products.FromSqlInterpolated(
                $"SELECT * FROM products WHERE id = {productId} FOR UPDATE")
                .SingleAsync(cancellationToken);
            await _database.Entry(product).ReloadAsync(cancellationToken);
            Order? order = await LockOrderAsync(orderId, cancellationToken);
            DateTimeOffset now = _clock.GetUtcNow();
            if (order == null || order.ProductId != productId ||
                order.Status != "awaiting_payment" ||
                order.ReservationExpiresAt == null || order.ReservationExpiresAt > now ||
                product.Status != "reserved")
            {
                return false;
            }

            Payment[] attempts = await _database.Payments
                .Where(payment => payment.OrderId == orderId).ToArrayAsync(cancellationToken);
            if (attempts.Length != knownAttempts.Length)
            {
                return false;
            }

            foreach (Payment attempt in attempts)
            {
                await _database.Entry(attempt).ReloadAsync(cancellationToken);
                if (_database.Entry(attempt).State == EntityState.Detached)
                {
                    return false;
                }

                Payment? inspected = knownAttempts.SingleOrDefault(candidate =>
                {
                    return candidate.Id == attempt.Id;
                });
                if (inspected == null || inspected.Status != attempt.Status ||
                    inspected.UpdatedAt != attempt.UpdatedAt ||
                    inspected.ProviderPaymentId != attempt.ProviderPaymentId)
                {
                    return false;
                }

                if (attempt.PaidAt != null || attempt.AppliedAt != null ||
                    attempt.Status != "failed" && attempt.Status != "cancelled")
                {
                    return false;
                }
            }

            order.Status = "cancelled";
            order.UpdatedAt = now;
            product.Status = "active";
            product.UpdatedAt = now;
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        public async Task<bool> RecoverPendingPaymentAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            if (_paymentRecovery == null)
            {
                return false;
            }

            return await _paymentRecovery.ReconcileAsync(orderId, cancellationToken);
        }

        public async Task<Payout?> PreparePayoutAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            if (_money == null || !_money.SupportsDurablePayoutHold ||
                !HasPayoutProvider())
            {
                return null;
            }

            SettlementMoneySnapshot money = await _money.InspectAsync(orderId, cancellationToken);
            Payout[] previousAttempts = await _database.Payouts.AsNoTracking()
                .Where(candidate => candidate.OrderId == orderId)
                .ToArrayAsync(cancellationToken);
            foreach (Payout previous in previousAttempts)
            {
                if (previous.Status != "failed" ||
                    previous.Provider != _payoutProvider!.ProviderCode)
                {
                    return null;
                }

                SettlementTransferOutcome confirmed = await _payoutProvider.ReconcileAsync(
                    previous, cancellationToken);
                if (!confirmed.IsProviderVerified || confirmed.Status != "failed" ||
                    confirmed.ProviderTransferId != previous.ProviderTransferId ||
                    confirmed.AmountMinor != previous.AmountMinor ||
                    confirmed.Currency != previous.Currency.Trim())
                {
                    return null;
                }
            }

            await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
            Order? order = await LockOrderAsync(orderId, cancellationToken);
            if (order == null)
            {
                return null;
            }

            PayoutPreparation? preparation = await GetPayoutPreparationAsync(
                order, cancellationToken);
            if (preparation == null)
            {
                return null;
            }

            if (preparation.Issue != null &&
                    (preparation.Issue.ResolvedAt == null ||
                        preparation.Issue.Resolution != "release_seller"))
            {
                return null;
            }

            foreach (Payout previous in preparation.Payouts)
            {
                Payout? verified = previousAttempts.SingleOrDefault(candidate =>
                {
                    return candidate.Id == previous.Id;
                });
                if (previous.Status != "failed" || verified == null ||
                    verified.UpdatedAt != previous.UpdatedAt ||
                    verified.ProviderTransferId != previous.ProviderTransferId ||
                    verified.AmountMinor != previous.AmountMinor ||
                    verified.Currency != previous.Currency ||
                    verified.Provider != previous.Provider)
                {
                    return null;
                }
            }

            if (previousAttempts.Length != preparation.Payouts.Length)
            {
                return null;
            }

            DateTimeOffset now = _clock.GetUtcNow();
            if (!PayoutEligibility.CanPrepare(order, preparation.Agreement,
                preparation.Seller, preparation.Account, preparation.Payments,
                preparation.Issue, preparation.Payouts, money, now,
                preparation.Shipment, preparation.DigitalFulfillment,
                _digitalGate?.IsEnabled == true))
            {
                return null;
            }

            if (preparation.Payouts.Length >= 3)
            {
                return null;
            }

            if (preparation.Payouts.Length > 0)
            {
                TimeSpan delay = TimeSpan.FromMinutes(5);
                if (preparation.Payouts.Length == 2)
                {
                    delay = TimeSpan.FromMinutes(20);
                }

                foreach (Payout previous in preparation.Payouts)
                {
                    if (previous.UpdatedAt > now.Subtract(delay))
                    {
                        return null;
                    }
                }
            }

            long amount = checked(preparation.Agreement.ItemPriceMinor +
                preparation.Agreement.ShippingFeeMinor -
                preparation.Agreement.SellerFeeMinor);
            Payout payout = new Payout
            {
                Id = Guid.NewGuid(),
                OrderId = orderId,
                SellerBankAccountId = preparation.Account.Id,
                Provider = _payoutProvider!.ProviderCode,
                AmountMinor = amount,
                Currency = "THB",
                IdempotencyKey = "sure:payout:" + orderId.ToString("N") +
                    ":" + preparation.Payouts.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Status = "pending",
                CreatedAt = now,
                UpdatedAt = now
            };
            _database.Payouts.Add(payout);
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return payout;
        }

        public async Task<bool> ProcessPayoutAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            if (_money == null || !_money.SupportsDurablePayoutHold ||
                !HasPayoutProvider())
            {
                return false;
            }

            Payout[] candidates = await _database.Payouts.AsNoTracking()
                .Where(candidate => candidate.OrderId == orderId &&
                    (candidate.Status == "pending" || candidate.Status == "processing"))
                .ToArrayAsync(cancellationToken);
            if (candidates.Length != 1 ||
                candidates[0].Provider != _payoutProvider!.ProviderCode)
            {
                return false;
            }

            Payout candidate = candidates[0];
            SettlementTransferOutcome outcome = await _payoutProvider.ReconcileAsync(
                candidate, cancellationToken);
            SettlementMoneySnapshot? money = null;
            if (outcome.Status == "not_started")
            {
                money = await _money.InspectAsync(orderId, cancellationToken);
            }

            // Validate under the same order lock as buyer issue/confirm, then release
            // the lock before invoking the provider with the persisted payout key.
            await using (var validation = await _database.Database.BeginTransactionAsync(
                cancellationToken))
            {
                Order? order = await LockOrderAsync(orderId, cancellationToken);
                Payout[] attempts = await _database.Payouts.AsNoTracking()
                    .Where(item => item.OrderId == orderId)
                    .ToArrayAsync(cancellationToken);
                Payout? active = attempts.SingleOrDefault(item =>
                {
                    return item.Id == candidate.Id;
                });
                if (order == null || active == null ||
                    active.Status != candidate.Status ||
                    active.UpdatedAt != candidate.UpdatedAt ||
                    active.ProviderTransferId != candidate.ProviderTransferId ||
                    active.AmountMinor != candidate.AmountMinor ||
                    active.Currency != candidate.Currency ||
                    attempts.Count(item =>
                    {
                        return item.Status == "pending" || item.Status == "processing";
                    }) != 1)
                {
                    return false;
                }

                if (outcome.Status == "not_started")
                {
                    if (active.Status != "pending" ||
                        !outcome.IsProviderVerified || outcome.ProviderTransferId != null ||
                        outcome.AmountMinor != active.AmountMinor || outcome.Currency != "THB")
                    {
                        return false;
                    }

                    PayoutPreparation? preparation = await GetPayoutPreparationAsync(
                        order, cancellationToken);
                    if (preparation == null || money == null ||
                        !PayoutEligibility.CanPrepare(order, preparation.Agreement,
                            preparation.Seller, preparation.Account, preparation.Payments,
                            preparation.Issue, attempts.Where(item =>
                            {
                                return item.Id != active.Id;
                            }).ToArray(), money, _clock.GetUtcNow(),
                            preparation.Shipment, preparation.DigitalFulfillment,
                            _digitalGate?.IsEnabled == true) ||
                        preparation.Account.Id != active.SellerBankAccountId ||
                        active.AmountMinor != checked(preparation.Agreement.ItemPriceMinor +
                            preparation.Agreement.ShippingFeeMinor -
                            preparation.Agreement.SellerFeeMinor) ||
                        active.Currency.Trim() != "THB")
                    {
                        return false;
                    }
                }

                await validation.CommitAsync(cancellationToken);
            }

            if (outcome.Status == "not_started")
            {
                outcome = await _payoutProvider.ExecuteAsync(candidate, cancellationToken);
            }

            if (!outcome.IsProviderVerified || outcome.AmountMinor != candidate.AmountMinor ||
                outcome.Currency != "THB" || string.IsNullOrWhiteSpace(outcome.ProviderTransferId) ||
                outcome.ProviderTransferId.Length > 255 ||
                candidate.ProviderTransferId != null &&
                    candidate.ProviderTransferId != outcome.ProviderTransferId)
            {
                return false;
            }

            await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
            Order? lockedOrder = await LockOrderAsync(orderId, cancellationToken);
            Payout? saved = await _database.Payouts.SingleOrDefaultAsync(
                item => item.Id == candidate.Id, cancellationToken);
            if (saved != null)
            {
                await _database.Entry(saved).ReloadAsync(cancellationToken);
            }

            if (lockedOrder == null || saved == null ||
                _database.Entry(saved).State == EntityState.Detached ||
                saved.Status != candidate.Status || saved.UpdatedAt != candidate.UpdatedAt ||
                saved.AmountMinor != candidate.AmountMinor ||
                saved.ProviderTransferId != candidate.ProviderTransferId)
            {
                return false;
            }

            if (outcome.Status == "succeeded")
            {
                saved.Status = "succeeded";
                saved.PaidAt = _clock.GetUtcNow();
            }
            else if (outcome.Status == "failed")
            {
                saved.Status = "failed";
                saved.FailureReason = "Provider confirmed transfer failure";
            }
            else if (outcome.Status == "processing")
            {
                saved.Status = "processing";
            }
            else
            {
                return false;
            }

            saved.ProviderTransferId = outcome.ProviderTransferId;
            saved.UpdatedAt = _clock.GetUtcNow();
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        public async Task<bool> ProcessFullRefundAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            if (_money == null || _refundProvider == null ||
                !_refundProvider.SupportsDurableIdempotencyAndReconciliation)
            {
                return false;
            }

            Payment? payment = await _database.Payments.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.OrderId == orderId &&
                    candidate.AppliedAt != null, cancellationToken);
            if (payment == null)
            {
                return false;
            }

            Payout[] payouts = await _database.Payouts.AsNoTracking()
                .Where(candidate => candidate.OrderId == orderId)
                .ToArrayAsync(cancellationToken);
            foreach (Payout payout in payouts)
            {
                if (payout.Status != "failed")
                {
                    return false;
                }
            }

            if (payouts.Length != 0)
            {
                if (!HasPayoutProvider())
                {
                    return false;
                }

                foreach (Payout payout in payouts)
                {
                    if (payout.Provider != _payoutProvider!.ProviderCode)
                    {
                        return false;
                    }

                    SettlementTransferOutcome failed = await _payoutProvider.ReconcileAsync(
                        payout, cancellationToken);
                    if (!failed.IsProviderVerified || failed.Status != "failed" ||
                        failed.ProviderTransferId != payout.ProviderTransferId ||
                        failed.AmountMinor != payout.AmountMinor ||
                        failed.Currency != payout.Currency.Trim())
                    {
                        return false;
                    }
                }
            }

            SettlementMoneySnapshot money = await _money.InspectAsync(orderId, cancellationToken);
            string key = "sure:full-refund:" + payment.Id.ToString("N");
            SettlementRefundOutcome outcome = await _refundProvider.LookupFullRefundAsync(
                payment, key, cancellationToken);
            if (!outcome.FullRefundConfirmed)
            {
                if (!outcome.IsProviderVerified || !outcome.NoRefundAttemptConfirmed ||
                    outcome.PaymentId != payment.Id || outcome.Currency != "THB" ||
                    outcome.RefundedMinor != 0 || money.HasHoldOrUnknownOutcome ||
                    money.RefundedMinor != 0 || money.FullRefundConfirmed)
                {
                    return false;
                }
            }

            decimal expected;
            await using (var validation = await _database.Database.BeginTransactionAsync(
                cancellationToken))
            {
                Order? order = await LockOrderAsync(orderId, cancellationToken);
                if (order == null || order.Status != "issue_open" ||
                    !await CanRefundUnderLockAsync(orderId, payment, payouts, money,
                        cancellationToken))
                {
                    return false;
                }

                OrderAgreement agreement = await _database.OrderAgreements.AsNoTracking()
                    .SingleAsync(candidate => candidate.OrderId == orderId, cancellationToken);
                expected = (decimal)agreement.ItemPriceMinor +
                    agreement.ShippingFeeMinor + agreement.BuyerFeeMinor;
                await validation.CommitAsync(cancellationToken);
            }

            if (!outcome.FullRefundConfirmed)
            {
                outcome = await _refundProvider.EnsureFullRefundAsync(
                    payment, key, cancellationToken);
            }

            if (!outcome.IsProviderVerified || !outcome.FullRefundConfirmed ||
                outcome.PaymentId != payment.Id || outcome.Currency != "THB" ||
                outcome.RefundedMinor != expected)
            {
                return false;
            }

            await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
            Order? lockedOrder = await LockOrderAsync(orderId, cancellationToken);
            if (lockedOrder == null || lockedOrder.Status != "issue_open" ||
                !await CanRefundUnderLockAsync(orderId, payment, payouts, money,
                    cancellationToken))
            {
                return false;
            }

            Payment applied = await _database.Payments.SingleAsync(
                candidate => candidate.Id == payment.Id, cancellationToken);
            await _database.Entry(applied).ReloadAsync(cancellationToken);
            if (_database.Entry(applied).State == EntityState.Detached ||
                applied.Status != "succeeded" || applied.AppliedAt == null)
            {
                return false;
            }

            DateTimeOffset now = _clock.GetUtcNow();
            applied.Status = "refunded";
            applied.RefundedAt = now;
            applied.UpdatedAt = now;
            lockedOrder.Status = "cancelled";
            lockedOrder.UpdatedAt = now;
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        private async Task<bool> CanRefundUnderLockAsync(
            Guid orderId, Payment payment, Payout[] reconciledPayouts,
            SettlementMoneySnapshot money, CancellationToken cancellationToken)
        {
            Payout[] payouts = await _database.Payouts.AsNoTracking()
                .Where(candidate => candidate.OrderId == orderId)
                .ToArrayAsync(cancellationToken);
            if (payouts.Length != reconciledPayouts.Length)
            {
                return false;
            }

            foreach (Payout payout in payouts)
            {
                Payout? verified = reconciledPayouts.SingleOrDefault(candidate =>
                {
                    return candidate.Id == payout.Id;
                });
                if (payout.Status != "failed" || verified == null ||
                    payout.UpdatedAt != verified.UpdatedAt ||
                    payout.ProviderTransferId != verified.ProviderTransferId)
                {
                    return false;
                }
            }

            OrderIssue? issue = await _database.OrderIssues.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.OrderId == orderId, cancellationToken);
            Payment[] receipts = await _database.Payments.AsNoTracking()
                .Where(candidate => candidate.OrderId == orderId)
                .ToArrayAsync(cancellationToken);
            Payment? applied = receipts.SingleOrDefault(candidate =>
            {
                return candidate.AppliedAt != null;
            });
            OrderAgreement? agreement = await _database.OrderAgreements.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.OrderId == orderId, cancellationToken);
            if (issue?.Resolution != "refund_buyer" || issue.ResolvedAt == null ||
                applied == null || applied.Id != payment.Id || applied.PaidAt == null ||
                applied.Status != "succeeded" || applied.RefundedAt != null ||
                agreement == null || applied.Currency.Trim() != "THB")
            {
                return false;
            }

            foreach (Payment receipt in receipts)
            {
                if (receipt.Id != applied.Id &&
                    (receipt.PaidAt != null || receipt.Status == "pending"))
                {
                    return false;
                }
            }

            decimal expected = (decimal)agreement.ItemPriceMinor +
                agreement.ShippingFeeMinor + agreement.BuyerFeeMinor;
            return expected >= 1 && expected <= long.MaxValue &&
                applied.AmountMinor == expected && money.IsAuthoritative &&
                !money.HasOpenPaymentSession &&
                money.AppliedPaymentId == applied.Id &&
                money.ReceivedMinor == expected && money.Currency == "THB";
        }

        private bool HasPayoutProvider()
        {
            return _payoutProvider != null &&
                _payoutProvider.SupportsDurableIdempotencyAndReconciliation &&
                !string.IsNullOrWhiteSpace(_payoutProvider.ProviderCode) &&
                _payoutProvider.ProviderCode.Length <= 100;
        }

        private async Task<Order?> LockOrderAsync(Guid id, CancellationToken cancellationToken)
        {
            Order? order = await _database.Orders.FromSqlInterpolated(
                    $"SELECT * FROM orders WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (order != null)
            {
                await _database.Entry(order).ReloadAsync(cancellationToken);
                if (_database.Entry(order).State == EntityState.Detached)
                {
                    return null;
                }
            }

            return order;
        }

        private async Task<PayoutPreparation?> GetPayoutPreparationAsync(
            Order order, CancellationToken cancellationToken)
        {
            Product? product = await _database.Products.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == order.ProductId, cancellationToken);
            if (product == null)
            {
                return null;
            }

            User? seller = await _database.Users.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == product.SellerId, cancellationToken);
            SellerBankAccount? account = await _database.SellerBankAccounts.FromSqlInterpolated(
                    $"SELECT * FROM seller_bank_accounts WHERE user_id = {product.SellerId} AND is_active = TRUE FOR UPDATE")
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            OrderAgreement? agreement = await _database.OrderAgreements.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.OrderId == order.Id, cancellationToken);
            OrderShipment? shipment = await _database.OrderShipments.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.OrderId == order.Id, cancellationToken);
            DigitalFulfillment? digitalFulfillment = await _database.DigitalFulfillments.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.OrderId == order.Id, cancellationToken);
            if (seller == null || account == null || agreement == null ||
                (shipment == null) == (digitalFulfillment == null) ||
                (digitalFulfillment != null &&
                    (product.ProductType != "digital" || _digitalGate?.IsEnabled != true)))
            {
                return null;
            }

            Payment[] payments = await _database.Payments.AsNoTracking()
                .Where(candidate => candidate.OrderId == order.Id).ToArrayAsync(cancellationToken);
            Payout[] payouts = await _database.Payouts.AsNoTracking()
                .Where(candidate => candidate.OrderId == order.Id).ToArrayAsync(cancellationToken);
            OrderIssue? issue = await _database.OrderIssues.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.OrderId == order.Id, cancellationToken);
            return new PayoutPreparation(agreement, shipment, digitalFulfillment,
                seller, account, payments, payouts, issue);
        }

        private sealed record PayoutPreparation(
            OrderAgreement Agreement, OrderShipment? Shipment,
            DigitalFulfillment? DigitalFulfillment, User Seller, SellerBankAccount Account,
            Payment[] Payments, Payout[] Payouts, OrderIssue? Issue);
    }
}
