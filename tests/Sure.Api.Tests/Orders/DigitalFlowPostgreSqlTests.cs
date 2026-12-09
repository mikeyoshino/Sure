using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Fulfillment;
using Sure.Api.Features.Members;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Orders
{
    public sealed class DigitalFlowPostgreSqlTests
    {
        [PostgreSqlFact]
        public async Task DigitalDraftCheckoutReveal_UsesImmutableOrderCopyAndSetOnceInspection()
        {
            NpgsqlConnectionStringBuilder settings = new NpgsqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("ConnectionStrings__Sure"));
            await using NpgsqlConnection admin = new NpgsqlConnection(settings.ConnectionString);
            await admin.OpenAsync();
            string database = "sure_digital_flow_" + Guid.NewGuid().ToString("N");
            await using (NpgsqlCommand create = new NpgsqlCommand($"CREATE DATABASE {database}", admin))
            {
                await create.ExecuteNonQueryAsync();
            }
            settings.Database = database;
            settings.Pooling = false;
            try
            {
                await AssertFlowAsync(settings.ConnectionString);
            }
            finally
            {
                await using NpgsqlCommand drop = new NpgsqlCommand(
                    $"DROP DATABASE {database} WITH (FORCE)", admin);
                await drop.ExecuteNonQueryAsync();
            }
        }

        private static async Task AssertFlowAsync(string connection)
        {
            DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                .UseNpgsql(connection, database =>
                    database.MigrationsHistoryTable("__EFMigrationsHistory", "public")).Options;
            await using SureDbContext db = new SureDbContext(options);
            await db.Database.MigrateAsync();
            IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:Capabilities:DigitalTradingEnabled"] = "true",
                    ["Sure:Digital:PolicyApproved"] = "true",
                    ["Sure:Digital:PaymentApproved"] = "true",
                    ["Sure:PublicBaseUrl"] = "https://example.org",
                    ["Sure:QuoteSigningKey"] = Convert.ToBase64String(new byte[32]),
                    ["Sure:PaymentMethods:0"] = "card",
                    ["Sure:ReservationMinutes"] = "60",
                    ["Sure:Policies:DealTerms:Version"] = "v1",
                    ["Sure:Policies:DealTerms:Url"] = "https://example.org/deals/v1"
                }).Build();
            TestKeys keys = new TestKeys();
            TestMoney money = new TestMoney();
            DigitalTradingGate gate = new DigitalTradingGate(config, keys, money);
            DigitalPayloadProtector crypto = new DigitalPayloadProtector(keys);
            SellerReadinessEvaluator readiness = new SellerReadinessEvaluator();
            QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();
            IProductPhotoReader photos = new UnavailableProductPhotoReader();
            IProductPhotoStorage storage = new UnavailableProductPhotoReader();
            Guid sellerId = Guid.NewGuid();
            Guid buyerId = Guid.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            db.Users.AddRange(CreateMember(sellerId, "verified", "+66812345670", now),
                CreateMember(buyerId, "not_started", "+66812345671", now));
            db.SellerBankAccounts.Add(new SellerBankAccount
            {
                Id = Guid.NewGuid(), UserId = sellerId, BankCode = "test",
                AccountHolderName = "Seller", AccountReference = "account-test",
                AccountLast4 = "0001", VerificationStatus = "verified",
                VerifiedAt = now, IsActive = true, CreatedAt = now, UpdatedAt = now
            });
            await db.SaveChangesAsync();
            ProductService products = new ProductService(db, config, TimeProvider.System,
                calculator, readiness, photos, storage, gate, crypto);
            ProductResponse draft = await products.CreateDigitalAsync(sellerId, CancellationToken.None);
            Assert.Equal(ApiErrorCode.DigitalProductPhotosNotAllowed,
                (await Assert.ThrowsAsync<BusinessException>(async () =>
                    await products.UploadPhotoAsync(sellerId, draft.Id, draft.Revision,
                        [1], "image/png", null, false, CancellationToken.None))).Code);
            ProductResponse updated = await products.UpdateAsync(sellerId, draft.Id,
                new ProductUpdateRequest
                {
                    ExpectedRevision = draft.Revision, ProductType = "digital",
                    DigitalDetails = new DigitalDetailsRequest { DigitalCategory = "digital_code" },
                    Title = "Digital code", Description = "A description for buyer",
                    Condition = null, HasDefects = false, DefectPhotoIds = [],
                    ItemPriceMinor = 10000, ShippingFeeMinor = 0
                }, CancellationToken.None);
            DigitalDeliveryDraftRequest content = new DigitalDeliveryDraftRequest
            {
                ExpectedRevision = updated.Revision, Content = " CONFIDENTIAL TEST \n"
            };
            DigitalDeliveryDraftMutationResponse saved = await products.SaveDigitalDeliveryAsync(
                sellerId, draft.Id, content, CancellationToken.None);
            Assert.Equal(1, saved.DigitalDeliveryDraft.PayloadVersion);
            Assert.Equal(ApiErrorCode.ProductRevisionConflict,
                (await Assert.ThrowsAsync<BusinessException>(async () =>
                    await products.SaveDigitalDeliveryAsync(sellerId, draft.Id, content,
                        CancellationToken.None))).Code);
            await products.PublishAsync(sellerId, draft.Id, saved.Revision, CancellationToken.None);
            Product product = await db.Products.AsNoTracking().SingleAsync(item => item.Id == draft.Id);
            DealService deals = new DealService(db, products, config, calculator, TimeProvider.System, gate);
            DealResponse deal = await deals.GetPublicAsync(product.ShareToken!, CancellationToken.None);
            Assert.DoesNotContain("CONFIDENTIAL", System.Text.Json.JsonSerializer.Serialize(deal));
            Assert.Empty(deal.Product.Photos);
            await using (SureDbContext racingDb = new SureDbContext(options))
            {
                TaskCompletionSource paused = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                TaskCompletionSource resumed = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                keys.BeforeWrapAsync = async token =>
                {
                    keys.BeforeWrapAsync = null;
                    paused.TrySetResult();
                    await resumed.Task.WaitAsync(token);
                };
                OrderService racingOrders = new OrderService(racingDb, config, TimeProvider.System,
                    readiness, photos, new QuoteValidationService(config, TimeProvider.System),
                    gate, crypto);
                Task<CreateOrderResult> racingCheckout = racingOrders.CreateAsync(buyerId,
                    new CreateOrderRequest { QuoteToken = deal.Quote!.Token, AgreementAccepted = true },
                    CancellationToken.None);
                try
                {
                    await paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    await using SureDbContext replacementDb = new SureDbContext(options);
                    ProductService replacement = new ProductService(replacementDb, config,
                        TimeProvider.System, calculator, readiness, photos, storage, gate, crypto);
                    DigitalDeliveryDraftMutationResponse changed =
                        await replacement.SaveDigitalDeliveryAsync(sellerId, draft.Id,
                            new DigitalDeliveryDraftRequest
                            {
                                ExpectedRevision = saved.Revision,
                                Content = "REPLACEMENT TEST"
                            }, CancellationToken.None);
                    Assert.Equal(2, changed.DigitalDeliveryDraft.PayloadVersion);
                }
                finally
                {
                    resumed.TrySetResult();
                }
                Assert.Equal(ApiErrorCode.ProductRevisionConflict,
                    (await Assert.ThrowsAsync<BusinessException>(async () =>
                        await racingCheckout)).Code);
                Assert.False(await db.Orders.AsNoTracking().AnyAsync(
                    item => item.ProductId == draft.Id));
                deal = await deals.GetPublicAsync(product.ShareToken!, CancellationToken.None);
            }
            db.ChangeTracker.Clear();
            OrderService orders = new OrderService(db, config, TimeProvider.System, readiness,
                photos, new QuoteValidationService(config, TimeProvider.System), gate, crypto);
            CreateOrderResult created = await orders.CreateAsync(buyerId, new CreateOrderRequest
            {
                QuoteToken = deal.Quote!.Token, AgreementAccepted = true
            }, CancellationToken.None);
            Assert.True(created.Created);
            Assert.Null(created.Order.Shipment);
            DigitalFulfillment fulfillment = await db.DigitalFulfillments.SingleAsync(
                item => item.OrderId == created.Order.Id);
            DigitalDeliveryPayload orderPayload = await db.DigitalDeliveryPayloads.AsNoTracking()
                .SingleAsync(item => item.Id == fulfillment.PayloadId);
            Assert.Equal(created.Order.Id, orderPayload.OrderId);
            Assert.NotEqual(product.DigitalPayloadId, orderPayload.Id);
            Assert.NotEqual((await db.DigitalDeliveryPayloads.AsNoTracking().SingleAsync(
                item => item.Id == product.DigitalPayloadId)).Nonce, orderPayload.Nonce);
            Assert.Equal(ApiErrorCode.DigitalDeliveryNotReady,
                (await Assert.ThrowsAsync<BusinessException>(async () =>
                    await new DigitalDeliveryService(db, gate, crypto, config, TimeProvider.System, money)
                        .RevealAsync(buyerId, created.Order.Id, Guid.NewGuid(), now,
                            CancellationToken.None))).Code);

            Order order = await db.Orders.SingleAsync(item => item.Id == created.Order.Id);
            order.Status = "awaiting_shipment";
            Product sold = await db.Products.SingleAsync(item => item.Id == draft.Id);
            sold.Status = "sold";
            Payment payment = new Payment
            {
                Id = Guid.NewGuid(), OrderId = order.Id, Provider = "stripe",
                ProviderPaymentId = "cs_test", IdempotencyKey = Guid.NewGuid().ToString("D"),
                Method = "card", Currency = "THB",
                AmountMinor = deal.Amounts.BuyerTotalMinor, Status = "succeeded",
                PaidAt = now, AppliedAt = now, CreatedAt = now, UpdatedAt = now
            };
            db.Payments.Add(payment);
            fulfillment.ReadyAt = now;
            await db.SaveChangesAsync();
            money.Value = new SettlementMoneySnapshot(true, false, false,
                payment.Id, payment.AmountMinor, 0, "THB", false);
            DigitalReadyProjection ready = new DigitalReadyProjection(
                db, gate, TimeProvider.System, money);
            Assert.Equal([order.Id], await ready.GetReadyOrderIdsAsync(
                buyerId, CancellationToken.None));
            MemberReadService members = new MemberReadService(db, readiness,
                new DashboardSnapshotReader(photos), ready);
            Assert.Equal(1, (await members.GetBuyerDashboardAsync(
                buyerId, CancellationToken.None)).DigitalReadyCount);
            OrderService lists = new OrderService(db, config, TimeProvider.System, readiness,
                photos, new QuoteValidationService(config, TimeProvider.System),
                gate, crypto, ready, money);
            money.Value = money.Value with { HasHoldOrUnknownOutcome = true };
            Assert.Equal("unavailable", (await lists.GetByIdAsync(
                buyerId, order.Id, CancellationToken.None)).DigitalDelivery!.Status);
            Assert.Equal("unavailable", (await lists.ListFilteredAsync(
                sellerId, "seller", null, "digital", null, 20, null,
                CancellationToken.None)).Items[0].DigitalDelivery!.Status);
            money.Value = money.Value with { HasHoldOrUnknownOutcome = false };
            Assert.Single((await lists.ListFilteredAsync(buyerId, "buyer", null,
                "digital", "ready", 20, null, CancellationToken.None)).Items);
            Assert.True((await lists.GetByIdWithAuthenticationAsync(
                buyerId, order.Id, now, CancellationToken.None)).DigitalDelivery!.CanReveal);
            Assert.False((await lists.GetByIdWithAuthenticationAsync(
                buyerId, order.Id, now.AddMinutes(-20), CancellationToken.None))
                .DigitalDelivery!.CanReveal);
            Assert.True((await lists.GetByIdWithAuthenticationAsync(
                buyerId, order.Id, now.AddMinutes(-20), CancellationToken.None))
                .DigitalDelivery!.ReauthenticationRequired);
            Assert.False((await lists.GetByIdWithAuthenticationAsync(
                sellerId, order.Id, now, CancellationToken.None)).DigitalDelivery!.CanReveal);
            await using SureDbContext reader = new SureDbContext(options);
            DigitalDeliveryService reveals = new DigitalDeliveryService(
                reader, gate, crypto, config, TimeProvider.System, money);
            await using SureDbContext concurrentReader = new SureDbContext(options);
            DigitalDeliveryService concurrentReveals = new DigitalDeliveryService(
                concurrentReader, gate, crypto, config, TimeProvider.System, money);
            Guid key = Guid.NewGuid();
            DigitalDeliveryRevealResponse[] concurrent = await Task.WhenAll(
                reveals.RevealAsync(buyerId, order.Id, key, now, CancellationToken.None),
                concurrentReveals.RevealAsync(buyerId, order.Id, Guid.NewGuid(), now,
                    CancellationToken.None));
            DigitalDeliveryRevealResponse first = concurrent[0];
            Assert.Equal(first.FirstRevealedAt, concurrent[1].FirstRevealedAt);
            Assert.Empty(await ready.GetReadyOrderIdsAsync(buyerId, CancellationToken.None));
            Assert.Equal("REPLACEMENT TEST", first.Content);
            Assert.Equal(" CONFIDENTIAL TEST \n", await crypto.DecryptAsync(
                await db.DigitalDeliveryPayloads.AsNoTracking().SingleAsync(
                    item => item.Id == product.DigitalPayloadId), CancellationToken.None));
            DigitalDeliveryRevealResponse retry = await reveals.RevealAsync(
                buyerId, order.Id, key, now, CancellationToken.None);
            Assert.Equal(first.FirstRevealedAt, retry.FirstRevealedAt);
            Assert.Equal(ApiErrorCode.AccessDenied,
                (await Assert.ThrowsAsync<BusinessException>(async () =>
                    await reveals.RevealAsync(sellerId, order.Id, key, now,
                        CancellationToken.None))).Code);
            OrderService readerOrders = new OrderService(reader, config, TimeProvider.System,
                readiness, photos, new QuoteValidationService(config, TimeProvider.System), gate, crypto);
            FulfillmentService inspections = new FulfillmentService(
                reader, readerOrders, config, TimeProvider.System, gate, money);
            money.Value = money.Value with { HasHoldOrUnknownOutcome = true };
            InspectionExpiryService expiry = new InspectionExpiryService(
                reader, new FixedClock(first.FirstRevealedAt.AddHours(25)), gate, money);
            Assert.False(await expiry.ExpireInspectionAsync(order.Id, CancellationToken.None));
            Assert.Equal(ApiErrorCode.OrderStateConflict,
                (await Assert.ThrowsAsync<BusinessException>(async () =>
                    await inspections.ConfirmReceiptAsync(buyerId, order.Id,
                        new ConfirmReceiptRequest { Accepted = true },
                        CancellationToken.None))).Code);
            money.Value = money.Value with { HasHoldOrUnknownOutcome = false };
            OrderResponse confirmed = await inspections.ConfirmReceiptAsync(
                buyerId, order.Id, new ConfirmReceiptRequest { Accepted = true },
                CancellationToken.None);
            Assert.Equal("completed", confirmed.Status);
            Assert.Equal(first.InspectionDeadlineAt, confirmed.InspectionDeadlineAt);
        }

        private static User CreateMember(Guid id, string sellerStatus,
            string phone, DateTimeOffset now)
        {
            return new User
            {
                Id = id, AuthSubject = id.ToString("D"), PhoneE164 = phone,
                PhoneVerifiedAt = now, DisplayName = "Test member",
                AccountStatus = "active", SellerStatus = sellerStatus,
                TermsVersion = "v1", TermsAcceptedAt = now,
                PrivacyNoticeVersion = "v1", PrivacyNoticeShownAt = now,
                CreatedAt = now, UpdatedAt = now
            };
        }

        private sealed class TestKeys : IDigitalKeyWrapper
        {
            private readonly byte[] _mask = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            public bool IsAvailable { get { return true; } }
            public Func<CancellationToken, Task>? BeforeWrapAsync { get; set; }

            public async Task<(string KeyVersion, byte[] WrappedDek)> WrapAsync(
                byte[] dek, CancellationToken cancellationToken)
            {
                if (BeforeWrapAsync != null)
                {
                    await BeforeWrapAsync(cancellationToken);
                }
                byte[] wrapped = new byte[32];
                for (int i = 0; i < wrapped.Length; i++)
                {
                    wrapped[i] = (byte)(dek[i] ^ _mask[i]);
                }
                return ("test-only", wrapped);
            }

            public Task<byte[]> UnwrapAsync(string keyVersion, byte[] wrappedDek,
                CancellationToken cancellationToken)
            {
                if (keyVersion != "test-only" || wrappedDek.Length != 32)
                {
                    throw new InvalidOperationException();
                }
                byte[] dek = new byte[32];
                for (int i = 0; i < dek.Length; i++)
                {
                    dek[i] = (byte)(wrappedDek[i] ^ _mask[i]);
                }
                return Task.FromResult(dek);
            }
        }

        private sealed class TestMoney : ISettlementMoneyInspector
        {
            public bool SupportsDurablePayoutHold { get { return true; } }
            public bool SupportsFinalPaymentSessionClosure { get { return true; } }
            public SettlementMoneySnapshot Value { get; set; } =
                new SettlementMoneySnapshot(false, true, true, null, 0, 0, "THB", false);

            public Task<SettlementMoneySnapshot> InspectAsync(
                Guid orderId, CancellationToken cancellationToken)
            {
                return Task.FromResult(Value);
            }
        }

        private sealed class FixedClock : TimeProvider
        {
            private readonly DateTimeOffset _now;

            public FixedClock(DateTimeOffset now)
            {
                _now = now;
            }

            public override DateTimeOffset GetUtcNow()
            {
                return _now;
            }
        }
    }
}
