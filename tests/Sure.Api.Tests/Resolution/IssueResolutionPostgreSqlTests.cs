using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;
using Sure.Api.Features.Resolution;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Resolution
{
    public sealed class IssueResolutionPostgreSqlTests
    {
        [PostgreSqlFact]
        public async Task ResolveAsync_WhenAuditUnavailable_DoesNotPersistDecision()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using SureDbContext database = fixture.Open();
            IssueResolutionService service = fixture.Service(database, new UnavailableIssueResolutionAudit());

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await service.ResolveAsync(fixture.OrderId, "release_seller", "staff-42",
                    Guid.NewGuid(), CancellationToken.None));

            await using SureDbContext verify = fixture.Open();
            Assert.Null((await verify.OrderIssues.SingleAsync(
                item => item.OrderId == fixture.OrderId)).Resolution);
            Assert.Equal("issue_open", (await verify.Orders.SingleAsync(
                item => item.Id == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenOnlyLegacyDealTermsConfigured_RejectsAndRollsBack()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using SureDbContext database = fixture.Open();
            IConfiguration legacyOnly = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:DealTermsVersion"] = "v1",
                    ["Sure:DealTermsUrl"] = "https://legacy.example/v1"
                }).Build();

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit(), legacyOnly).ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            await using SureDbContext verify = fixture.Open();
            Assert.Null((await verify.OrderIssues.SingleAsync(
                item => item.OrderId == fixture.OrderId)).Resolution);
            Assert.Equal("issue_open", (await verify.Orders.SingleAsync(
                item => item.Id == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenObsoleteAndCanonicalDealTermsCoexist_RejectsAndRollsBack()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using SureDbContext database = fixture.Open();
            IConfiguration conflicting = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:Policies:DealTerms:Version"] = "v1",
                    ["Sure:Policies:DealTerms:Url"] = "https://terms.example/v1",
                    ["Sure:DealTermsVersion"] = "v1",
                    ["Sure:DealTermsUrl"] = "https://legacy.example/v1"
                }).Build();

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit(), conflicting).ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            await using SureDbContext verify = fixture.Open();
            Assert.Null((await verify.OrderIssues.SingleAsync(
                item => item.OrderId == fixture.OrderId)).Resolution);
            Assert.Equal("issue_open", (await verify.Orders.SingleAsync(
                item => item.Id == fixture.OrderId)).Status);
        }

        [PostgreSqlTheory]
        [InlineData("Sure:DealTermsUrls:historic-v1")]
        [InlineData("Sure:Policies:DealTerms:Versions:historic-v1:Url")]
        public async Task ResolveAsync_WhenHistoricDealTermsUrlIsExplicit_UsesVersionedUrl(
            string mappingKey)
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using (SureDbContext setup = fixture.Open())
            {
                OrderAgreement agreement = await setup.OrderAgreements.SingleAsync(
                    item => item.OrderId == fixture.OrderId);
                // This isolated test schema omits immutable-evidence triggers; production does not.
                agreement.TermsVersion = "historic-v1";
                await setup.SaveChangesAsync();
            }
            IConfiguration historical = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:Policies:DealTerms:Version"] = "v2",
                    ["Sure:Policies:DealTerms:Url"] = "https://terms.example/v2",
                    [mappingKey] = "https://terms.example/historic-v1"
                }).Build();
            await using SureDbContext database = fixture.Open();

            var response = await fixture.Service(
                database, new TransactionalTestAudit(), historical).ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None);

            Assert.Equal("historic-v1", response.Agreement.TermsVersion);
            Assert.Equal("https://terms.example/historic-v1", response.Agreement.TermsUrl);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenHistoricDealTermsMappingsConflict_RollsBack()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using (SureDbContext setup = fixture.Open())
            {
                OrderAgreement agreement = await setup.OrderAgreements.SingleAsync(
                    item => item.OrderId == fixture.OrderId);
                agreement.TermsVersion = "historic-v1";
                await setup.SaveChangesAsync();
            }
            IConfiguration conflicting = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:Policies:DealTerms:Version"] = "v2",
                    ["Sure:Policies:DealTerms:Url"] = "https://terms.example/v2",
                    ["Sure:DealTermsUrls:historic-v1"] = "https://terms.example/historic-v1",
                    ["Sure:Policies:DealTerms:Versions:historic-v1:Url"] =
                        "https://terms.example/different-v1"
                }).Build();
            await using SureDbContext database = fixture.Open();

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit(), conflicting).ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            await using SureDbContext verify = fixture.Open();
            Assert.Null((await verify.OrderIssues.SingleAsync(
                item => item.OrderId == fixture.OrderId)).Resolution);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenActiveVersionAliasConflicts_RollsBack()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            IConfiguration conflicting = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:Policies:DealTerms:Version"] = "v1",
                    ["Sure:Policies:DealTerms:Url"] = "https://terms.example/v1",
                    ["Sure:Policies:DealTerms:Versions:v1:Url"] =
                        "https://terms.example/different-v1"
                }).Build();
            await using SureDbContext database = fixture.Open();

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit(), conflicting).ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            await using SureDbContext verify = fixture.Open();
            Assert.Null((await verify.OrderIssues.SingleAsync(
                item => item.OrderId == fixture.OrderId)).Resolution);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenReleased_AuditsAndPersistsThenSameDecisionIsIdempotent()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            TransactionalTestAudit audit = new TransactionalTestAudit();
            Guid correlation = Guid.NewGuid();
            await using SureDbContext database = fixture.Open();
            IssueResolutionService service = fixture.Service(database, audit);

            var first = await service.ResolveAsync(
                fixture.OrderId, "release_seller", "staff-42", correlation, CancellationToken.None);
            var again = await service.ResolveAsync(
                fixture.OrderId, "release_seller", "staff-42", correlation, CancellationToken.None);

            Assert.Equal("staff", first.ViewerRole);
            Assert.Equal("completed", first.Status);
            Assert.NotNull(first.ReleaseEligibleAt);
            Assert.Equal(first.ReleaseEligibleAt, again.ReleaseEligibleAt);
            Assert.Equal(2, audit.Recorded.Count);
            Assert.All(audit.Recorded, record =>
            {
                Assert.Equal("staff-42", record.Actor);
                Assert.Equal(correlation, record.Correlation);
            });
            await using SureDbContext verify = fixture.Open();
            Assert.Equal("release_seller", (await verify.OrderIssues.SingleAsync(
                item => item.OrderId == fixture.OrderId)).Resolution);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenRefundBuyer_KeepsPaymentAndOrderPendingProviderConfirmation()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using SureDbContext database = fixture.Open();
            IssueResolutionService service = fixture.Service(database, new TransactionalTestAudit());

            var response = await service.ResolveAsync(
                fixture.OrderId, "refund_buyer", "staff-42", Guid.NewGuid(), CancellationToken.None);

            Assert.Equal("issue_open", response.Status);
            Assert.True(response.RefundPending);
            Assert.Equal("succeeded", response.Payment?.Status);
            Assert.Null(response.Payment?.RefundedAt);
            Assert.Equal("sold", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenDifferentDecisionAlreadyRecorded_Returns7006WithoutOverwrite()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using SureDbContext database = fixture.Open();
            IssueResolutionService service = fixture.Service(database, new TransactionalTestAudit());
            await service.ResolveAsync(
                fixture.OrderId, "refund_buyer", "staff-42", Guid.NewGuid(), CancellationToken.None);

            BusinessException error = await Assert.ThrowsAsync<BusinessException>(async () =>
                await service.ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(), CancellationToken.None));

            Assert.Equal(ApiErrorCode.OrderIssueAlreadyResolved, error.Code);
            Assert.Equal("refund_buyer", (await database.OrderIssues.SingleAsync(
                issue => issue.OrderId == fixture.OrderId)).Resolution);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenOrderDoesNotExist_Returns4001()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using SureDbContext database = fixture.Open();

            BusinessException error = await Assert.ThrowsAsync<BusinessException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit()).ResolveAsync(
                    Guid.NewGuid(), "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            Assert.Equal(ApiErrorCode.OrderNotFound, error.Code);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenOrderHasNoIssue_Returns7005()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using (SureDbContext setup = fixture.Open())
            {
                await setup.OrderIssues.Where(issue => issue.OrderId == fixture.OrderId)
                    .ExecuteDeleteAsync();
            }
            await using SureDbContext database = fixture.Open();

            BusinessException error = await Assert.ThrowsAsync<BusinessException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit()).ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            Assert.Equal(ApiErrorCode.OrderIssueNotFound, error.Code);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenPaymentAlreadyRefunded_Returns5010()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using (SureDbContext setup = fixture.Open())
            {
                Payment applied = await setup.Payments.SingleAsync(
                    item => item.OrderId == fixture.OrderId);
                applied.Status = "refunded";
                applied.RefundedAt = fixture.Now;
                await setup.SaveChangesAsync();
            }
            await using SureDbContext database = fixture.Open();

            BusinessException error = await Assert.ThrowsAsync<BusinessException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit()).ResolveAsync(
                    fixture.OrderId, "refund_buyer", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            Assert.Equal(ApiErrorCode.PaymentRefundNotAllowed, error.Code);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenAppliedPaymentAmountIsWrong_DoesNotReleaseSeller()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using (SureDbContext setup = fixture.Open())
            {
                Payment applied = await setup.Payments.SingleAsync(
                    item => item.OrderId == fixture.OrderId);
                applied.AmountMinor = 900;
                await setup.SaveChangesAsync();
            }
            await using SureDbContext database = fixture.Open();

            BusinessException error = await Assert.ThrowsAsync<BusinessException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit()).ResolveAsync(
                    fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(),
                    CancellationToken.None));

            Assert.Equal(ApiErrorCode.PaymentAmountMismatch, error.Code);
            Assert.Equal("issue_open", (await database.Orders.SingleAsync(
                item => item.Id == fixture.OrderId)).Status);
        }

        [PostgreSqlTheory]
        [InlineData("pending", ApiErrorCode.PayoutAttemptInProgress)]
        [InlineData("processing", ApiErrorCode.PayoutOutcomeUnconfirmed)]
        [InlineData("succeeded", ApiErrorCode.PayoutAlreadySucceeded)]
        public async Task ResolveAsync_WhenPayoutConflicts_RejectsDecision(
            string payoutStatus, ApiErrorCode expected)
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using (SureDbContext setup = fixture.Open())
            {
                setup.Payouts.Add(new Payout
                {
                    Id = Guid.NewGuid(),
                    OrderId = fixture.OrderId,
                    SellerBankAccountId = fixture.BankId,
                    Provider = "test",
                    AmountMinor = 1000,
                    Currency = "THB",
                    IdempotencyKey = Guid.NewGuid().ToString(),
                    Status = payoutStatus,
                    PaidAt = payoutStatus == "succeeded" ? fixture.Now : null,
                    CreatedAt = fixture.Now,
                    UpdatedAt = fixture.Now
                });
                await setup.SaveChangesAsync();
            }

            await using SureDbContext database = fixture.Open();
            BusinessException error = await Assert.ThrowsAsync<BusinessException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit()).ResolveAsync(
                    fixture.OrderId, "refund_buyer", "staff-42", Guid.NewGuid(), CancellationToken.None));

            Assert.Equal(expected, error.Code);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhenPayoutIsProcessing_RejectsUncertainResult()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using (SureDbContext setup = fixture.Open())
            {
                setup.Payouts.Add(new Payout
                {
                    Id = Guid.NewGuid(),
                    OrderId = fixture.OrderId,
                    SellerBankAccountId = fixture.BankId,
                    Provider = "test",
                    AmountMinor = 1000,
                    Currency = "THB",
                    IdempotencyKey = Guid.NewGuid().ToString(),
                    Status = "processing",
                    CreatedAt = fixture.Now,
                    UpdatedAt = fixture.Now
                });
                await setup.SaveChangesAsync();
            }

            await using SureDbContext database = fixture.Open();
            BusinessException error = await Assert.ThrowsAsync<BusinessException>(async () =>
                await fixture.Service(database, new TransactionalTestAudit()).ResolveAsync(
                    fixture.OrderId, "refund_buyer", "staff-42", Guid.NewGuid(), CancellationToken.None));

            Assert.Equal(ApiErrorCode.PayoutOutcomeUnconfirmed, error.Code);
        }

        [PostgreSqlFact]
        public async Task ResolveAsync_WhileAuditIsPending_HoldsOrderRowLock()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            BlockingAudit audit = new BlockingAudit();
            await using SureDbContext database = fixture.Open();
            Task operation = fixture.Service(database, audit).ResolveAsync(
                fixture.OrderId, "release_seller", "staff-42", Guid.NewGuid(), CancellationToken.None);
            await audit.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            try
            {
                await using NpgsqlConnection contender = new NpgsqlConnection(
                    fixture.ConnectionString);
                await contender.OpenAsync();
                await using NpgsqlTransaction transaction = await contender.BeginTransactionAsync();
                await using NpgsqlCommand lockAttempt = new NpgsqlCommand(
                    "SELECT id FROM orders WHERE id = @orderId FOR UPDATE NOWAIT", contender, transaction);
                lockAttempt.Parameters.AddWithValue("orderId", fixture.OrderId);

                PostgresException conflict = await Assert.ThrowsAsync<PostgresException>(
                    async () => await lockAttempt.ExecuteScalarAsync());
                Assert.Equal(PostgresErrorCodes.LockNotAvailable, conflict.SqlState);
            }
            finally
            {
                audit.Resume.SetResult();
                await operation;
            }
        }

        private sealed class TransactionalTestAudit : IIssueResolutionAudit
        {
            public List<(string Actor, Guid Correlation)> Recorded { get; } = new List<(string, Guid)>();

            public async Task RecordAsync(
                DbConnection connection, DbTransaction transaction, Guid orderId, string resolution,
                string actorId, Guid correlationId, DateTimeOffset decidedAt,
                CancellationToken cancellationToken)
            {
                await using DbCommand command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT id FROM orders WHERE id = @orderId";
                DbParameter parameter = command.CreateParameter();
                parameter.ParameterName = "orderId";
                parameter.Value = orderId;
                command.Parameters.Add(parameter);
                Assert.Equal(orderId, await command.ExecuteScalarAsync(cancellationToken));
                Recorded.Add((actorId, correlationId));
            }
        }

        private sealed class BlockingAudit : IIssueResolutionAudit
        {
            public TaskCompletionSource Entered { get; } =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource Resume { get; } =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            public async Task RecordAsync(
                DbConnection connection, DbTransaction transaction, Guid orderId, string resolution,
                string actorId, Guid correlationId, DateTimeOffset decidedAt,
                CancellationToken cancellationToken)
            {
                Entered.SetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }
        }

        private sealed class Fixture : IAsyncDisposable
        {
            public Guid OrderId { get; } = Guid.NewGuid();
            public Guid ProductId { get; } = Guid.NewGuid();
            public Guid SellerId { get; } = Guid.NewGuid();
            public Guid BuyerId { get; } = Guid.NewGuid();
            public Guid BankId { get; } = Guid.NewGuid();
            public DateTimeOffset Now { get; } = DateTimeOffset.UtcNow;
            public string ConnectionString { get; }
            private readonly string _schemaName;
            private readonly string _baseConnection;
            private readonly DbContextOptions<SureDbContext> _options;

            private Fixture(
                string schemaName, string baseConnection, string connectionString,
                DbContextOptions<SureDbContext> options)
            {
                _schemaName = schemaName;
                _baseConnection = baseConnection;
                ConnectionString = connectionString;
                _options = options;
            }

            public static async Task<Fixture> CreateAsync()
            {
                string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!;
                string schema = "resolution_test_" + Guid.NewGuid().ToString("N");
                NpgsqlConnectionStringBuilder builder = new NpgsqlConnectionStringBuilder(connection)
                {
                    SearchPath = schema,
                    Pooling = false
                };
                Fixture fixture = new Fixture(schema, connection, builder.ConnectionString,
                    new DbContextOptionsBuilder<SureDbContext>()
                        .UseNpgsql(builder.ConnectionString).Options);
                await using (NpgsqlConnection setupConnection = new NpgsqlConnection(connection))
                {
                    await setupConnection.OpenAsync();
                    await using NpgsqlCommand create = setupConnection.CreateCommand();
                    create.CommandText = $"CREATE SCHEMA \"{schema}\"";
                    await create.ExecuteNonQueryAsync();
                    foreach (string table in new[]
                    {
                        "users", "seller_bank_accounts", "products", "product_photos",
                        "orders", "order_agreements", "order_shipments", "order_issues",
                        "payments", "payouts"
                    })
                    {
                        create.CommandText =
                            $"CREATE TABLE \"{schema}\".\"{table}\" (LIKE public.\"{table}\" INCLUDING ALL)";
                        await create.ExecuteNonQueryAsync();
                    }
                    create.CommandText =
                        $"CREATE TABLE \"{schema}\".digital_fulfillments " +
                        "(LIKE digital_fulfillments INCLUDING ALL)";
                    await create.ExecuteNonQueryAsync();
                }

                await using SureDbContext setup = fixture.Open();
                setup.Users.Add(CreateUser(fixture.SellerId, fixture.Now));
                setup.Users.Add(CreateUser(fixture.BuyerId, fixture.Now));
                setup.SellerBankAccounts.Add(new SellerBankAccount
                {
                    Id = fixture.BankId,
                    UserId = fixture.SellerId,
                    BankCode = "test",
                    AccountHolderName = "Test",
                    AccountReference = Guid.NewGuid().ToString(),
                    AccountLast4 = "1234",
                    VerificationStatus = "verified",
                    VerifiedAt = fixture.Now,
                    IsActive = true,
                    CreatedAt = fixture.Now,
                    UpdatedAt = fixture.Now
                });
                setup.Products.Add(new Product
                {
                    Id = fixture.ProductId,
                    SellerId = fixture.SellerId,
                    Status = "sold",
                    ShareToken = Guid.NewGuid().ToString("N"),
                    Currency = "THB",
                    Title = "Test",
                    Description = "A description",
                    Condition = "good",
                    HasDefects = false,
                    ItemPriceMinor = 1000,
                    ShippingFeeMinor = 0,
                    InspectionHours = 24,
                    CreatedAt = fixture.Now,
                    UpdatedAt = fixture.Now
                });
                setup.Orders.Add(new Order
                {
                    Id = fixture.OrderId,
                    BuyerId = fixture.BuyerId,
                    ProductId = fixture.ProductId,
                    OrderNumber = fixture.OrderId.ToString("N"),
                    Status = "issue_open",
                    CreatedAt = fixture.Now,
                    UpdatedAt = fixture.Now
                });
                setup.OrderAgreements.Add(new OrderAgreement
                {
                    OrderId = fixture.OrderId,
                    ProductRevision = 1,
                    ProductSnapshot =
                        """
                        {"title":"Test","description":"A description","condition":"good",
                         "hasDefects":false,"seller":{"displayName":"Test","verificationStatus":"verified"},
                         "photos":[{"photoId":"7b20a646-015e-43cf-9120-034e65008a28",
                                    "storageKey":"immutable/test","sortOrder":1,"isDefect":false}]}
                        """,
                    Currency = "THB",
                    ItemPriceMinor = 1000,
                    ShippingFeeMinor = 0,
                    BuyerFeeMinor = 0,
                    SellerFeeMinor = 0,
                    InspectionHours = 24,
                    TermsVersion = "v1",
                    AgreedAt = fixture.Now
                });
                setup.OrderShipments.Add(new OrderShipment
                {
                    OrderId = fixture.OrderId,
                    RecipientName = "Buyer",
                    RecipientPhoneE164 = "+66812345678",
                    RecipientAddress = "Test address",
                    Carrier = "test",
                    TrackingNumber = "TRACK-123",
                    ShippedAt = fixture.Now.AddDays(-2),
                    DeliveredAt = fixture.Now.AddDays(-1),
                    CreatedAt = fixture.Now,
                    UpdatedAt = fixture.Now
                });
                setup.OrderIssues.Add(new OrderIssue
                {
                    OrderId = fixture.OrderId,
                    Description = "Issue",
                    OpenedAt = fixture.Now.AddHours(-2)
                });
                setup.Payments.Add(new Payment
                {
                    Id = Guid.NewGuid(),
                    OrderId = fixture.OrderId,
                    Provider = "stripe",
                    ProviderPaymentId = Guid.NewGuid().ToString(),
                    IdempotencyKey = Guid.NewGuid().ToString(),
                    Method = "card",
                    AmountMinor = 1000,
                    Currency = "THB",
                    Status = "succeeded",
                    PaidAt = fixture.Now.AddDays(-2),
                    AppliedAt = fixture.Now.AddDays(-2),
                    CreatedAt = fixture.Now,
                    UpdatedAt = fixture.Now
                });
                await setup.SaveChangesAsync();
                return fixture;
            }

            public SureDbContext Open()
            {
                return new SureDbContext(_options);
            }

            public IssueResolutionService Service(
                SureDbContext database, IIssueResolutionAudit audit,
                IConfiguration? configuration = null)
            {
                IConfiguration configured = configuration ?? new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Sure:Policies:DealTerms:Version"] = "v1",
                        ["Sure:Policies:DealTerms:Url"] = "https://terms.example/v1"
                    }).Build();
                return new IssueResolutionService(database, audit, TimeProvider.System,
                    configured, new TestPhotoReader());
            }

            public async ValueTask DisposeAsync()
            {
                await using NpgsqlConnection cleanup = new NpgsqlConnection(_baseConnection);
                await cleanup.OpenAsync();
                await using NpgsqlCommand drop = cleanup.CreateCommand();
                drop.CommandText = $"DROP SCHEMA \"{_schemaName}\" CASCADE";
                await drop.ExecuteNonQueryAsync();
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
                    SellerStatus = "verified",
                    TermsVersion = "v1",
                    TermsAcceptedAt = now,
                    PrivacyNoticeVersion = "v1",
                    PrivacyNoticeShownAt = now,
                    CreatedAt = now,
                    UpdatedAt = now
                };
            }
        }

        private sealed class TestPhotoReader : IProductPhotoReader
        {
            public string GetReadUrl(string storageKey)
            {
                return "https://photos.example/test";
            }
        }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class PostgreSqlTheoryAttribute : TheoryAttribute
    {
        public PostgreSqlTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(
                    Environment.GetEnvironmentVariable("ConnectionStrings__Sure")))
            {
                Skip = "Set ConnectionStrings__Sure to run PostgreSQL integration tests.";
            }
        }
    }
}
