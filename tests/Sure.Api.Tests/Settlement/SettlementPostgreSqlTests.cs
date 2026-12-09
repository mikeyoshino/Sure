using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Features.Fulfillment;
using Sure.Api.Features.Settlement;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Settlement
{
    public sealed class SettlementPostgreSqlTests
    {
        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WhenTwoWorkersRace_CreatesOnlyOnePendingPayout()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext firstDb = new SureDbContext(fixture.Options);
            using SureDbContext secondDb = new SureDbContext(fixture.Options);
            BlockingMoneyInspector inspector = new BlockingMoneyInspector(
                fixture.PaymentId, 10700, firstDb, secondDb);
            SettlementOperations first = new SettlementOperations(firstDb, TimeProvider.System,
                inspector,
                new ConfiguredPayoutProvider(), null);
            SettlementOperations second = new SettlementOperations(secondDb, TimeProvider.System,
                inspector,
                new ConfiguredPayoutProvider(), null);

            Task<Payout?> firstTask = first.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None);
            await inspector.Entered.WaitAsync(TimeSpan.FromSeconds(15));
            Task<Payout?> secondTask = second.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None);
            try
            {
                await inspector.SecondEntered.WaitAsync(TimeSpan.FromSeconds(15));
                Assert.False(secondTask.IsCompleted);
                Assert.Equal(2, inspector.Calls);
            }
            finally
            {
                inspector.Release();
            }

            Payout?[] results = await Task.WhenAll(firstTask, secondTask);

            using SureDbContext check = new SureDbContext(fixture.Options);
            Assert.Single(results, result => result != null);
            Assert.Equal(2, inspector.Calls);
            Assert.Equal("pending", (await check.Payouts.SingleAsync(
                payout => payout.OrderId == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WhenIssueOpened_DoesNotInsert()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.OrderIssues.Add(new OrderIssue
            {
                OrderId = fixture.OrderId,
                Description = "Buyer reported issue",
                OpenedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700),
                new ConfiguredPayoutProvider(), null);

            Payout? result = await service.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None);

            Assert.Null(result);
            Assert.False(await database.Payouts.AnyAsync(
                payout => payout.OrderId == fixture.OrderId));
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WhenDeliveryUnverified_DoesNotInsert()
        {
            Fixture fixture = await Fixture.CreateAsync(verifiedDelivery: false);
            using SureDbContext database = new SureDbContext(fixture.Options);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700),
                new ConfiguredPayoutProvider());

            Assert.Null(await service.PreparePayoutAsync(fixture.OrderId, CancellationToken.None));
            Assert.False(await database.Payouts.AnyAsync(
                payout => payout.OrderId == fixture.OrderId));
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WhenTrackedOrderWasCancelledElsewhere_DoesNotInsert()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            Order tracked = await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId);
            using (var other = new SureDbContext(fixture.Options))
            {
                Order changed = await other.Orders.SingleAsync(
                    order => order.Id == fixture.OrderId);
                changed.Status = "cancelled";
                changed.UpdatedAt = DateTimeOffset.UtcNow;
                await other.SaveChangesAsync();
            }

            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700, database),
                new ConfiguredPayoutProvider(database));
            Assert.Null(await service.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None));
            Assert.False(await database.Payouts.AnyAsync(
                payout => payout.OrderId == fixture.OrderId));
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WithoutProviderOrInspector_DoesNotInsert()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                null, null, null);

            Assert.Null(await service.PreparePayoutAsync(fixture.OrderId, CancellationToken.None));
            Assert.False(await database.Payouts.AnyAsync(
                payout => payout.OrderId == fixture.OrderId));
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WithoutDurableMoneyHold_DoesNotInspectOrInsert()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new UnsupportedMoneyInspector(), new ConfiguredPayoutProvider());

            Assert.Null(await service.PreparePayoutAsync(fixture.OrderId, CancellationToken.None));
            Assert.False(await database.Payouts.AnyAsync(
                payout => payout.OrderId == fixture.OrderId));
        }

        [PostgreSqlFact]
        public async Task ExpireReservationAsync_WithoutAuthoritativeProvider_DoesNotReleaseProduct()
        {
            Fixture fixture = await Fixture.CreateAsync("awaiting_payment");
            using SureDbContext database = new SureDbContext(fixture.Options);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                null, null, null);

            Assert.False(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            Assert.Equal("reserved", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
        }

        [PostgreSqlFact]
        public async Task ExpireReservationAsync_WithoutFinalSessionClosure_DoesNotInspectOrRelease()
        {
            Fixture fixture = await Fixture.CreateAsync("awaiting_payment");
            using SureDbContext database = new SureDbContext(fixture.Options);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new UnsupportedMoneyInspector());

            Assert.False(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            Assert.Equal("reserved", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
        }

        [PostgreSqlFact]
        public async Task ExpireReservationAsync_WhenPendingSessionStillOpen_HoldsReservation()
        {
            Fixture fixture = await Fixture.CreateAsync("awaiting_payment");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.Payments.Add(PendingPayment(fixture.OrderId));
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new ConfiguredMoneyInspector(new SettlementMoneySnapshot(
                    true, false, true, null, 0, 0, "THB", false)));

            Assert.False(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            Assert.Equal("awaiting_payment", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ExpireReservationAsync_WhenSessionCreationIsInFlight_HoldsUntilAttemptTerminal()
        {
            Fixture fixture = await Fixture.CreateAsync("awaiting_payment");
            using SureDbContext database = new SureDbContext(fixture.Options);
            Payment pending = PendingPayment(fixture.OrderId);
            pending.ProviderPaymentId = null;
            database.Payments.Add(pending);
            await database.SaveChangesAsync();
            PausedReservationInspector inspector = new PausedReservationInspector(database);
            SettlementOperations service = new SettlementOperations(
                database, TimeProvider.System, inspector);

            Task<bool> expiration = service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None);
            await inspector.Entered.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(expiration.IsCompleted);
            inspector.Release();
            Assert.False(await expiration);

            database.ChangeTracker.Clear();
            Assert.Equal("awaiting_payment", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
            Assert.Equal("reserved", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
            Assert.Equal("pending", (await database.Payments.SingleAsync(
                payment => payment.Id == pending.Id)).Status);

            Payment recovered = await database.Payments.SingleAsync(
                payment => payment.Id == pending.Id);
            recovered.Status = "failed";
            recovered.UpdatedAt = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync();

            Assert.True(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            database.ChangeTracker.Clear();
            Assert.Equal("cancelled", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
            Assert.Equal("active", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
            Assert.Equal("failed", (await database.Payments.SingleAsync(
                payment => payment.Id == pending.Id)).Status);
        }

        [PostgreSqlFact]
        public async Task ExpireReservationAsync_WhenProviderConfirmsSessionClosed_ReleasesOnce()
        {
            Fixture fixture = await Fixture.CreateAsync("awaiting_payment");
            using SureDbContext database = new SureDbContext(fixture.Options);
            Payment recovered = PendingPayment(fixture.OrderId);
            recovered.Status = "failed";
            database.Payments.Add(recovered);
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new ConfiguredMoneyInspector(new SettlementMoneySnapshot(
                    true, false, false, null, 0, 0, "THB", false), database));

            Assert.True(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            Assert.False(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            database.ChangeTracker.Clear();
            Assert.Equal("cancelled", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
            Assert.Equal("active", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
            Assert.Equal("failed", (await database.Payments.SingleAsync(
                payment => payment.OrderId == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ExpireReservationAsync_WhenProviderSessionIsStillPending_HoldsDespiteClearSnapshot()
        {
            Fixture fixture = await Fixture.CreateAsync("awaiting_payment");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.Payments.Add(PendingPayment(fixture.OrderId));
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new ConfiguredMoneyInspector(new SettlementMoneySnapshot(
                    true, false, false, null, 0, 0, "THB", false), database));

            Assert.False(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            database.ChangeTracker.Clear();
            Assert.Equal("awaiting_payment", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
            Assert.Equal("reserved", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
            Assert.Equal("pending", (await database.Payments.SingleAsync(
                payment => payment.OrderId == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ExpireReservationAsync_WhenNewSessionAppearsDuringInspection_HoldsReservation()
        {
            Fixture fixture = await Fixture.CreateAsync("awaiting_payment");
            using SureDbContext database = new SureDbContext(fixture.Options);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new NewSessionDuringInspection(database, fixture.Options));

            Assert.False(await service.ExpireReservationAsync(
                fixture.OrderId, CancellationToken.None));
            database.ChangeTracker.Clear();
            Assert.Equal("awaiting_payment", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
            Assert.Equal("reserved", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
            Assert.Equal("pending", (await database.Payments.SingleAsync(
                payment => payment.OrderId == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ProcessFullRefundAsync_WithoutProvider_LeavesMoneyAndOrderUnchanged()
        {
            Fixture fixture = await Fixture.CreateAsync("issue_open");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.OrderIssues.Add(new OrderIssue
            {
                OrderId = fixture.OrderId,
                Description = "Buyer reported issue",
                OpenedAt = DateTimeOffset.UtcNow.AddDays(-1),
                Resolution = "refund_buyer",
                ResolvedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                null, null, null);

            Assert.False(await service.ProcessFullRefundAsync(
                fixture.OrderId, CancellationToken.None));
            Assert.Equal("succeeded", (await database.Payments.SingleAsync(
                payment => payment.Id == fixture.PaymentId)).Status);
            Assert.Equal("issue_open", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ProcessFullRefundAsync_AfterProviderConfirmsFullRefund_CancelsButKeepsProductSold()
        {
            Fixture fixture = await Fixture.CreateAsync("issue_open");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.OrderIssues.Add(new OrderIssue
            {
                OrderId = fixture.OrderId,
                Description = "Buyer reported issue",
                OpenedAt = DateTimeOffset.UtcNow.AddDays(-1),
                Resolution = "refund_buyer",
                ResolvedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
            ConfiguredRefundProvider provider = new ConfiguredRefundProvider(
                new SettlementRefundOutcome(true, true, fixture.PaymentId, 10700, "THB"),
                database: database);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700, database), null, provider);

            Assert.True(await service.ProcessFullRefundAsync(fixture.OrderId, CancellationToken.None));
            Assert.False(await service.ProcessFullRefundAsync(fixture.OrderId, CancellationToken.None));
            Assert.Equal("sure:full-refund:" + fixture.PaymentId.ToString("N"), provider.LastKey);
            Assert.Equal(1, provider.Submissions);
            database.ChangeTracker.Clear();
            Assert.Equal("refunded", (await database.Payments.SingleAsync(
                payment => payment.Id == fixture.PaymentId)).Status);
            Assert.Equal("cancelled", (await database.Orders.SingleAsync(
                order => order.Id == fixture.OrderId)).Status);
            Assert.Equal("sold", (await database.Products.SingleAsync(
                product => product.Id == fixture.ProductId)).Status);
        }

        [PostgreSqlFact]
        public async Task ProcessFullRefundAsync_WhenProviderAmountIsUnconfirmed_DoesNotMarkRefunded()
        {
            Fixture fixture = await Fixture.CreateAsync("issue_open");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.OrderIssues.Add(new OrderIssue
            {
                OrderId = fixture.OrderId,
                Description = "Buyer reported issue",
                OpenedAt = DateTimeOffset.UtcNow.AddDays(-1),
                Resolution = "refund_buyer",
                ResolvedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700), null,
                new ConfiguredRefundProvider(new SettlementRefundOutcome(
                    true, false, fixture.PaymentId, 100, "THB")));

            Assert.False(await service.ProcessFullRefundAsync(
                fixture.OrderId, CancellationToken.None));
            database.ChangeTracker.Clear();
            Assert.Equal("succeeded", (await database.Payments.SingleAsync(
                payment => payment.Id == fixture.PaymentId)).Status);
        }

        [PostgreSqlFact]
        public async Task ProcessFullRefundAsync_WhenAlreadyFullyRefundedOutOfBand_DoesNotSubmitAgain()
        {
            Fixture fixture = await Fixture.CreateAsync("issue_open");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.OrderIssues.Add(new OrderIssue
            {
                OrderId = fixture.OrderId,
                Description = "Buyer reported issue",
                OpenedAt = DateTimeOffset.UtcNow.AddDays(-1),
                Resolution = "refund_buyer",
                ResolvedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
            ConfiguredRefundProvider provider = new ConfiguredRefundProvider(
                new SettlementRefundOutcome(true, true, fixture.PaymentId, 10700, "THB"),
                lookupAlreadyFull: true);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new ConfiguredMoneyInspector(new SettlementMoneySnapshot(
                    true, false, false, fixture.PaymentId, 10700, 10700, "THB", true)),
                null, provider);

            Assert.True(await service.ProcessFullRefundAsync(fixture.OrderId, CancellationToken.None));
            Assert.Equal(0, provider.Submissions);
            Assert.Equal("refunded", (await database.Payments.SingleAsync(
                payment => payment.Id == fixture.PaymentId)).Status);
        }

        [PostgreSqlFact]
        public async Task ProcessFullRefundAsync_WhenPreviousPayoutDefinitelyFailed_AllowsRefund()
        {
            Fixture fixture = await Fixture.CreateAsync("issue_open");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.OrderIssues.Add(new OrderIssue
            {
                OrderId = fixture.OrderId,
                Description = "Buyer reported issue",
                OpenedAt = DateTimeOffset.UtcNow.AddDays(-1),
                Resolution = "refund_buyer",
                ResolvedAt = DateTimeOffset.UtcNow
            });
            database.Payouts.Add(FailedPayout(fixture.OrderId, fixture.BankId));
            await database.SaveChangesAsync();
            ConfiguredRefundProvider provider = new ConfiguredRefundProvider(
                new SettlementRefundOutcome(true, true, fixture.PaymentId, 10700, "THB"));
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700),
                new PreviousFailureProvider(true), provider);

            Assert.True(await service.ProcessFullRefundAsync(fixture.OrderId, CancellationToken.None));
            Assert.Equal(1, provider.Submissions);
        }

        [PostgreSqlFact]
        public async Task ProcessFullRefundAsync_WhenPriorRefundOutcomeUnknown_ReconcilesWithoutSubmitting()
        {
            Fixture fixture = await Fixture.CreateAsync("issue_open");
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.OrderIssues.Add(new OrderIssue
            {
                OrderId = fixture.OrderId,
                Description = "Buyer reported issue",
                OpenedAt = DateTimeOffset.UtcNow.AddDays(-1),
                Resolution = "refund_buyer",
                ResolvedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
            ConfiguredRefundProvider provider = new ConfiguredRefundProvider(
                new SettlementRefundOutcome(true, true, fixture.PaymentId, 10700, "THB"),
                lookupAlreadyFull: true);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new ConfiguredMoneyInspector(new SettlementMoneySnapshot(
                    true, true, false, fixture.PaymentId, 10700, 0, "THB", false)),
                null, provider);

            Assert.True(await service.ProcessFullRefundAsync(fixture.OrderId, CancellationToken.None));
            Assert.Equal(0, provider.Submissions);
        }

        [PostgreSqlFact]
        public async Task ProcessPayoutAsync_WhenProviderCannotVerifyNoTransfer_DoesNotSendMoney()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            UnconfirmedPayoutProvider provider = new UnconfirmedPayoutProvider(database);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700, database), provider, null);
            Assert.NotNull(await service.PreparePayoutAsync(fixture.OrderId, CancellationToken.None));

            Assert.False(await service.ProcessPayoutAsync(fixture.OrderId, CancellationToken.None));
            Assert.False(provider.WasSent);
            database.ChangeTracker.Clear();
            Assert.Equal("pending", (await database.Payouts.SingleAsync(
                payout => payout.OrderId == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task ProcessPayoutAsync_AfterTransferTimeout_HoldsOriginalPendingAttempt()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            TimeoutPayoutProvider provider = new TimeoutPayoutProvider(database);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700, database), provider);
            Payout? prepared = await service.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None);
            Assert.NotNull(prepared);

            await Assert.ThrowsAsync<TimeoutException>(async () =>
                await service.ProcessPayoutAsync(fixture.OrderId, CancellationToken.None));
            Assert.False(await service.ProcessPayoutAsync(
                fixture.OrderId, CancellationToken.None));
            Assert.Null(await service.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None));

            database.ChangeTracker.Clear();
            Payout saved = await database.Payouts.SingleAsync(
                payout => payout.OrderId == fixture.OrderId);
            Assert.Equal(prepared.Id, saved.Id);
            Assert.Equal(prepared.IdempotencyKey, saved.IdempotencyKey);
            Assert.Equal("pending", saved.Status);
            Assert.Equal(1, provider.Transmissions);
        }

        [PostgreSqlFact]
        public async Task ProcessPayoutAsync_WhenAnotherWorkerChangesAttempt_DoesNotOverwriteIt()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            ConcurrentTransferProvider provider = new ConcurrentTransferProvider(
                database, fixture.Options);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700, database), provider);
            Payout? prepared = await service.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None);
            Assert.NotNull(prepared);

            Assert.False(await service.ProcessPayoutAsync(
                fixture.OrderId, CancellationToken.None));

            database.ChangeTracker.Clear();
            Payout saved = await database.Payouts.SingleAsync(
                payout => payout.Id == prepared.Id);
            Assert.Equal("processing", saved.Status);
            Assert.Equal("tr_other_worker_" + prepared.Id.ToString("N"),
                saved.ProviderTransferId);
        }

        [PostgreSqlFact]
        public async Task ProcessPayoutAsync_WhenProviderChangesTransferReference_HoldsResult()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            ChangedTransferProvider provider = new ChangedTransferProvider(database);
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700, database), provider);
            Payout? prepared = await service.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None);
            Assert.NotNull(prepared);
            string originalReference = "tr_original_" + prepared.Id.ToString("N");
            prepared.ProviderTransferId = originalReference;
            await database.SaveChangesAsync();

            Assert.False(await service.ProcessPayoutAsync(fixture.OrderId, CancellationToken.None));
            database.ChangeTracker.Clear();
            Payout saved = await database.Payouts.SingleAsync(
                payout => payout.Id == prepared.Id);
            Assert.Equal("pending", saved.Status);
            Assert.Equal(originalReference, saved.ProviderTransferId);
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WhenPreviousFailureIsNotVerified_DoesNotRetry()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.Payouts.Add(FailedPayout(fixture.OrderId, fixture.BankId));
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database,
                new OffsetClock(DateTimeOffset.UtcNow.AddMinutes(6)),
                new CompleteMoneyInspector(fixture.PaymentId, 10700),
                new PreviousFailureProvider(false));

            Assert.Null(await service.PreparePayoutAsync(fixture.OrderId, CancellationToken.None));
            Assert.Single(await database.Payouts.Where(
                candidate => candidate.OrderId == fixture.OrderId).ToArrayAsync());
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WhenPreviousFailureProviderVerified_CreatesNewPending()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.Payouts.Add(FailedPayout(fixture.OrderId, fixture.BankId));
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database,
                new OffsetClock(DateTimeOffset.UtcNow.AddMinutes(6)),
                new CompleteMoneyInspector(fixture.PaymentId, 10700, database),
                new PreviousFailureProvider(true, database));

            Payout? result = await service.PreparePayoutAsync(
                fixture.OrderId, CancellationToken.None);

            Assert.NotNull(result);
            Assert.Equal("pending", result.Status);
            Assert.Equal(2, await database.Payouts.CountAsync(
                candidate => candidate.OrderId == fixture.OrderId));
        }

        [PostgreSqlFact]
        public async Task PreparePayoutAsync_WhenFailureWasRecent_DoesNotRetryImmediately()
        {
            Fixture fixture = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(fixture.Options);
            database.Payouts.Add(FailedPayout(fixture.OrderId, fixture.BankId));
            await database.SaveChangesAsync();
            SettlementOperations service = new SettlementOperations(database, TimeProvider.System,
                new CompleteMoneyInspector(fixture.PaymentId, 10700),
                new PreviousFailureProvider(true));

            Assert.Null(await service.PreparePayoutAsync(fixture.OrderId, CancellationToken.None));
        }

        [PostgreSqlFact]
        public async Task RunOnceAsync_WithoutProvider_DoesNotReleaseReservationOrCreatePayout()
        {
            Fixture awaitingPayment = await Fixture.CreateAsync("awaiting_payment");
            Fixture completed = await Fixture.CreateAsync();
            using SureDbContext database = new SureDbContext(awaitingPayment.Options);
            SettlementOperations operations = new SettlementOperations(
                database, TimeProvider.System);
            SettlementJobBatch batch = new SettlementJobBatch(
                database, operations, TimeProvider.System,
                NullLogger<SettlementJobBatch>.Instance);

            await batch.RunOnceAsync(CancellationToken.None);

            database.ChangeTracker.Clear();
            Assert.Equal("awaiting_payment", (await database.Orders.SingleAsync(
                order => order.Id == awaitingPayment.OrderId)).Status);
            Assert.Equal("reserved", (await database.Products.SingleAsync(
                product => product.Id == awaitingPayment.ProductId)).Status);
            Assert.False(await database.Payouts.AnyAsync(
                payout => payout.OrderId == completed.OrderId));
        }

        [PostgreSqlFact]
        public async Task TrustedDeliveryLookupAsync_DoesNotHoldOrderLockDuringProviderCall()
        {
            Fixture fixture = await Fixture.CreateAsync("shipped", verifiedDelivery: false);
            using SureDbContext database = new SureDbContext(fixture.Options);
            OrderLockProbeDeliverySource source = new OrderLockProbeDeliverySource(
                fixture.Options, fixture.OrderId);
            TrustedDeliveryService service = new TrustedDeliveryService(
                database, source, TimeProvider.System);

            Assert.False(await service.ApplyVerifiedDeliveryAsync(
                fixture.OrderId, CancellationToken.None));

            Assert.True(source.WasInvoked);
            database.ChangeTracker.Clear();
            OrderShipment shipment = await database.OrderShipments.SingleAsync(
                candidate => candidate.OrderId == fixture.OrderId);
            Assert.Null(shipment.DeliveredAt);
            Assert.Equal("shipped", (await database.Orders.SingleAsync(
                candidate => candidate.Id == fixture.OrderId)).Status);
        }

        [PostgreSqlFact]
        public async Task RunOnceAsync_WhenShippedWithoutCarrierSource_DoesNotStampDelivery()
        {
            Fixture fixture = await Fixture.CreateAsync("shipped", verifiedDelivery: false);
            using SureDbContext database = new SureDbContext(fixture.Options);
            SettlementOperations operations = new SettlementOperations(
                database, TimeProvider.System);
            SettlementJobBatch batch = new SettlementJobBatch(
                database, operations, TimeProvider.System,
                NullLogger<SettlementJobBatch>.Instance);

            await batch.RunOnceAsync(CancellationToken.None);

            database.ChangeTracker.Clear();
            Assert.Null((await database.OrderShipments.SingleAsync(
                candidate => candidate.OrderId == fixture.OrderId)).DeliveredAt);
            Assert.Equal("shipped", (await database.Orders.SingleAsync(
                candidate => candidate.Id == fixture.OrderId)).Status);
        }

        private sealed class OrderLockProbeDeliverySource : IVerifiedDeliverySource
        {
            private readonly DbContextOptions<SureDbContext> _options;
            private readonly Guid _orderId;
            public bool WasInvoked { get; private set; }

            public OrderLockProbeDeliverySource(
                DbContextOptions<SureDbContext> options, Guid orderId)
            {
                _options = options;
                _orderId = orderId;
            }

            public async Task<VerifiedDeliveryEvidence?> LookupAsync(
                string carrier, string trackingNumber, CancellationToken cancellationToken)
            {
                WasInvoked = true;
                using SureDbContext probe = new SureDbContext(_options);
                await using var transaction = await probe.Database.BeginTransactionAsync(
                    cancellationToken);
                Guid locked = await probe.Database.SqlQueryRaw<Guid>(
                    "SELECT id AS \"Value\" FROM orders WHERE id = {0} FOR UPDATE NOWAIT",
                    _orderId).SingleAsync(cancellationToken);
                Assert.Equal(_orderId, locked);
                await transaction.CommitAsync(cancellationToken);
                return null;
            }
        }

        private sealed class CompleteMoneyInspector : ISettlementMoneyInspector
        {
            private readonly Guid _paymentId;
            private readonly long _amount;
            private readonly SureDbContext? _database;

            public bool SupportsDurablePayoutHold { get { return true; } }
            public bool SupportsFinalPaymentSessionClosure { get { return true; } }

            public CompleteMoneyInspector(Guid paymentId, long amount, SureDbContext? database = null)
            {
                _paymentId = paymentId;
                _amount = amount;
                _database = database;
            }

            public Task<SettlementMoneySnapshot> InspectAsync(
                Guid orderId, CancellationToken cancellationToken)
            {
                if (_database != null)
                {
                    Assert.Null(_database.Database.CurrentTransaction);
                }

                return Task.FromResult(new SettlementMoneySnapshot(
                    true, false, false, _paymentId, _amount, 0, "THB", false));
            }
        }

        private sealed class UnsupportedMoneyInspector : ISettlementMoneyInspector
        {
            public bool SupportsDurablePayoutHold { get { return false; } }
            public bool SupportsFinalPaymentSessionClosure { get { return false; } }

            public Task<SettlementMoneySnapshot> InspectAsync(
                Guid orderId, CancellationToken cancellationToken)
            {
                throw new InvalidOperationException("Unsupported inspector must never be called.");
            }
        }

        private sealed class NewSessionDuringInspection : ISettlementMoneyInspector
        {
            private readonly SureDbContext _caller;
            private readonly DbContextOptions<SureDbContext> _options;

            public bool SupportsDurablePayoutHold { get { return false; } }
            public bool SupportsFinalPaymentSessionClosure { get { return true; } }

            public NewSessionDuringInspection(
                SureDbContext caller, DbContextOptions<SureDbContext> options)
            {
                _caller = caller;
                _options = options;
            }

            public async Task<SettlementMoneySnapshot> InspectAsync(
                Guid orderId, CancellationToken cancellationToken)
            {
                Assert.Null(_caller.Database.CurrentTransaction);
                await using var other = new SureDbContext(_options);
                other.Payments.Add(PendingPayment(orderId));
                await other.SaveChangesAsync(cancellationToken);
                return new SettlementMoneySnapshot(
                    true, false, false, null, 0, 0, "THB", false);
            }
        }

        private sealed class PausedReservationInspector : ISettlementMoneyInspector
        {
            private readonly SureDbContext _database;
            private readonly TaskCompletionSource _entered =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource _release =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            public bool SupportsDurablePayoutHold { get { return false; } }
            public bool SupportsFinalPaymentSessionClosure { get { return true; } }
            public Task Entered { get { return _entered.Task; } }

            public PausedReservationInspector(SureDbContext database)
            {
                _database = database;
            }

            public void Release()
            {
                _release.TrySetResult();
            }

            public async Task<SettlementMoneySnapshot> InspectAsync(
                Guid orderId, CancellationToken cancellationToken)
            {
                Assert.Null(_database.Database.CurrentTransaction);
                _entered.TrySetResult();
                await _release.Task.WaitAsync(cancellationToken);
                return new SettlementMoneySnapshot(
                    true, false, false, null, 0, 0, "THB", false);
            }
        }

        private sealed class BlockingMoneyInspector : ISettlementMoneyInspector
        {
            private readonly Guid _paymentId;
            private readonly long _amount;
            private readonly TaskCompletionSource _entered =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource _secondEntered =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource _release =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly SureDbContext _firstDb;
            private readonly SureDbContext _secondDb;
            private int _calls;

            public bool SupportsDurablePayoutHold { get { return true; } }
            public bool SupportsFinalPaymentSessionClosure { get { return true; } }

            public BlockingMoneyInspector(
                Guid paymentId, long amount, SureDbContext firstDb, SureDbContext secondDb)
            {
                _paymentId = paymentId;
                _amount = amount;
                _firstDb = firstDb;
                _secondDb = secondDb;
            }

            public Task Entered
            {
                get { return _entered.Task; }
            }

            public Task SecondEntered
            {
                get { return _secondEntered.Task; }
            }

            public int Calls
            {
                get { return Volatile.Read(ref _calls); }
            }

            public void Release()
            {
                _release.TrySetResult();
            }

            public async Task<SettlementMoneySnapshot> InspectAsync(
                Guid orderId, CancellationToken cancellationToken)
            {
                Assert.Null(_firstDb.Database.CurrentTransaction);
                Assert.Null(_secondDb.Database.CurrentTransaction);
                if (Interlocked.Increment(ref _calls) == 2)
                {
                    _secondEntered.TrySetResult();
                }

                _entered.TrySetResult();
                await _release.Task.WaitAsync(cancellationToken);
                return new SettlementMoneySnapshot(
                    true, false, false, _paymentId, _amount, 0, "THB", false);
            }
        }

        private sealed class ConfiguredMoneyInspector : ISettlementMoneyInspector
        {
            private readonly SettlementMoneySnapshot _snapshot;
            private readonly SureDbContext? _database;

            public bool SupportsDurablePayoutHold { get { return true; } }
            public bool SupportsFinalPaymentSessionClosure { get { return true; } }

            public ConfiguredMoneyInspector(
                SettlementMoneySnapshot snapshot, SureDbContext? database = null)
            {
                _snapshot = snapshot;
                _database = database;
            }

            public Task<SettlementMoneySnapshot> InspectAsync(
                Guid orderId, CancellationToken cancellationToken)
            {
                if (_database != null)
                {
                    Assert.Null(_database.Database.CurrentTransaction);
                }

                return Task.FromResult(_snapshot);
            }
        }

        private sealed class ConfiguredRefundProvider : ISettlementRefundProvider
        {
            private readonly SettlementRefundOutcome _outcome;
            private readonly bool _lookupAlreadyFull;
            private readonly SureDbContext? _database;
            public string? LastKey { get; private set; }
            public int Submissions { get; private set; }

            public ConfiguredRefundProvider(
                SettlementRefundOutcome outcome, bool lookupAlreadyFull = false,
                SureDbContext? database = null)
            {
                _outcome = outcome;
                _lookupAlreadyFull = lookupAlreadyFull;
                _database = database;
            }

            public bool SupportsDurableIdempotencyAndReconciliation
            {
                get { return true; }
            }

            public Task<SettlementRefundOutcome> EnsureFullRefundAsync(
                Payment payment, string idempotencyKey, CancellationToken cancellationToken)
            {
                if (_database != null)
                {
                    Assert.Null(_database.Database.CurrentTransaction);
                }

                LastKey = idempotencyKey;
                Submissions++;
                return Task.FromResult(_outcome);
            }

            public Task<SettlementRefundOutcome> LookupFullRefundAsync(
                Payment payment, string idempotencyKey, CancellationToken cancellationToken)
            {
                if (_database != null)
                {
                    Assert.Null(_database.Database.CurrentTransaction);
                }

                LastKey = idempotencyKey;
                if (_lookupAlreadyFull)
                {
                    return Task.FromResult(_outcome);
                }

                return Task.FromResult(new SettlementRefundOutcome(
                    true, false, payment.Id, 0, "THB", true));
            }
        }

        private static Payment PendingPayment(Guid orderId)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            return new Payment
            {
                Id = Guid.NewGuid(),
                OrderId = orderId,
                Provider = "stripe",
                ProviderPaymentId = "cs_" + Guid.NewGuid().ToString("N"),
                IdempotencyKey = Guid.NewGuid().ToString("D"),
                Method = "card",
                AmountMinor = 10700,
                Currency = "THB",
                Status = "pending",
                CreatedAt = now,
                UpdatedAt = now
            };
        }

        private static Payout FailedPayout(Guid orderId, Guid bankId)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            return new Payout
            {
                Id = Guid.NewGuid(),
                OrderId = orderId,
                SellerBankAccountId = bankId,
                Provider = "test-bank",
                AmountMinor = 10400,
                Currency = "THB",
                IdempotencyKey = "sure:payout:" + orderId.ToString("N") + ":0",
                ProviderTransferId = "tr_" + Guid.NewGuid().ToString("N"),
                Status = "failed",
                CreatedAt = now,
                UpdatedAt = now
            };
        }

        private sealed class PreviousFailureProvider : ConfiguredPayoutProvider
        {
            private readonly bool _confirmed;

            public PreviousFailureProvider(bool confirmed, SureDbContext? database = null)
                : base(database)
            {
                _confirmed = confirmed;
            }

            public override Task<SettlementTransferOutcome> ReconcileAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                AssertProviderOutsideTransaction();
                return Task.FromResult(new SettlementTransferOutcome(
                    "failed", payout.ProviderTransferId, payout.AmountMinor, "THB", _confirmed));
            }
        }

        private sealed class OffsetClock : TimeProvider
        {
            private readonly DateTimeOffset _now;

            public OffsetClock(DateTimeOffset now)
            {
                _now = now;
            }

            public override DateTimeOffset GetUtcNow()
            {
                return _now;
            }
        }

        private class ConfiguredPayoutProvider : ISettlementPayoutProvider
        {
            private readonly SureDbContext? _database;

            public ConfiguredPayoutProvider(SureDbContext? database = null)
            {
                _database = database;
            }

            protected void AssertProviderOutsideTransaction()
            {
                if (_database != null)
                {
                    Assert.Null(_database.Database.CurrentTransaction);
                }
            }

            public string ProviderCode
            {
                get { return "test-bank"; }
            }

            public bool SupportsDurableIdempotencyAndReconciliation
            {
                get { return true; }
            }

            public virtual Task<SettlementTransferOutcome> ReconcileAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }

            public virtual Task<SettlementTransferOutcome> ExecuteAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                throw new NotImplementedException();
            }
        }

        private sealed class UnconfirmedPayoutProvider : ConfiguredPayoutProvider
        {
            public bool WasSent { get; private set; }

            public UnconfirmedPayoutProvider(SureDbContext? database = null)
                : base(database)
            {
            }

            public override Task<SettlementTransferOutcome> ReconcileAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                AssertProviderOutsideTransaction();
                return Task.FromResult(new SettlementTransferOutcome(
                    "not_started", null, payout.AmountMinor, "THB", false));
            }

            public override Task<SettlementTransferOutcome> ExecuteAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                WasSent = true;
                throw new InvalidOperationException("Should never send.");
            }
        }

        private sealed class TimeoutPayoutProvider : ConfiguredPayoutProvider
        {
            public int Transmissions { get; private set; }

            public TimeoutPayoutProvider(SureDbContext database)
                : base(database)
            {
            }

            public override Task<SettlementTransferOutcome> ReconcileAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                AssertProviderOutsideTransaction();
                if (Transmissions > 0)
                {
                    return Task.FromResult(new SettlementTransferOutcome(
                        "unknown", null, payout.AmountMinor, "THB", false));
                }

                return Task.FromResult(new SettlementTransferOutcome(
                    "not_started", null, payout.AmountMinor, "THB", true));
            }

            public override Task<SettlementTransferOutcome> ExecuteAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                AssertProviderOutsideTransaction();
                Transmissions++;
                throw new TimeoutException("Provider result unknown.");
            }
        }

        private sealed class ChangedTransferProvider : ConfiguredPayoutProvider
        {
            public ChangedTransferProvider(SureDbContext database)
                : base(database)
            {
            }

            public override Task<SettlementTransferOutcome> ReconcileAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                AssertProviderOutsideTransaction();
                return Task.FromResult(new SettlementTransferOutcome(
                    "succeeded", "tr_unrelated_" + payout.Id.ToString("N"),
                    payout.AmountMinor, "THB", true));
            }
        }

        private sealed class ConcurrentTransferProvider : ConfiguredPayoutProvider
        {
            private readonly DbContextOptions<SureDbContext> _options;

            public ConcurrentTransferProvider(
                SureDbContext database, DbContextOptions<SureDbContext> options)
                : base(database)
            {
                _options = options;
            }

            public override Task<SettlementTransferOutcome> ReconcileAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                AssertProviderOutsideTransaction();
                return Task.FromResult(new SettlementTransferOutcome(
                    "not_started", null, payout.AmountMinor, "THB", true));
            }

            public override async Task<SettlementTransferOutcome> ExecuteAsync(
                Payout payout, CancellationToken cancellationToken)
            {
                AssertProviderOutsideTransaction();
                await using var other = new SureDbContext(_options);
                Payout changed = await other.Payouts.SingleAsync(
                    item => item.Id == payout.Id, cancellationToken);
                changed.Status = "processing";
                changed.ProviderTransferId = "tr_other_worker_" + payout.Id.ToString("N");
                changed.UpdatedAt = DateTimeOffset.UtcNow;
                await other.SaveChangesAsync(cancellationToken);
                return new SettlementTransferOutcome(
                    "succeeded", "tr_provider", payout.AmountMinor, "THB", true);
            }
        }

        private sealed class Fixture
        {
            public DbContextOptions<SureDbContext> Options { get; }
            public Guid OrderId { get; }
            public Guid ProductId { get; }
            public Guid PaymentId { get; }
            public Guid BankId { get; }
            private Fixture(DbContextOptions<SureDbContext> options, Guid orderId,
                Guid productId, Guid paymentId, Guid bankId)
            {
                Options = options;
                OrderId = orderId;
                ProductId = productId;
                PaymentId = paymentId;
                BankId = bankId;
            }

            public static async Task<Fixture> CreateAsync(
                string status = "completed", bool verifiedDelivery = true)
            {
                string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!;
                DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(connection).Options;
                Guid orderId = Guid.NewGuid();
                Guid productId = Guid.NewGuid();
                Guid sellerId = Guid.NewGuid();
                Guid buyerId = Guid.NewGuid();
                Guid paymentId = Guid.NewGuid();
                Guid bankId = Guid.NewGuid();
                DateTimeOffset now = DateTimeOffset.UtcNow;
                using SureDbContext database = new SureDbContext(options);
                foreach ((Guid id, string sellerStatus) in new[]
                    { (sellerId, "verified"), (buyerId, "not_started") })
                {
                    database.Users.Add(new User
                    {
                        Id = id,
                        AuthSubject = id.ToString(),
                        PhoneE164 =
                            "+66" + id.ToString("N")[..9],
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
                    });
                }

                database.SellerBankAccounts.Add(new SellerBankAccount
                {
                    Id = bankId,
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
                database.Products.Add(new Product
                {
                    Id = productId,
                    SellerId = sellerId,
                    Status =
                        status == "awaiting_payment" ? "reserved" : "sold",
                    Currency = "THB",
                    ShareToken = Guid.NewGuid().ToString("N"),
                    Title = "Test product",
                    Description = "Test product",
                    Condition = "good",
                    HasDefects = false,
                    ItemPriceMinor = 10000,
                    ShippingFeeMinor = 500,
                    InspectionHours = 24,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                database.Orders.Add(new Order
                {
                    Id = orderId,
                    ProductId = productId,
                    BuyerId = buyerId,
                    OrderNumber = orderId.ToString("N"),
                    Status = status,
                    ReservationExpiresAt = status == "awaiting_payment"
                        ? now.AddMinutes(-1) : null,
                    ReleaseEligibleAt = status == "completed" ? now.AddMinutes(-1) : null,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                database.OrderAgreements.Add(new OrderAgreement
                {
                    OrderId = orderId,
                    ProductRevision = 0,
                    ProductSnapshot = "{}",
                    Currency = "THB",
                    ItemPriceMinor = 10000,
                    ShippingFeeMinor = 500,
                    BuyerFeeMinor = 200,
                    SellerFeeMinor = 100,
                    InspectionHours = 24,
                    TermsVersion = "v1",
                    AgreedAt = now
                });
                database.OrderShipments.Add(new OrderShipment
                {
                    OrderId = orderId,
                    RecipientName = "Test",
                    RecipientPhoneE164 = "+66812345678",
                    RecipientAddress = "Test address details",
                    Carrier = status != "awaiting_payment" ? "test" : null,
                    TrackingNumber = status != "awaiting_payment" ? "TEST-123" : null,
                    ShippedAt = status != "awaiting_payment" ? now.AddDays(-3) : null,
                    DeliveredAt = status != "awaiting_payment" && verifiedDelivery
                        ? now.AddDays(-2) : null,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                if (status != "awaiting_payment")
                {
                    database.Payments.Add(new Payment
                    {
                        Id = paymentId,
                        OrderId = orderId,
                        Provider = "stripe",
                        ProviderPaymentId = "cs_" + paymentId.ToString("N"),
                        IdempotencyKey = Guid.NewGuid().ToString("D"),
                        Method = "card",
                        AmountMinor = 10700,
                        Currency = "THB",
                        Status = "succeeded",
                        PaidAt = now.AddDays(-1),
                        AppliedAt = now.AddDays(-1),
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }

                await database.SaveChangesAsync();
                return new Fixture(options, orderId, productId, paymentId, bankId);
            }
        }
    }
}
