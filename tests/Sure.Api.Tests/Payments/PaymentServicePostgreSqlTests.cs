using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Features.Members;
using Sure.Api.Features.Payments;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Payments
{
    public sealed class PaymentServicePostgreSqlTests
    {
        [PostgreSqlFact]
        public async Task CreateAsync_WhenUnappliedReceiptExists_DoesNotStartAnotherCharge()
        {
            string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!;
            DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                .UseNpgsql(connection).Options;
            Guid sellerId = Guid.NewGuid();
            Guid buyerId = Guid.NewGuid();
            Guid orderId = Guid.NewGuid();
            Guid productId = Guid.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            Guid paymentId = Guid.NewGuid();
            using (SureDbContext setup = new SureDbContext(options))
            {
                setup.Users.Add(CreateUser(sellerId, "verified", now));
                setup.Users.Add(CreateUser(buyerId, "not_started", now));
                setup.SellerBankAccounts.Add(new SellerBankAccount
                {
                    Id = Guid.NewGuid(),
                    UserId = sellerId,
                    BankCode = "test",
                    AccountHolderName = "Test",
                    AccountReference = Guid.NewGuid().ToString(),
                    AccountLast4 = "1234",
                    VerificationStatus = "verified",
                    VerifiedAt = now,
                    IsActive = true,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                setup.Products.Add(new Product
                {
                    Id = productId,
                    SellerId = sellerId,
                    Status = "reserved",
                    Currency = "THB",
                    ShareToken = Guid.NewGuid().ToString("N"),
                    Title = "Test product",
                    Description = "Test description",
                    Condition = "good",
                    HasDefects = false,
                    ItemPriceMinor = 1000,
                    ShippingFeeMinor = 0,
                    CreatedAt = now,
                    UpdatedAt = now,
                    InspectionHours = 24
                });
                setup.Orders.Add(new Order
                {
                    Id = orderId,
                    BuyerId = buyerId,
                    ProductId = productId,
                    OrderNumber = orderId.ToString("N"),
                    Status = "awaiting_payment",
                    ReservationExpiresAt = now.AddHours(2),
                    CreatedAt = now,
                    UpdatedAt = now
                });
                setup.OrderAgreements.Add(new OrderAgreement
                {
                    OrderId = orderId,
                    ProductRevision = 0,
                    ProductSnapshot = "{}",
                    Currency = "THB",
                    ItemPriceMinor = 1000,
                    ShippingFeeMinor = 0,
                    BuyerFeeMinor = 0,
                    SellerFeeMinor = 0,
                    InspectionHours = 24,
                    TermsVersion = "v1",
                    AgreedAt = now
                });
                setup.Payments.Add(new Payment
                {
                    Id = paymentId,
                    OrderId = orderId,
                    Provider = "stripe",
                    ProviderPaymentId = "cs_test_" + paymentId.ToString("N"),
                    IdempotencyKey = Guid.NewGuid().ToString("D"),
                    Method = "card",
                    AmountMinor = 1500,
                    Currency = "THB",
                    Status = "succeeded",
                    PaidAt = now,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                await setup.SaveChangesAsync();
            }

            try
            {
                using SureDbContext database = new SureDbContext(options);
                PaymentService service = new PaymentService(
                    database, new ThrowingGateway(), new SellerReadinessEvaluator(), TimeProvider.System);

                BusinessException mismatch = await Assert.ThrowsAsync<BusinessException>(async () =>
                    await service.CreateAsync(orderId, buyerId, Guid.NewGuid(), "card",
                        CancellationToken.None));
                Assert.Equal(ApiErrorCode.PaymentOutcomeUnconfirmed, mismatch.Code);

                Payment payment = await database.Payments.SingleAsync(candidate => candidate.Id == paymentId);
                payment.Status = "pending";
                await database.SaveChangesAsync();

                BusinessException unresolved = await Assert.ThrowsAsync<BusinessException>(async () =>
                    await service.CreateAsync(orderId, buyerId, Guid.NewGuid(), "card",
                        CancellationToken.None));
                Assert.Equal(ApiErrorCode.PaymentOutcomeUnconfirmed, unresolved.Code);

                payment.AppliedAt = now;
                await database.SaveChangesAsync();
                BusinessException held = await Assert.ThrowsAsync<BusinessException>(async () =>
                    await service.CreateAsync(orderId, buyerId, Guid.NewGuid(), "card",
                        CancellationToken.None));
                Assert.Equal(ApiErrorCode.PaymentAlreadyApplied, held.Code);
                Assert.Equal(1, await database.Payments.CountAsync(
                    candidate => candidate.OrderId == orderId));
            }
            finally
            {
                using SureDbContext cleanup = new SureDbContext(options);
                await using var cleanupTransaction = await cleanup.Database.BeginTransactionAsync();
                await cleanup.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = replica");
                await cleanup.Payments.Where(payment => payment.OrderId == orderId).ExecuteDeleteAsync();
                await cleanup.OrderAgreements.Where(agreement => agreement.OrderId == orderId)
                    .ExecuteDeleteAsync();
                await cleanup.Orders.Where(order => order.Id == orderId).ExecuteDeleteAsync();
                await cleanup.Products.Where(product => product.Id == productId).ExecuteDeleteAsync();
                await cleanup.SellerBankAccounts.Where(bank => bank.UserId == sellerId)
                    .ExecuteDeleteAsync();
                await cleanup.Users.Where(user => user.Id == sellerId || user.Id == buyerId)
                    .ExecuteDeleteAsync();
                await cleanupTransaction.CommitAsync();
            }
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenProviderTimesOut_KeepsPendingAndReusesSamePayment()
        {
            string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!;
            DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                .UseNpgsql(connection).Options;
            Guid sellerId = Guid.NewGuid();
            Guid buyerId = Guid.NewGuid();
            Guid orderId = Guid.NewGuid();
            Guid productId = Guid.NewGuid();
            Guid key = Guid.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            using (SureDbContext setup = new SureDbContext(options))
            {
                setup.Users.Add(CreateUser(sellerId, "verified", now));
                setup.Users.Add(CreateUser(buyerId, "not_started", now));
                setup.SellerBankAccounts.Add(new SellerBankAccount
                {
                    Id = Guid.NewGuid(),
                    UserId = sellerId,
                    BankCode = "test",
                    AccountHolderName = "Test",
                    AccountReference = Guid.NewGuid().ToString(),
                    AccountLast4 = "1234",
                    VerificationStatus = "verified",
                    VerifiedAt = now,
                    IsActive = true,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                setup.Products.Add(new Product
                {
                    Id = productId,
                    SellerId = sellerId,
                    Status = "reserved",
                    Currency = "THB",
                    ShareToken = Guid.NewGuid().ToString("N"),
                    Title = "Test product",
                    Description = "Test description",
                    Condition = "good",
                    HasDefects = false,
                    ItemPriceMinor = 1000,
                    ShippingFeeMinor = 0,
                    CreatedAt = now,
                    UpdatedAt = now,
                    InspectionHours = 24
                });
                setup.Orders.Add(new Order
                {
                    Id = orderId,
                    BuyerId = buyerId,
                    ProductId = productId,
                    OrderNumber = orderId.ToString("N"),
                    Status = "awaiting_payment",
                    ReservationExpiresAt = now.AddHours(24),
                    CreatedAt = now,
                    UpdatedAt = now
                });
                setup.OrderAgreements.Add(new OrderAgreement
                {
                    OrderId = orderId,
                    ProductRevision = 0,
                    ProductSnapshot = "{}",
                    Currency = "THB",
                    ItemPriceMinor = 1000,
                    ShippingFeeMinor = 0,
                    BuyerFeeMinor = 0,
                    SellerFeeMinor = 0,
                    InspectionHours = 24,
                    TermsVersion = "v1",
                    AgreedAt = now
                });
                await setup.SaveChangesAsync();
            }

            try
            {
                using SureDbContext database = new SureDbContext(options);
                ThrowingGateway gateway = new ThrowingGateway();
                PaymentService service = new PaymentService(
                    database, gateway, new SellerReadinessEvaluator(), TimeProvider.System);

                await Assert.ThrowsAsync<TimeoutException>(async () =>
                    await service.CreateAsync(orderId, buyerId, key, "card", CancellationToken.None));

                database.ChangeTracker.Clear();
                Payment saved = await database.Payments.SingleAsync(payment => payment.OrderId == orderId);
                Assert.Equal("pending", saved.Status);
                Assert.Null(saved.ProviderPaymentId);
                await Assert.ThrowsAsync<TimeoutException>(async () =>
                    await service.CreateAsync(orderId, buyerId, key, "card", CancellationToken.None));
                Assert.Equal(saved.Id, (await database.Payments.SingleAsync(payment => payment.OrderId == orderId)).Id);
                Assert.Equal(2, gateway.ExpirationSeconds.Count);
                Assert.Equal(gateway.ExpirationSeconds[0], gateway.ExpirationSeconds[1]);
                Assert.Equal(saved.CreatedAt.AddHours(23).ToUnixTimeSeconds(),
                    gateway.ExpirationSeconds[0]);
            }
            finally
            {
                using SureDbContext cleanup = new SureDbContext(options);
                await using var cleanupTransaction = await cleanup.Database.BeginTransactionAsync();
                // This test must remove its own immutable agreement; local replica mode affects only this transaction.
                await cleanup.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = replica");
                await cleanup.Payments.Where(payment => payment.OrderId == orderId).ExecuteDeleteAsync();
                await cleanup.OrderAgreements.Where(agreement => agreement.OrderId == orderId).ExecuteDeleteAsync();
                await cleanup.Orders.Where(order => order.Id == orderId).ExecuteDeleteAsync();
                await cleanup.Products.Where(product => product.Id == productId).ExecuteDeleteAsync();
                await cleanup.SellerBankAccounts.Where(bank => bank.UserId == sellerId).ExecuteDeleteAsync();
                await cleanup.Users.Where(user => user.Id == sellerId || user.Id == buyerId).ExecuteDeleteAsync();
                await cleanupTransaction.CommitAsync();
            }
        }

        private static User CreateUser(Guid id, string sellerStatus, DateTimeOffset now)
        {
            return new User
            {
                Id = id,
                AuthSubject = id.ToString(),
                PhoneE164 = "+66" + id.ToString("N")[..9],
                PhoneVerifiedAt = now,
                DisplayName = "Test",
                AccountStatus = "active",
                SellerStatus = sellerStatus,
                TermsVersion = "v1",
                TermsAcceptedAt = now,
                PrivacyNoticeVersion = "v1",
                PrivacyNoticeShownAt = now,
                CreatedAt = now,
                UpdatedAt = now
            };
        }

        private sealed class ThrowingGateway : IStripeGateway
        {
            public List<long> ExpirationSeconds { get; } = new List<long>();

            public Task<StripeSession> CreateSessionAsync(
                Payment payment, DateTimeOffset expiresAt, CancellationToken cancellationToken)
            {
                ExpirationSeconds.Add(expiresAt.ToUnixTimeSeconds());
                throw new TimeoutException("Provider timeout.");
            }

            public Task<StripeSession> GetSessionAsync(string sessionId, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }

            public Task<StripeSession> GetSessionForRefundAsync(string refundId, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }
        }
    }
}
