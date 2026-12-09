using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Features.Orders;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Members
{
    public sealed class MemberReadService : IMemberReadService
    {
        private readonly SureDbContext _database;
        private readonly SellerReadinessEvaluator _readiness;
        private readonly DashboardSnapshotReader _snapshots;
        private readonly DigitalReadyProjection? _digitalReady;

        public MemberReadService(
            SureDbContext database,
            SellerReadinessEvaluator readiness,
            DashboardSnapshotReader snapshots,
            DigitalReadyProjection? digitalReady = null)
        {
            _database = database;
            _readiness = readiness;
            _snapshots = snapshots;
            _digitalReady = digitalReady;
        }

        public async Task<MemberResponse> GetMemberAsync(
            Guid memberId, CancellationToken cancellationToken)
        {
            User? member = await _database.Users.AsNoTracking()
                .SingleOrDefaultAsync(user => user.Id == memberId, cancellationToken);

            if (member == null)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            if (member.AccountStatus != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            SellerBankAccount? account = await _database.SellerBankAccounts.AsNoTracking()
                .SingleOrDefaultAsync(
                    bank => bank.UserId == memberId && bank.IsActive,
                    cancellationToken);
            SellerReadiness readiness = _readiness.Evaluate(member, account);
            MaskedBankAccountResponse? maskedAccount = null;
            if (account != null)
            {
                maskedAccount = new MaskedBankAccountResponse(
                    account.Id, account.BankCode, account.AccountLast4,
                    account.VerificationStatus, account.IsActive);
            }

            return new MemberResponse(
                member.Id, member.DisplayName, member.PhoneE164,
                member.PhoneVerifiedAt, member.AccountStatus, member.SellerStatus,
                new SellerReadinessResponse(
                    readiness.CanAcceptPayment, readiness.BlockingCodes),
                maskedAccount);
        }

        public async Task<DashboardResponse> GetDashboardAsync(
            Guid memberId, CancellationToken cancellationToken)
        {
            await GetMemberAsync(memberId, cancellationToken);

            var orders = await (
                from order in _database.Orders.AsNoTracking()
                join product in _database.Products.AsNoTracking()
                    on order.ProductId equals product.Id
                join agreement in _database.OrderAgreements.AsNoTracking()
                    on order.Id equals agreement.OrderId
                where product.SellerId == memberId
                orderby order.CreatedAt descending, order.Id descending
                select new
                {
                    order.Id,
                    order.OrderNumber,
                    order.Status,
                    order.CreatedAt,
                    agreement.ProductSnapshot,
                    agreement.ItemPriceMinor,
                    agreement.ShippingFeeMinor,
                    agreement.BuyerFeeMinor,
                    agreement.SellerFeeMinor
                }).ToListAsync(cancellationToken);

            List<Guid> orderIds = new List<Guid>();
            foreach (var order in orders)
            {
                orderIds.Add(order.Id);
            }
            var payments = await _database.Payments.AsNoTracking()
                .Where(payment => orderIds.Contains(payment.OrderId))
                .Select(payment => new
                {
                    payment.OrderId,
                    payment.Status,
                    payment.AppliedAt,
                    payment.RefundedAt
                }).ToListAsync(cancellationToken);
            var payouts = await _database.Payouts.AsNoTracking()
                .Where(payout => orderIds.Contains(payout.OrderId))
                .Select(payout => new
                {
                    payout.OrderId,
                    payout.Status,
                    payout.CreatedAt
                }).ToListAsync(cancellationToken);
            var issues = await _database.OrderIssues.AsNoTracking()
                .Where(issue => orderIds.Contains(issue.OrderId))
                .Select(issue => new
                {
                    issue.OrderId,
                    issue.ResolvedAt,
                    issue.Resolution
                }).ToListAsync(cancellationToken);

            List<DashboardOrderState> balances = new List<DashboardOrderState>();
            List<OrderListItemResponse> latest = new List<OrderListItemResponse>();
            foreach (var order in orders)
            {
                var applied = payments.Where(payment =>
                {
                    return payment.OrderId == order.Id && payment.AppliedAt != null;
                }).ToArray();
                if (applied.Length > 1)
                {
                    throw new InvalidOperationException(
                        "Multiple applied payments require reconciliation.");
                }

                var orderPayouts = payouts.Where(payout =>
                {
                    return payout.OrderId == order.Id;
                }).OrderByDescending(payout =>
                {
                    return payout.CreatedAt;
                }).ToArray();
                if (orderPayouts.Count(payout =>
                {
                    return payout.Status == "succeeded";
                }) > 1)
                {
                    throw new InvalidOperationException(
                        "Multiple successful payouts require reconciliation.");
                }

                List<string> payoutStatuses = new List<string>();
                foreach (var payout in orderPayouts)
                {
                    payoutStatuses.Add(payout.Status);
                }

                string? payoutStatus =
                    DashboardAccounting.GetPayoutStatus(payoutStatuses);
                bool isRefunded = false;
                if (applied.Length == 1)
                {
                    isRefunded = DashboardAccounting.IsConfirmedRefund(
                        applied[0].Status, applied[0].RefundedAt);
                }

                bool hasAppliedPayment = applied.Length == 1;
                bool held = issues.Any(issue =>
                {
                    return issue.OrderId == order.Id &&
                        (issue.ResolvedAt == null || issue.Resolution == "refund_buyer");
                });

                long buyerTotal = checked(
                    checked(order.ItemPriceMinor + order.ShippingFeeMinor) +
                    order.BuyerFeeMinor);
                long sellerTotal = checked(
                    checked(order.ItemPriceMinor + order.ShippingFeeMinor) -
                    order.SellerFeeMinor);
                balances.Add(new DashboardOrderState(
                    sellerTotal, hasAppliedPayment, isRefunded, held, payoutStatus));

                if (latest.Count < 5)
                {
                    (string title, string? photoUrl, string productType) =
                        _snapshots.Read(order.ProductSnapshot);
                    latest.Add(new OrderListItemResponse(
                        order.Id, order.OrderNumber, order.Status, title, photoUrl,
                        order.ItemPriceMinor, buyerTotal, sellerTotal, payoutStatus,
                        order.CreatedAt, productType));
                }
            }

            DashboardTotals totals = DashboardAccounting.Calculate(balances);
            return new DashboardResponse(
                totals.PendingAmountMinor, totals.HeldForIssueMinor,
                totals.PayoutProcessingMinor, totals.PendingOrderCount,
                latest.ToArray());
        }

        public async Task<BuyerDashboardResponse> GetBuyerDashboardAsync(
            Guid memberId, CancellationToken cancellationToken)
        {
            await GetMemberAsync(memberId, cancellationToken);
            string[] statuses = await _database.Orders.AsNoTracking()
                .Where(order => order.BuyerId == memberId)
                .Select(order => order.Status).ToArrayAsync(cancellationToken);
            Guid[] readyIds = _digitalReady == null ? Array.Empty<Guid>() :
                await _digitalReady.GetReadyOrderIdsAsync(memberId, cancellationToken);
            var latest = await (
                from order in _database.Orders.AsNoTracking()
                join agreement in _database.OrderAgreements.AsNoTracking()
                    on order.Id equals agreement.OrderId
                where order.BuyerId == memberId
                orderby order.CreatedAt descending, order.Id descending
                select new { Order = order, Agreement = agreement })
                .Take(5).ToListAsync(cancellationToken);
            List<OrderListItemResponse> items = new List<OrderListItemResponse>();
            foreach (var item in latest)
            {
                (string title, string? photoUrl, string type) =
                    _snapshots.Read(item.Agreement.ProductSnapshot);
                long buyerTotal = checked(checked(item.Agreement.ItemPriceMinor +
                    item.Agreement.ShippingFeeMinor) + item.Agreement.BuyerFeeMinor);
                long sellerTotal = checked(checked(item.Agreement.ItemPriceMinor +
                    item.Agreement.ShippingFeeMinor) - item.Agreement.SellerFeeMinor);
                items.Add(new OrderListItemResponse(item.Order.Id, item.Order.OrderNumber,
                    item.Order.Status, title, photoUrl, item.Agreement.ItemPriceMinor,
                    buyerTotal, sellerTotal, null, item.Order.CreatedAt, type, "buyer"));
            }
            return new BuyerDashboardResponse
            {
                AwaitingPaymentCount = statuses.Count(status => status == "awaiting_payment"),
                AwaitingShipmentCount = statuses.Count(status => status == "awaiting_shipment"),
                ShippedCount = statuses.Count(status => status == "shipped"),
                InspectionCount = statuses.Count(status => status == "inspection"),
                OpenIssueCount = statuses.Count(status => status == "issue_open"),
                DigitalReadyCount = readyIds.Length,
                LatestOrders = items.ToArray()
            };
        }

    }
}
