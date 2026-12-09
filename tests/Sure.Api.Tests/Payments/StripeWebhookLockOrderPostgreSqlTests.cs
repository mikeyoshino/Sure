using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Sure.Api.Features.Payments;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Payments
{
    public sealed class StripeWebhookLockOrderPostgreSqlTests
    {
        [PostgreSqlFact]
        public async Task ProcessAsync_WhenReceiptIsVerified_LocksProductBeforeOrder()
        {
            string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!;
            LockOrderInterceptor interceptor = new LockOrderInterceptor();
            DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                .UseNpgsql(connection).AddInterceptors(interceptor).Options;
            Guid sellerId = Guid.NewGuid();
            Guid buyerId = Guid.NewGuid();
            Guid productId = Guid.NewGuid();
            Guid orderId = Guid.NewGuid();
            Guid paymentId = Guid.NewGuid();
            string sessionId = "cs_test_" + paymentId.ToString("N");
            DateTimeOffset now = DateTimeOffset.UtcNow;

            using (SureDbContext setup = new SureDbContext(options))
            {
                setup.Users.Add(CreateUser(sellerId, now));
                setup.Users.Add(CreateUser(buyerId, now));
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
                    InspectionHours = 24,
                    CreatedAt = now,
                    UpdatedAt = now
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
                    ProviderPaymentId = sessionId,
                    IdempotencyKey = Guid.NewGuid().ToString("D"),
                    Method = "card",
                    AmountMinor = 1000,
                    Currency = "THB",
                    Status = "pending",
                    CreatedAt = now,
                    UpdatedAt = now
                });
                await setup.SaveChangesAsync();
            }

            try
            {
                using SureDbContext database = new SureDbContext(options);
                StripeSession session = new StripeSession(
                    sessionId, paymentId, orderId, "card", 1000, "THB", "paid",
                    "complete", null, now.AddHours(1), true, 1000, 0);
                RecordingGateway gateway = new RecordingGateway(database, session);
                StripeWebhookService service = new StripeWebhookService(database, gateway,
                    new StripeWebhookVerifier("whsec_test", false, TimeProvider.System),
                    TimeProvider.System);
                byte[] body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
                {
                    id = "evt_test",
                    type = "checkout.session.completed",
                    api_version = StripeWebhookVerifier.ApiVersion,
                    livemode = false,
                    created = now.ToUnixTimeSeconds(),
                    data = new { @object = new { id = sessionId, @object = "checkout.session" } }
                }));

                await service.ProcessAsync(body, Sign(body, now.ToUnixTimeSeconds()),
                    CancellationToken.None);

                Assert.True(gateway.CalledOutsideTransaction);
                Assert.Equal(new[] { "products", "orders" }, interceptor.LockedTables);
                database.ChangeTracker.Clear();
                Assert.Equal("awaiting_shipment", (await database.Orders.SingleAsync(
                    order => order.Id == orderId)).Status);
                Assert.Equal("sold", (await database.Products.SingleAsync(
                    product => product.Id == productId)).Status);
            }
            finally
            {
                using SureDbContext cleanup = new SureDbContext(options);
                await using var transaction = await cleanup.Database.BeginTransactionAsync();
                await cleanup.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = replica");
                await cleanup.Payments.Where(payment => payment.OrderId == orderId).ExecuteDeleteAsync();
                await cleanup.OrderAgreements.Where(agreement => agreement.OrderId == orderId)
                    .ExecuteDeleteAsync();
                await cleanup.Orders.Where(order => order.Id == orderId).ExecuteDeleteAsync();
                await cleanup.Products.Where(product => product.Id == productId).ExecuteDeleteAsync();
                await cleanup.Users.Where(user => user.Id == sellerId || user.Id == buyerId)
                    .ExecuteDeleteAsync();
                await transaction.CommitAsync();
            }
        }

        private static User CreateUser(Guid id, DateTimeOffset now)
        {
            return new User
            {
                Id = id,
                AuthSubject = id.ToString(),
                PhoneE164 = "+66" + id.ToString("N")[..9],
                PhoneVerifiedAt = now,
                DisplayName = "Test",
                AccountStatus = "active",
                SellerStatus = "not_started",
                TermsVersion = "v1",
                TermsAcceptedAt = now,
                PrivacyNoticeVersion = "v1",
                PrivacyNoticeShownAt = now,
                CreatedAt = now,
                UpdatedAt = now
            };
        }

        private static string Sign(byte[] body, long timestamp)
        {
            byte[] signed = Encoding.UTF8.GetBytes(timestamp.ToString(
                System.Globalization.CultureInfo.InvariantCulture) + ".");
            byte[] payload = new byte[signed.Length + body.Length];
            signed.CopyTo(payload, 0);
            body.CopyTo(payload, signed.Length);
            byte[] hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_test"), payload);
            return $"t={timestamp},v1={Convert.ToHexStringLower(hash)}";
        }

        private sealed class LockOrderInterceptor : DbCommandInterceptor
        {
            public List<string> LockedTables { get; } = new List<string>();

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                if (command.CommandText.Contains("FOR UPDATE", StringComparison.OrdinalIgnoreCase))
                {
                    if (command.CommandText.Contains("products", StringComparison.OrdinalIgnoreCase))
                    {
                        LockedTables.Add("products");
                    }
                    else if (command.CommandText.Contains("orders", StringComparison.OrdinalIgnoreCase))
                    {
                        LockedTables.Add("orders");
                    }
                }

                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }
        }

        private sealed class RecordingGateway : IStripeGateway
        {
            private readonly SureDbContext _database;
            private readonly StripeSession _session;
            public bool CalledOutsideTransaction { get; private set; }

            public RecordingGateway(SureDbContext database, StripeSession session)
            {
                _database = database;
                _session = session;
            }

            public Task<StripeSession> GetSessionAsync(string sessionId, CancellationToken cancellationToken)
            {
                CalledOutsideTransaction = _database.Database.CurrentTransaction == null;
                return Task.FromResult(_session);
            }

            public Task<StripeSession> CreateSessionAsync(
                Payment payment, DateTimeOffset expiresAt, CancellationToken cancellationToken)
            {
                throw new NotSupportedException();
            }

            public Task<StripeSession> GetSessionForRefundAsync(
                string refundId, CancellationToken cancellationToken)
            {
                throw new NotSupportedException();
            }
        }
    }
}
