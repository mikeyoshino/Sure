using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Sure.Api.Contracts;
using Sure.Api.Features.Fulfillment;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Deals;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Fulfillment
{
    public sealed class FulfillmentPostgreSqlTests
    {
        [PostgreSqlFact]
        public async Task SubmitShipmentAsync_WhenPaymentApplied_PersistsOnceAndRejectsChangedTracking()
        {
            await using Fixture fixture = await Fixture.CreateAsync("awaiting_shipment");
            FulfillmentService service = fixture.CreateService();
            SubmitShipmentRequest first = new SubmitShipmentRequest
            {
                Carrier = "test",
                TrackingNumber = " 12345 "
            };

            OrderResponse result = await service.SubmitShipmentAsync(
                fixture.SellerId, fixture.OrderId, first, CancellationToken.None);
            OrderResponse retry = await service.SubmitShipmentAsync(
                fixture.SellerId, fixture.OrderId,
                new SubmitShipmentRequest { Carrier = "test", TrackingNumber = "12345" },
                CancellationToken.None);
            BusinessException changed = await Assert.ThrowsAsync<BusinessException>(
                async () => await service.SubmitShipmentAsync(fixture.SellerId, fixture.OrderId,
                    new SubmitShipmentRequest { Carrier = "test", TrackingNumber = "67890" },
                    CancellationToken.None));

            Assert.Equal("shipped", result.Status);
            Assert.Equal(result.Shipment.ShippedAt, retry.Shipment.ShippedAt);
            Assert.Null(result.Shipment.DeliveredAt);
            Assert.Equal(ApiErrorCode.ShipmentAlreadySubmitted, changed.Code);
        }

        [PostgreSqlFact]
        public async Task SubmitShipmentAsync_WhenBuyerOrUnpaid_DeniesShipment()
        {
            await using Fixture fixture = await Fixture.CreateAsync("awaiting_shipment");
            FulfillmentService service = fixture.CreateService();
            SubmitShipmentRequest request = new SubmitShipmentRequest
            {
                Carrier = "test",
                TrackingNumber = "12345"
            };

            BusinessException wrongOwner = await Assert.ThrowsAsync<BusinessException>(
                async () => await service.SubmitShipmentAsync(
                    fixture.BuyerId, fixture.OrderId, request, CancellationToken.None));
            await fixture.Database.Payments.Where(item => item.OrderId == fixture.OrderId)
                .ExecuteDeleteAsync();
            BusinessException unpaid = await Assert.ThrowsAsync<BusinessException>(
                async () => await service.SubmitShipmentAsync(
                    fixture.SellerId, fixture.OrderId, request, CancellationToken.None));

            Assert.Equal(ApiErrorCode.AccessDenied, wrongOwner.Code);
            Assert.Equal(ApiErrorCode.OrderStateConflict, unpaid.Code);
        }

        [PostgreSqlFact]
        public async Task SubmitShipmentAsync_WhenPaymentHeldAfterFirstShipment_ReturnsIdenticalRetry()
        {
            await using Fixture fixture = await Fixture.CreateAsync("awaiting_shipment");
            FulfillmentService service = fixture.CreateService();
            SubmitShipmentRequest request = new SubmitShipmentRequest
            {
                Carrier = "test",
                TrackingNumber = "12345"
            };
            OrderResponse first = await service.SubmitShipmentAsync(
                fixture.SellerId, fixture.OrderId, request, CancellationToken.None);
            await fixture.Database.Payments.Where(item => item.OrderId == fixture.OrderId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, "pending"));

            OrderResponse retry = await service.SubmitShipmentAsync(
                fixture.SellerId, fixture.OrderId, request, CancellationToken.None);

            Assert.Equal("shipped", retry.Status);
            Assert.Equal(first.Shipment.ShippedAt, retry.Shipment.ShippedAt);
            Assert.Equal("pending", (await fixture.Database.Payments.AsNoTracking()
                .SingleAsync(item => item.OrderId == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task SubmitShipmentAsync_WhenCarrierRemovedAfterFirstShipment_ReturnsIdenticalRetry()
        {
            await using Fixture fixture = await Fixture.CreateAsync("awaiting_shipment");
            SubmitShipmentRequest request = new SubmitShipmentRequest
            {
                Carrier = "test",
                TrackingNumber = "12345"
            };
            OrderResponse first = await fixture.CreateService().SubmitShipmentAsync(
                fixture.SellerId, fixture.OrderId, request, CancellationToken.None);

            OrderResponse retry = await fixture.CreateService(includeCarrier: false).SubmitShipmentAsync(
                fixture.SellerId, fixture.OrderId, request, CancellationToken.None);

            Assert.Equal("shipped", retry.Status);
            Assert.Equal(first.Shipment.ShippedAt, retry.Shipment.ShippedAt);
            Assert.Equal("test", retry.Shipment.Carrier);
            Assert.Equal("12345", retry.Shipment.TrackingNumber);
        }

        [PostgreSqlFact]
        public async Task ConfirmReceiptAsync_WhenInspectionOpen_CompletesWithoutPayout()
        {
            await using Fixture fixture = await Fixture.CreateAsync("inspection");
            FulfillmentService service = fixture.CreateService();

            OrderResponse result = await service.ConfirmReceiptAsync(fixture.BuyerId, fixture.OrderId,
                new ConfirmReceiptRequest { Accepted = true }, CancellationToken.None);
            OrderResponse retry = await service.ConfirmReceiptAsync(fixture.BuyerId, fixture.OrderId,
                new ConfirmReceiptRequest { Accepted = true }, CancellationToken.None);

            Assert.Equal("completed", result.Status);
            Assert.Equal(result.BuyerConfirmedAt, retry.BuyerConfirmedAt);
            Assert.Equal(result.BuyerConfirmedAt, result.ReleaseEligibleAt);
            Assert.Empty(await fixture.Database.Payouts.Where(item => item.OrderId == fixture.OrderId).ToListAsync());
        }

        [PostgreSqlFact]
        public async Task ConfirmReceiptAsync_WhenDeadlineReached_RejectsLateConfirmation()
        {
            await using Fixture fixture = await Fixture.CreateAsync("inspection", expired: true);

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.CreateService().ConfirmReceiptAsync(
                    fixture.BuyerId, fixture.OrderId, new ConfirmReceiptRequest { Accepted = true },
                    CancellationToken.None));

            Assert.Equal(ApiErrorCode.InspectionPeriodEnded, exception.Code);
        }

        [PostgreSqlFact]
        public async Task ReportIssueAsync_WhenInspectionOpen_CreatesOnceAndBlocksConfirmation()
        {
            await using Fixture fixture = await Fixture.CreateAsync("inspection");
            FulfillmentService service = fixture.CreateService();
            ReportIssueRequest request = new ReportIssueRequest { Description = " damaged " };

            ReportIssueResult created = await service.ReportIssueAsync(
                fixture.BuyerId, fixture.OrderId, request, CancellationToken.None);
            ReportIssueResult retry = await service.ReportIssueAsync(
                fixture.BuyerId, fixture.OrderId,
                new ReportIssueRequest { Description = "damaged" }, CancellationToken.None);
            BusinessException conflicting = await Assert.ThrowsAsync<BusinessException>(
                async () => await service.ReportIssueAsync(fixture.BuyerId, fixture.OrderId,
                    new ReportIssueRequest { Description = "different" }, CancellationToken.None));
            BusinessException confirm = await Assert.ThrowsAsync<BusinessException>(
                async () => await service.ConfirmReceiptAsync(fixture.BuyerId, fixture.OrderId,
                    new ConfirmReceiptRequest { Accepted = true }, CancellationToken.None));

            Assert.True(created.Created);
            Assert.False(retry.Created);
            Assert.Equal("issue_open", created.Order.Status);
            Assert.Equal(ApiErrorCode.OrderIssueAlreadyOpen, conflicting.Code);
            Assert.Equal(ApiErrorCode.OrderIssueBlocksRelease, confirm.Code);
        }

        [PostgreSqlFact]
        public async Task ExpireInspectionAsync_WhenDeadlineReached_CompletesOnlyWithoutIssue()
        {
            await using Fixture fixture = await Fixture.CreateAsync("inspection", expired: true);
            InspectionExpiryService expiry = new InspectionExpiryService(fixture.Database, fixture.Clock);

            bool completed = await expiry.ExpireInspectionAsync(fixture.OrderId, CancellationToken.None);
            bool retry = await expiry.ExpireInspectionAsync(fixture.OrderId, CancellationToken.None);
            Order saved = await fixture.Database.Orders.AsNoTracking().SingleAsync(item => item.Id == fixture.OrderId);

            Assert.True(completed);
            Assert.False(retry);
            Assert.Equal("completed", saved.Status);
            Assert.NotNull(saved.ReleaseEligibleAt);
            Assert.Null(saved.BuyerConfirmedAt);
        }

        [PostgreSqlFact]
        public async Task ApplyVerifiedDeliveryAsync_WhenSourceVerifiesShipment_SetsDeliveredAtOnlyOnce()
        {
            await using Fixture fixture = await Fixture.CreateTemporaryAsync("shipped");
            DateTimeOffset now = fixture.Clock.GetUtcNow();
            VerifiedSource source = new VerifiedSource
            {
                Evidence = new VerifiedDeliveryEvidence("test", "12345", now.AddMinutes(-3))
            };
            TrustedDeliveryService service = new TrustedDeliveryService(fixture.Database, source, fixture.Clock);

            bool applied = await service.ApplyVerifiedDeliveryAsync(fixture.OrderId, CancellationToken.None);
            source.Evidence = new VerifiedDeliveryEvidence("test", "12345", now);
            bool retry = await service.ApplyVerifiedDeliveryAsync(fixture.OrderId, CancellationToken.None);
            Order saved = await fixture.Database.Orders.AsNoTracking()
                .SingleAsync(item => item.Id == fixture.OrderId);
            OrderShipment delivered = await fixture.Database.OrderShipments.AsNoTracking()
                .SingleAsync(item => item.OrderId == fixture.OrderId);

            Assert.True(applied);
            Assert.False(retry);
            Assert.Equal("inspection", saved.Status);
            Assert.Equal(now.AddMinutes(-3).ToUnixTimeMilliseconds(),
                delivered.DeliveredAt!.Value.ToUnixTimeMilliseconds());
        }

        [PostgreSqlFact]
        public async Task ApplyVerifiedDeliveryAsync_WhenEvidenceDoesNotMatch_DoesNotStartInspection()
        {
            await using Fixture fixture = await Fixture.CreateTemporaryAsync("shipped");
            TrustedDeliveryService service = new TrustedDeliveryService(
                fixture.Database, new VerifiedSource
                {
                    Evidence = new VerifiedDeliveryEvidence(
                        "test", "wrong-tracking", fixture.Clock.GetUtcNow())
                }, fixture.Clock);

            bool applied = await service.ApplyVerifiedDeliveryAsync(fixture.OrderId, CancellationToken.None);

            Assert.False(applied);
            Assert.Null((await fixture.Database.OrderShipments.AsNoTracking()
                .SingleAsync(item => item.OrderId == fixture.OrderId)).DeliveredAt);
        }

        [PostgreSqlFact]
        public async Task ApplyVerifiedDeliveryAsync_LooksUpOutsideOrderTransaction()
        {
            await using Fixture fixture = await Fixture.CreateTemporaryAsync("shipped");
            VerifiedSource source = new VerifiedSource
            {
                Evidence = new VerifiedDeliveryEvidence(
                    "test", "12345", fixture.Clock.GetUtcNow().AddMinutes(-1)),
                OnLookupAsync = () =>
                {
                    Assert.Null(fixture.Database.Database.CurrentTransaction);
                    return Task.CompletedTask;
                }
            };
            TrustedDeliveryService service = new TrustedDeliveryService(
                fixture.Database, source, fixture.Clock);

            bool applied = await service.ApplyVerifiedDeliveryAsync(
                fixture.OrderId, CancellationToken.None);

            Assert.True(applied);
            Assert.Equal(1, source.Lookups);
        }

        [PostgreSqlFact]
        public async Task ApplyVerifiedDeliveryAsync_WhenTrackingChangesDuringLookup_DoesNotApplyStaleEvidence()
        {
            await using Fixture fixture = await Fixture.CreateTemporaryAsync("shipped");
            OrderShipment tracked = await fixture.Database.OrderShipments
                .SingleAsync(item => item.OrderId == fixture.OrderId);
            Assert.Equal("12345", tracked.TrackingNumber);
            VerifiedSource source = new VerifiedSource
            {
                Evidence = new VerifiedDeliveryEvidence(
                    "test", "12345", fixture.Clock.GetUtcNow().AddMinutes(-1)),
                OnLookupAsync = async () =>
                {
                    Assert.Null(fixture.Database.Database.CurrentTransaction);
                    await fixture.Database.OrderShipments
                        .Where(item => item.OrderId == fixture.OrderId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(
                            item => item.TrackingNumber, "changed"));
                }
            };
            TrustedDeliveryService service = new TrustedDeliveryService(
                fixture.Database, source, fixture.Clock);

            bool applied = await service.ApplyVerifiedDeliveryAsync(
                fixture.OrderId, CancellationToken.None);

            Assert.False(applied);
            OrderShipment shipment = await fixture.Database.OrderShipments.AsNoTracking()
                .SingleAsync(item => item.OrderId == fixture.OrderId);
            Assert.Null(shipment.DeliveredAt);
            Assert.Equal("shipped", (await fixture.Database.Orders.AsNoTracking()
                .SingleAsync(item => item.Id == fixture.OrderId)).Status);
        }

        private sealed class Fixture : IAsyncDisposable
        {
            public Guid SellerId { get; } = Guid.NewGuid();
            public Guid BuyerId { get; } = Guid.NewGuid();
            public Guid ProductId { get; } = Guid.NewGuid();
            public Guid OrderId { get; } = Guid.NewGuid();
            public SureDbContext Database { get; }
            private readonly NpgsqlConnection? _temporaryConnection;
            private IDbContextTransaction? _transaction;
            public TimeProvider Clock { get; } = TimeProvider.System;

            private Fixture(SureDbContext database, NpgsqlConnection? temporaryConnection = null)
            {
                Database = database;
                _temporaryConnection = temporaryConnection;
            }

            public static async Task<Fixture> CreateAsync(string status, bool expired = false)
            {
                string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!;
                SureDbContext database = new SureDbContext(
                    new DbContextOptionsBuilder<SureDbContext>().UseNpgsql(connection).Options);
                Fixture fixture = new Fixture(database);
                fixture._transaction = await database.Database.BeginTransactionAsync();
                await SeedAsync(fixture, status, expired);
                return fixture;
            }

            public static async Task<Fixture> CreateTemporaryAsync(string status)
            {
                NpgsqlConnection connection = new NpgsqlConnection(
                    Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!);
                await connection.OpenAsync();
                await using (NpgsqlCommand tables = new NpgsqlCommand(
                    """
                    CREATE TEMP TABLE users (LIKE public.users INCLUDING ALL);
                    CREATE TEMP TABLE products (LIKE public.products INCLUDING ALL);
                    CREATE TEMP TABLE orders (LIKE public.orders INCLUDING ALL);
                    CREATE TEMP TABLE order_agreements (LIKE public.order_agreements INCLUDING ALL);
                    CREATE TEMP TABLE order_shipments (LIKE public.order_shipments INCLUDING ALL);
                    CREATE TEMP TABLE order_issues (LIKE public.order_issues INCLUDING ALL);
                    CREATE TEMP TABLE payments (LIKE public.payments INCLUDING ALL);
                    CREATE TEMP TABLE payouts (LIKE public.payouts INCLUDING ALL);
                    """, connection))
                {
                    await tables.ExecuteNonQueryAsync();
                }

                SureDbContext database = new SureDbContext(
                    new DbContextOptionsBuilder<SureDbContext>().UseNpgsql(connection).Options);
                Fixture fixture = new Fixture(database, connection);
                await SeedAsync(fixture, status, false);
                return fixture;
            }

            private static async Task SeedAsync(Fixture fixture, string status, bool expired)
            {
                SureDbContext database = fixture.Database;
                DateTimeOffset now = fixture.Clock.GetUtcNow();
                DateTimeOffset deliveredAt = expired ? now.AddHours(-25) : now.AddMinutes(-1);
                database.Users.Add(CreateUser(fixture.SellerId, now));
                database.Users.Add(CreateUser(fixture.BuyerId, now));
                database.Products.Add(new Product
                {
                    Id = fixture.ProductId,
                    SellerId = fixture.SellerId,
                    ShareToken = Guid.NewGuid().ToString("N"),
                    Status = "sold",
                    Currency = "THB",
                    InspectionHours = 24,
                    Revision = 1,
                    Title = "Test product",
                    Description = "Test description",
                    Condition = "good",
                    HasDefects = false,
                    ItemPriceMinor = 1000,
                    ShippingFeeMinor = 0,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                database.Orders.Add(new Order
                {
                    Id = fixture.OrderId,
                    ProductId = fixture.ProductId,
                    BuyerId = fixture.BuyerId,
                    OrderNumber = fixture.OrderId.ToString("N"),
                    Status = status,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                database.OrderAgreements.Add(new OrderAgreement
                {
                    OrderId = fixture.OrderId,
                    ProductRevision = 1,
                    ProductSnapshot = "{}",
                    Currency = "THB",
                    ItemPriceMinor = 1000,
                    InspectionHours = 24,
                    TermsVersion = "v1",
                    AgreedAt = now
                });
                database.OrderShipments.Add(new OrderShipment
                {
                    OrderId = fixture.OrderId,
                    RecipientName = "Test",
                    RecipientPhoneE164 = "+66812345678",
                    RecipientAddress = "A test recipient address",
                    Carrier = status is "inspection" or "shipped" ? "test" : null,
                    TrackingNumber = status is "inspection" or "shipped" ? "12345" : null,
                    ShippedAt = status is "inspection" or "shipped"
                        ? deliveredAt.AddDays(-1) : null,
                    DeliveredAt = status == "inspection" ? deliveredAt : null,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                database.Payments.Add(new Payment
                {
                    Id = Guid.NewGuid(),
                    OrderId = fixture.OrderId,
                    Provider = "test",
                    IdempotencyKey = Guid.NewGuid().ToString(),
                    Method = "card",
                    Currency = "THB",
                    AmountMinor = 1000,
                    Status = "succeeded",
                    PaidAt = now,
                    AppliedAt = now,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                await database.SaveChangesAsync();
                database.ChangeTracker.Clear();
            }

            public FulfillmentService CreateService(bool includeCarrier = true)
            {
                Dictionary<string, string?> carriers = new Dictionary<string, string?>();
                if (includeCarrier)
                {
                    carriers["Sure:Carriers:0:Code"] = "test";
                }

                IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(carriers).Build();
                return new FulfillmentService(Database, new StubOrderReader(Database), config, Clock);
            }

            public async ValueTask DisposeAsync()
            {
                if (_transaction != null)
                {
                    await _transaction.RollbackAsync();
                    await _transaction.DisposeAsync();
                }

                if (_temporaryConnection != null)
                {
                    await Database.Database.ExecuteSqlRawAsync(
                        """
                        DROP TABLE IF EXISTS pg_temp.payouts, pg_temp.payments, pg_temp.order_issues,
                            pg_temp.order_shipments, pg_temp.order_agreements, pg_temp.orders,
                            pg_temp.products, pg_temp.users
                        """);
                }

                await Database.DisposeAsync();
                if (_temporaryConnection != null)
                {
                    await _temporaryConnection.DisposeAsync();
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
        }

        private sealed class StubOrderReader : IOrderService
        {
            private readonly SureDbContext _db;

            public StubOrderReader(SureDbContext db)
            {
                _db = db;
            }

            public async Task<OrderResponse> GetByIdAsync(
                Guid memberId, Guid orderId, CancellationToken cancellationToken)
            {
                Order order = await _db.Orders.AsNoTracking()
                    .SingleAsync(item => item.Id == orderId, cancellationToken);
                OrderShipment shipment = await _db.OrderShipments.AsNoTracking()
                    .SingleAsync(item => item.OrderId == orderId, cancellationToken);
                return new OrderResponse
                {
                    Id = order.Id,
                    OrderNumber = order.OrderNumber,
                    ProductId = order.ProductId,
                    ViewerRole = "buyer",
                    Status = order.Status,
                    CreatedAt = order.CreatedAt,
                    UpdatedAt = order.UpdatedAt,
                    BuyerConfirmedAt = order.BuyerConfirmedAt,
                    ReleaseEligibleAt = order.ReleaseEligibleAt,
                    Agreement = new OrderAgreementResponse
                    {
                        ProductRevision = 1,
                        InspectionHours = 24,
                        TermsVersion = "v1",
                        TermsUrl = "https://terms.example/v1",
                        AgreedAt = order.CreatedAt,
                        Amounts = new Sure.Api.Features.Deals.QuoteAmounts(1000, 0, 0, 0, 1000, 1000),
                        Product = new ProductSnapshotResponse
                        {
                            Title = "Test",
                            Description = "Test",
                            Condition = "good",
                            HasDefects = false,
                            Photos = Array.Empty<Sure.Api.Features.Products.PhotoResponse>(),
                            Seller = new Sure.Api.Features.Products.PublicSellerResponse
                            {
                                DisplayName = "Test",
                                VerificationStatus = "verified"
                            }
                        }
                    },
                    Shipment = new OrderShipmentResponse
                    {
                        Carrier = shipment.Carrier,
                        TrackingNumber = shipment.TrackingNumber,
                        ShippedAt = shipment.ShippedAt,
                        DeliveredAt = shipment.DeliveredAt
                    },
                    RefundPending = false,
                    AllowedActions = Array.Empty<string>()
                };
            }

            public Task<OrderListResponse> ListAsync(Guid memberId, string role, string? status,
                int? limit, string? cursor, CancellationToken cancellationToken)
            {
                throw new NotSupportedException();
            }

            public Task<CreateOrderResult> CreateAsync(
                Guid memberId, CreateOrderRequest request, CancellationToken cancellationToken)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class VerifiedSource : IVerifiedDeliverySource
        {
            public VerifiedDeliveryEvidence? Evidence { get; set; }
            public Func<Task>? OnLookupAsync { get; set; }
            public int Lookups { get; private set; }

            public async Task<VerifiedDeliveryEvidence?> LookupAsync(
                string carrier, string trackingNumber, CancellationToken cancellationToken)
            {
                Lookups++;
                if (OnLookupAsync != null)
                {
                    await OnLookupAsync();
                }

                return Evidence;
            }
        }
    }
}
