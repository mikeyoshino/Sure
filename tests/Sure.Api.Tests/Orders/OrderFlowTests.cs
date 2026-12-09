using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Members;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Orders
{
    public sealed class OrderFlowTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        private static readonly string Key = Convert.ToBase64String(new byte[32] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32 });

        [PostgreSqlFact]
        public async Task CreateAsync_WhenSameBuyerRetriesAfterQuoteExpiry_ReturnsIdenticalOrderWithoutNewRows()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            OrderService service = fixture.Service;
            CreateOrderRequest request = fixture.Request();
            CreateOrderResult created = await service.CreateAsync(fixture.BuyerId, request, CancellationToken.None);
            Assert.True(created.Created);
            Assert.Equal("awaiting_payment", created.Order.Status);
            Assert.Equal(10200L, created.Order.Agreement.Amounts.BuyerTotalMinor);
            Assert.Equal(10100L, created.Order.Agreement.Amounts.SellerTotalMinor);
            Assert.Equal(Now.AddMinutes(30), created.Order.ReservationExpiresAt);

            fixture.Clock.UtcNow = Now.AddMinutes(6);
            CreateOrderResult retried = await service.CreateAsync(fixture.BuyerId, request, CancellationToken.None);
            Assert.False(retried.Created);
            Assert.Equal(created.Order.Id, retried.Order.Id);
            Assert.Equal(1, await fixture.Db.OrderAgreements.CountAsync(
                item => item.OrderId == created.Order.Id));
            Assert.Equal(1, await fixture.Db.OrderShipments.CountAsync(
                item => item.OrderId == created.Order.Id));
            Assert.Equal("reserved", (await fixture.Db.Products.SingleAsync(
                item => item.Id == fixture.ProductId)).Status);
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenRetryRecipientDiffers_ReturnsExistingOrderConflictWithoutModification()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderRequest request = fixture.Request();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, request, CancellationToken.None);
            request.Recipient!.Address = "99 New road Bangkok";

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.Service.CreateAsync(fixture.BuyerId, request, CancellationToken.None));

            Assert.Equal(ApiErrorCode.ExistingOrderConflict, exception.Code);
            Assert.Equal("10 Old road Bangkok", (await fixture.Db.OrderShipments
                .SingleAsync(item => item.OrderId == created.Order.Id)).RecipientAddress);
        }

        [PostgreSqlFact]
        public async Task GetByIdAsync_WhenSellerReadsUnpaidOrder_HidesRecipientAndUsesImmutableSnapshot()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            Product product = await fixture.Db.Products.SingleAsync(item => item.Id == fixture.ProductId);
            product.Title = "Changed title";
            product.Revision++;
            await fixture.Db.SaveChangesAsync();

            OrderResponse sellerView = await fixture.Service.GetByIdAsync(
                fixture.SellerId, created.Order.Id, CancellationToken.None);
            OrderResponse buyerView = await fixture.Service.GetByIdAsync(
                fixture.BuyerId, created.Order.Id, CancellationToken.None);

            Assert.Null(sellerView.Shipment.Recipient);
            Assert.NotNull(buyerView.Shipment.Recipient);
            Assert.Equal("Original title", sellerView.Agreement.Product.Title);
            Assert.Equal("https://photos.example/immutable-key", sellerView.Agreement.Product.Photos[0].Url);
            Assert.Equal(1, sellerView.Agreement.ProductRevision);
            BusinessException forbidden = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.Service.GetByIdAsync(
                    fixture.StrangerId, created.Order.Id, CancellationToken.None));
            Assert.Equal(ApiErrorCode.OrderNotFound, forbidden.Code);
        }

        [PostgreSqlFact]
        public async Task ListAsync_WhenBuyerAndSellerRequestOrders_OnlyReturnsTheirRelation()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await fixture.Service.CreateAsync(fixture.BuyerId, fixture.Request(), CancellationToken.None);
            OrderListResponse buyer = await fixture.Service.ListAsync(
                fixture.BuyerId, "buyer", null, 20, null, CancellationToken.None);
            OrderListResponse seller = await fixture.Service.ListAsync(
                fixture.SellerId, "seller", null, 20, null, CancellationToken.None);
            OrderListResponse stranger = await fixture.Service.ListAsync(
                fixture.BuyerId, "seller", null, 20, null, CancellationToken.None);

            Assert.Single(buyer.Items);
            Assert.Equal("buyer", buyer.Items[0].ViewerRole);
            Assert.Single(seller.Items);
            Assert.Equal("seller", seller.Items[0].ViewerRole);
            Assert.Empty(stranger.Items);
        }

        [PostgreSqlFact]
        public async Task GetByIdAsync_WhenPaymentAppliedAndPayoutConfirmed_UsesActualProviderStates()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            fixture.Db.Payments.AddRange(
                new Payment
                {
                    Id = Guid.NewGuid(),
                    OrderId = created.Order.Id,
                    Provider = "test",
                    IdempotencyKey = Guid.NewGuid().ToString(),
                    Method = "card",
                    AmountMinor = 10200,
                    Currency = "THB",
                    Status = "succeeded",
                    PaidAt = Now,
                    AppliedAt = Now,
                    CreatedAt = Now,
                    UpdatedAt = Now
                },
                new Payment
                {
                    Id = Guid.NewGuid(),
                    OrderId = created.Order.Id,
                    Provider = "test",
                    IdempotencyKey = Guid.NewGuid().ToString(),
                    Method = "promptpay",
                    AmountMinor = 10200,
                    Currency = "THB",
                    Status = "failed",
                    CreatedAt = Now.AddMinutes(2),
                    UpdatedAt = Now.AddMinutes(2)
                });
            fixture.Db.Payouts.Add(new Payout
            {
                Id = Guid.NewGuid(),
                OrderId = created.Order.Id,
                SellerBankAccountId = (await fixture.Db.SellerBankAccounts
                    .SingleAsync(item => item.UserId == fixture.SellerId)).Id,
                Provider = "test",
                IdempotencyKey = Guid.NewGuid().ToString(),
                AmountMinor = 10100,
                Currency = "THB",
                Status = "succeeded",
                PaidAt = Now.AddHours(2),
                CreatedAt = Now.AddHours(1),
                UpdatedAt = Now.AddHours(2)
            });
            Order paidOrder = await fixture.Db.Orders.SingleAsync(
                item => item.Id == created.Order.Id);
            paidOrder.Status = "awaiting_shipment";
            await fixture.Db.SaveChangesAsync();

            OrderResponse sellerView = await fixture.Service.GetByIdAsync(
                fixture.SellerId, created.Order.Id, CancellationToken.None);

            Assert.NotNull(sellerView.Shipment.Recipient);
            Assert.Equal("card", sellerView.Payment!.Method);
            Assert.Equal("succeeded", sellerView.Payout!.Status);
            Assert.Equal(Now.AddHours(2), sellerView.Payout.PaidAt);
        }

        [PostgreSqlFact]
        public async Task GetByIdAsync_WhenCompletedWithoutOpenIssue_HidesSellerRecipient()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            fixture.Db.Payments.Add(new Payment
            {
                Id = Guid.NewGuid(),
                OrderId = created.Order.Id,
                Provider = "test",
                IdempotencyKey = Guid.NewGuid().ToString(),
                Method = "card",
                AmountMinor = 10200,
                Currency = "THB",
                Status = "succeeded",
                PaidAt = Now,
                AppliedAt = Now,
                CreatedAt = Now,
                UpdatedAt = Now
            });
            Order order = await fixture.Db.Orders.SingleAsync(item => item.Id == created.Order.Id);
            order.Status = "completed";
            order.ReleaseEligibleAt = Now.AddHours(25);
            await fixture.Db.SaveChangesAsync();

            OrderResponse sellerView = await fixture.Service.GetByIdAsync(
                fixture.SellerId, created.Order.Id, CancellationToken.None);
            OrderResponse buyerView = await fixture.Service.GetByIdAsync(
                fixture.BuyerId, created.Order.Id, CancellationToken.None);

            Assert.Null(sellerView.Shipment.Recipient);
            Assert.NotNull(buyerView.Shipment.Recipient);
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenQuoteTampered_RejectsWithoutReservingProduct()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderRequest request = fixture.Request();
            string token = request.QuoteToken!;
            int signatureStart = token.LastIndexOf('.') + 1;
            string alternate = "A";
            if (token[signatureStart] == 'A')
            {
                alternate = "B";
            }

            request.QuoteToken = token[..signatureStart] + alternate +
                token[(signatureStart + 1)..];

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.Service.CreateAsync(
                    fixture.BuyerId, request, CancellationToken.None));

            Assert.Equal(ApiErrorCode.QuoteInvalid, exception.Code);
            Assert.Equal("active", (await fixture.Db.Products
                .SingleAsync(item => item.Id == fixture.ProductId)).Status);
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenQuoteExpiredWithoutExistingOrder_DoesNotReserveProduct()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            fixture.Clock.UtcNow = Now.AddMinutes(6);

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.Service.CreateAsync(
                    fixture.BuyerId, fixture.Request(), CancellationToken.None));

            Assert.Equal(ApiErrorCode.QuoteExpired, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenClockAdvancesPastExpiryBeforeProductLock_RejectsExpiredQuote()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            IQuoteValidationService advancingValidator = new AdvancingQuoteValidator(
                new QuoteValidationService(fixture.Configuration, fixture.Clock), fixture.Clock);
            OrderService service = fixture.CreateService(advancingValidator);

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await service.CreateAsync(
                    fixture.BuyerId, fixture.Request(), CancellationToken.None));

            Assert.Equal(ApiErrorCode.QuoteExpired, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenBootstrapDealTermsVersionChanges_RejectsOldQuote()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            fixture.Configuration["Sure:Policies:DealTerms:Version"] = "v2";
            fixture.Configuration["Sure:Policies:DealTerms:Url"] =
                "https://terms.example/v2";

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.Service.CreateAsync(
                    fixture.BuyerId, fixture.Request(), CancellationToken.None));

            Assert.Equal(ApiErrorCode.PolicyVersionChanged, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenOnlyCanonicalNestedDealTermsConfigured_AcceptsSignedQuote()
        {
            await using Fixture fixture = await Fixture.CreateAsync();

            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);

            Assert.True(created.Created);
            Assert.Equal("v1", created.Order.Agreement.TermsVersion);
            Assert.Equal("https://terms.example/v1", created.Order.Agreement.TermsUrl);
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenOnlyLegacyFlatDealTermsConfigured_FailsClosed()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            fixture.Configuration["Sure:Policies:DealTerms:Version"] = null;
            fixture.Configuration["Sure:Policies:DealTerms:Url"] = null;
            fixture.Configuration["Sure:DealTermsVersion"] = "v1";
            fixture.Configuration["Sure:DealTermsUrl"] = "https://terms.example/v1";

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await fixture.Service.CreateAsync(
                    fixture.BuyerId, fixture.Request(), CancellationToken.None);
            });
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenNestedDealTermsUrlIsNotHttps_FailsClosed()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            fixture.Configuration["Sure:Policies:DealTerms:Url"] =
                "http://terms.example/v1";

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await fixture.Service.CreateAsync(
                    fixture.BuyerId, fixture.Request(), CancellationToken.None);
            });
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenNestedAndFlatDealTermsConflict_FailsClosed()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            fixture.Configuration["Sure:DealTermsVersion"] = "v2";
            fixture.Configuration["Sure:DealTermsUrl"] = "https://terms.example/v2";

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await fixture.Service.CreateAsync(
                    fixture.BuyerId, fixture.Request(), CancellationToken.None);
            });
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenLegacyFlatDealTermsMatchNested_FailsClosed()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            fixture.Configuration["Sure:DealTermsVersion"] = "v1";
            fixture.Configuration["Sure:DealTermsUrl"] = "https://terms.example/v1";

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await fixture.Service.CreateAsync(
                    fixture.BuyerId, fixture.Request(), CancellationToken.None);
            });
        }

        [PostgreSqlFact]
        public async Task GetByIdAsync_WhenDealTermsRotate_UsesConfiguredVersionedHistoricalUrl()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            fixture.Configuration["Sure:Policies:DealTerms:Version"] = "v2";
            fixture.Configuration["Sure:Policies:DealTerms:Url"] =
                "https://terms.example/v2";
            fixture.Configuration["Sure:DealTermsUrls:v1"] =
                "https://terms.example/v1";

            OrderResponse result = await fixture.Service.GetByIdAsync(
                fixture.BuyerId, created.Order.Id, CancellationToken.None);

            Assert.Equal("v1", result.Agreement.TermsVersion);
            Assert.Equal("https://terms.example/v1", result.Agreement.TermsUrl);
        }

        [PostgreSqlFact]
        public async Task GetByIdAsync_WhenOnlyNestedHistoricalVersionUrlExists_UsesIt()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            fixture.Configuration["Sure:Policies:DealTerms:Version"] = "v2";
            fixture.Configuration["Sure:Policies:DealTerms:Url"] =
                "https://terms.example/v2";
            fixture.Configuration["Sure:Policies:DealTerms:Versions:v1:Url"] =
                "https://terms.example/v1";

            OrderResponse result = await fixture.Service.GetByIdAsync(
                fixture.BuyerId, created.Order.Id, CancellationToken.None);

            Assert.Equal("https://terms.example/v1", result.Agreement.TermsUrl);
        }

        [PostgreSqlFact]
        public async Task GetByIdAsync_WhenHistoricalUrlSourcesDisagree_FailsClosed()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            fixture.Configuration["Sure:Policies:DealTerms:Version"] = "v2";
            fixture.Configuration["Sure:Policies:DealTerms:Url"] =
                "https://terms.example/v2";
            fixture.Configuration["Sure:DealTermsUrls:v1"] =
                "https://terms.example/wrong-version";
            fixture.Configuration["Sure:Policies:DealTerms:Versions:v1:Url"] =
                "https://terms.example/v1";

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await fixture.Service.GetByIdAsync(
                    fixture.BuyerId, created.Order.Id, CancellationToken.None);
            });
        }

        [PostgreSqlFact]
        public async Task GetByIdAsync_WhenHistoricalDealTermsUrlIsMissing_FailsClosed()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            fixture.Configuration["Sure:Policies:DealTerms:Version"] = "v2";
            fixture.Configuration["Sure:Policies:DealTerms:Url"] =
                "https://terms.example/v2";

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await fixture.Service.GetByIdAsync(
                    fixture.BuyerId, created.Order.Id, CancellationToken.None);
            });
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenSellerVerificationChangesUnderConcurrentLock_RejectsCheckout()
        {
            await using Fixture fixture = await Fixture.CreateAsync(commitSeed: true);
            await using SureDbContext writer = fixture.NewContext();
            await using IDbContextTransaction writerTransaction =
                await writer.Database.BeginTransactionAsync();
            await writer.Users.Where(user => user.Id == fixture.SellerId)
                .ExecuteUpdateAsync(updates => updates.SetProperty(
                    user => user.SellerStatus, "pending"));

            await fixture.Db.Database.OpenConnectionAsync();
            int processId = ((NpgsqlConnection)fixture.Db.Database.GetDbConnection()).ProcessID;
            OrderService service = fixture.CreateService(
                new QuoteValidationService(fixture.Configuration, fixture.Clock),
                new UnavailableProductPhotoReader());
            Task<CreateOrderResult> checkout = service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            bool waitedForLock = await WaitForLockAsync(
                fixture.ConnectionString, processId, checkout);
            await writerTransaction.CommitAsync();

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await checkout);
            Assert.True(waitedForLock, "Checkout must wait for the seller row update.");
            Assert.Equal(ApiErrorCode.SellerVerificationRequired, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenBuyerIsSuspendedUnderConcurrentLock_RejectsCheckout()
        {
            await using Fixture fixture = await Fixture.CreateAsync(commitSeed: true);
            await using SureDbContext writer = fixture.NewContext();
            await using IDbContextTransaction writerTransaction =
                await writer.Database.BeginTransactionAsync();
            await writer.Users.Where(user => user.Id == fixture.BuyerId)
                .ExecuteUpdateAsync(updates => updates.SetProperty(
                    user => user.AccountStatus, "suspended"));

            await fixture.Db.Database.OpenConnectionAsync();
            int processId = ((NpgsqlConnection)fixture.Db.Database.GetDbConnection()).ProcessID;
            OrderService service = fixture.CreateService(
                new QuoteValidationService(fixture.Configuration, fixture.Clock),
                new UnavailableProductPhotoReader());
            Task<CreateOrderResult> checkout = service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            bool waitedForLock = await WaitForLockAsync(
                fixture.ConnectionString, processId, checkout);
            await writerTransaction.CommitAsync();

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await checkout);
            Assert.True(waitedForLock, "Checkout must wait for the buyer row update.");
            Assert.Equal(ApiErrorCode.AccountUnavailable, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenActiveBankIsDeactivatedUnderConcurrentLock_RejectsCheckout()
        {
            await using Fixture fixture = await Fixture.CreateAsync(commitSeed: true);
            await using SureDbContext writer = fixture.NewContext();
            await using IDbContextTransaction writerTransaction =
                await writer.Database.BeginTransactionAsync();
            await writer.SellerBankAccounts.Where(account => account.UserId == fixture.SellerId)
                .ExecuteUpdateAsync(updates => updates.SetProperty(
                    account => account.IsActive, false));

            await fixture.Db.Database.OpenConnectionAsync();
            int processId = ((NpgsqlConnection)fixture.Db.Database.GetDbConnection()).ProcessID;
            OrderService service = fixture.CreateService(
                new QuoteValidationService(fixture.Configuration, fixture.Clock),
                new UnavailableProductPhotoReader());
            Task<CreateOrderResult> checkout = service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            bool waitedForLock = await WaitForLockAsync(
                fixture.ConnectionString, processId, checkout);
            await writerTransaction.CommitAsync();

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await checkout);
            Assert.True(waitedForLock, "Checkout must wait for the active bank row update.");
            Assert.Equal(ApiErrorCode.PayoutAccountRequired, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task CreateAsync_WhenQuoteExpiresWhileWaitingForProductRow_RejectsCheckout()
        {
            await using Fixture fixture = await Fixture.CreateAsync(commitSeed: true);
            await using SureDbContext writer = fixture.NewContext();
            await using IDbContextTransaction writerTransaction =
                await writer.Database.BeginTransactionAsync();
            await writer.Products.FromSqlInterpolated(
                $"SELECT * FROM products WHERE id = {fixture.ProductId} FOR UPDATE")
                .SingleAsync();

            await fixture.Db.Database.OpenConnectionAsync();
            int processId = ((NpgsqlConnection)fixture.Db.Database.GetDbConnection()).ProcessID;
            OrderService service = fixture.CreateService(
                new QuoteValidationService(fixture.Configuration, fixture.Clock),
                new UnavailableProductPhotoReader());
            Task<CreateOrderResult> checkout = service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            bool waitedForLock = await WaitForLockAsync(
                fixture.ConnectionString, processId, checkout);
            fixture.Clock.UtcNow = Now.AddMinutes(6);
            await writerTransaction.CommitAsync();

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await checkout);
            Assert.True(waitedForLock, "Checkout must wait for the product row lock.");
            Assert.Equal(ApiErrorCode.QuoteExpired, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        private static async Task<bool> WaitForLockAsync(
            string connectionString, int processId, Task checkout)
        {
            await using NpgsqlConnection monitor = new NpgsqlConnection(connectionString);
            await monitor.OpenAsync();
            DateTimeOffset until = DateTimeOffset.UtcNow.AddSeconds(5);
            while (DateTimeOffset.UtcNow < until && !checkout.IsCompleted)
            {
                await using NpgsqlCommand command = new NpgsqlCommand(
                    "SELECT wait_event_type FROM pg_stat_activity WHERE pid = @processId",
                    monitor);
                command.Parameters.AddWithValue("processId", processId);
                if (await command.ExecuteScalarAsync() is string waitType &&
                    waitType == "Lock")
                {
                    return true;
                }

                await Task.Delay(25);
            }

            return false;
        }

        [Theory]
        [InlineData("", "0812345678", "10 Old road Bangkok", ApiErrorCode.RecipientNameInvalid)]
        [InlineData("Buyer", "123", "10 Old road Bangkok", ApiErrorCode.RecipientPhoneInvalid)]
        [InlineData("Buyer", "0812345678", "short", ApiErrorCode.RecipientAddressInvalid)]
        public async Task CreateAsync_WhenRecipientInvalid_RejectsBeforeReserving(
            string name, string phoneNumber, string address, ApiErrorCode expected)
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderRequest request = fixture.Request();
            request.Recipient!.Name = name;
            request.Recipient.PhoneNumber = phoneNumber;
            request.Recipient.Address = address;

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.Service.CreateAsync(
                    fixture.BuyerId, request, CancellationToken.None));

            Assert.Equal(expected, exception.Code);
            Assert.Equal(0, await fixture.Db.Orders.CountAsync(
                item => item.ProductId == fixture.ProductId));
        }

        [PostgreSqlFact]
        public async Task ListAsync_WhenCursorUsedWithAnotherRole_RejectsIt()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            CreateOrderResult created = await fixture.Service.CreateAsync(
                fixture.BuyerId, fixture.Request(), CancellationToken.None);
            fixture.Db.Orders.Add(new Order
            {
                Id = Guid.NewGuid(),
                BuyerId = fixture.BuyerId,
                ProductId = fixture.ProductId,
                OrderNumber = "SUR-" + Guid.NewGuid().ToString("N"),
                Status = "cancelled",
                CreatedAt = Now.AddSeconds(-1),
                UpdatedAt = Now.AddSeconds(-1)
            });
            // A second cancelled order requires its own agreement and shipment for list projection.
            Order canceled = fixture.Db.ChangeTracker.Entries<Order>()
                .Single(entry => entry.Entity.Id != created.Order.Id).Entity;
            fixture.Db.OrderAgreements.Add(new OrderAgreement
            {
                OrderId = canceled.Id,
                ProductRevision = created.Order.Agreement.ProductRevision,
                ProductSnapshot = (await fixture.Db.OrderAgreements.SingleAsync(
                    item => item.OrderId == created.Order.Id)).ProductSnapshot,
                Currency = "THB",
                ItemPriceMinor = 10000,
                ShippingFeeMinor = 100,
                BuyerFeeMinor = 100,
                SellerFeeMinor = 0,
                InspectionHours = 24,
                TermsVersion = "v1",
                AgreedAt = Now.AddSeconds(-1)
            });
            fixture.Db.OrderShipments.Add(new OrderShipment
            {
                OrderId = canceled.Id,
                RecipientName = "Buyer",
                RecipientPhoneE164 = "+66812345678",
                RecipientAddress = "10 Old road Bangkok",
                CreatedAt = Now.AddSeconds(-1),
                UpdatedAt = Now.AddSeconds(-1)
            });
            await fixture.Db.SaveChangesAsync();
            OrderListResponse page = await fixture.Service.ListAsync(
                fixture.BuyerId, "buyer", null, 1, null, CancellationToken.None);
            Assert.Single(page.Items);
            Assert.NotNull(page.NextCursor);
            OrderListResponse next = await fixture.Service.ListAsync(
                fixture.BuyerId, "buyer", null, 1, page.NextCursor, CancellationToken.None);
            Assert.Single(next.Items);
            Assert.NotEqual(page.Items[0].Id, next.Items[0].Id);
            Assert.Null(next.NextCursor);

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await fixture.Service.ListAsync(
                    fixture.BuyerId, "seller", null, 1, page.NextCursor, CancellationToken.None));

            Assert.Equal(ApiErrorCode.RequestValidationFailed, exception.Code);
        }

        private sealed class Fixture : IAsyncDisposable
        {
            public SureDbContext Db { get; }
            private IDbContextTransaction? _transaction;
            private readonly DbContextOptions<SureDbContext> _options;
            private readonly bool _committedSeed;
            public OrderService Service { get; }
            public IConfiguration Configuration { get; }
            public string ConnectionString { get; }
            public FixedClock Clock { get; } = new FixedClock { UtcNow = Now };
            public Guid SellerId { get; } = Guid.NewGuid();
            public Guid BuyerId { get; } = Guid.NewGuid();
            public Guid StrangerId { get; } = Guid.NewGuid();
            public Guid ProductId { get; } = Guid.NewGuid();

            private Fixture(
                SureDbContext db, DbContextOptions<SureDbContext> options,
                string connectionString, bool committedSeed)
            {
                Db = db;
                _options = options;
                ConnectionString = connectionString;
                _committedSeed = committedSeed;
                Configuration = new ConfigurationBuilder().AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Sure:QuoteSigningKey"] = Key,
                        ["Sure:Policies:DealTerms:Version"] = "v1",
                        ["Sure:Policies:DealTerms:Url"] = "https://terms.example/v1",
                        ["Sure:ReservationMinutes"] = "30"
                    }).Build();
                Service = new OrderService(db, Configuration, Clock,
                    new SellerReadinessEvaluator(), new FakePhotoReader(),
                    new QuoteValidationService(Configuration, Clock));
            }

            public OrderService CreateService(
                IQuoteValidationService quoteValidator,
                IProductPhotoReader? photoReader = null)
            {
                IProductPhotoReader photos = photoReader ?? new FakePhotoReader();
                return new OrderService(Db, Configuration, Clock,
                    new SellerReadinessEvaluator(), photos, quoteValidator);
            }

            public SureDbContext NewContext()
            {
                return new SureDbContext(_options);
            }

            public static async Task<Fixture> CreateAsync(bool commitSeed = false)
            {
                string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")
                    ?? throw new InvalidOperationException("Set ConnectionStrings__Sure.");
                DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(connection).Options;
                Fixture fixture = new Fixture(
                    new SureDbContext(options), options, connection, commitSeed);
                try
                {
                    fixture._transaction = await fixture.Db.Database.BeginTransactionAsync();
                    fixture.Db.Users.AddRange(
                        fixture.MakeUser(fixture.SellerId, "verified"),
                        fixture.MakeUser(fixture.BuyerId, "not_started"),
                        fixture.MakeUser(fixture.StrangerId, "not_started"));
                    fixture.Db.SellerBankAccounts.Add(new SellerBankAccount
                    {
                        Id = Guid.NewGuid(),
                        UserId = fixture.SellerId,
                        BankCode = "test",
                        AccountHolderName = "Test Seller",
                        AccountReference = Guid.NewGuid().ToString(),
                        AccountLast4 = "1234",
                        VerificationStatus = "verified",
                        VerifiedAt = Now,
                        IsActive = true,
                        CreatedAt = Now,
                        UpdatedAt = Now
                    });
                    fixture.Db.Products.Add(new Product
                    {
                        Id = fixture.ProductId,
                        SellerId = fixture.SellerId,
                        ShareToken = Guid.NewGuid().ToString("N"),
                        Status = "active",
                        Title = "Original title",
                        Description = "A description",
                        Condition = "good",
                        HasDefects = false,
                        ItemPriceMinor = 10000,
                        ShippingFeeMinor = 100,
                        Currency = "THB",
                        Revision = 1,
                        InspectionHours = 24,
                        CreatedAt = Now,
                        UpdatedAt = Now
                    });
                    fixture.Db.ProductPhotos.Add(new ProductPhoto
                    {
                        Id = Guid.NewGuid(),
                        ProductId = fixture.ProductId,
                        StorageKey = "immutable-key",
                        SortOrder = 0,
                        CreatedAt = Now,
                        UpdatedAt = Now
                    });
                    await fixture.Db.SaveChangesAsync();
                    fixture.Db.ChangeTracker.Clear();
                    if (commitSeed)
                    {
                        await fixture._transaction.CommitAsync();
                        await fixture._transaction.DisposeAsync();
                        fixture._transaction = null;
                    }

                    return fixture;
                }
                catch
                {
                    await fixture.DisposeAsync();
                    throw;
                }
            }

            public CreateOrderRequest Request()
            {
                QuoteTokenPayload payload = new QuoteTokenPayload(
                    ProductId, 1, 10000, 100, 100, 0, 10200, 10100, "THB",
                    24, "v1", Now.AddMinutes(5));
                return new CreateOrderRequest
                {
                    QuoteToken = new QuoteTokenSigner(Key).Sign(payload),
                    AgreementAccepted = true,
                    Recipient = new RecipientRequest
                    {
                        Name = " Buyer ",
                        PhoneNumber = "0812345678",
                        Address = "10 Old road Bangkok"
                    }
                };
            }

            private User MakeUser(Guid id, string sellerStatus)
            {
                return new User
                {
                    Id = id,
                    AuthSubject = id.ToString(),
                    PhoneE164 = "+668" + (BitConverter.ToUInt32(id.ToByteArray()) % 100000000).ToString("D8"),
                    PhoneVerifiedAt = Now,
                    DisplayName = "Test seller",
                    AccountStatus = "active",
                    SellerStatus = sellerStatus,
                    TermsVersion = "v1",
                    TermsAcceptedAt = Now,
                    PrivacyNoticeVersion = "v1",
                    PrivacyNoticeShownAt = Now,
                    CreatedAt = Now,
                    UpdatedAt = Now
                };
            }

            public async ValueTask DisposeAsync()
            {
                if (_transaction != null)
                {
                    await _transaction.RollbackAsync();
                    await _transaction.DisposeAsync();
                }

                if (_committedSeed)
                {
                    await Db.ProductPhotos.Where(photo => photo.ProductId == ProductId)
                        .ExecuteDeleteAsync();
                    await Db.Products.Where(product => product.Id == ProductId)
                        .ExecuteDeleteAsync();
                    await Db.SellerBankAccounts.Where(account => account.UserId == SellerId)
                        .ExecuteDeleteAsync();
                    await Db.Users.Where(user => user.Id == SellerId ||
                        user.Id == BuyerId || user.Id == StrangerId).ExecuteDeleteAsync();
                }

                await Db.DisposeAsync();
            }
        }

        private sealed class FixedClock : TimeProvider
        {
            public DateTimeOffset UtcNow { get; set; }

            public override DateTimeOffset GetUtcNow()
            {
                return UtcNow;
            }
        }

        private sealed class AdvancingQuoteValidator : IQuoteValidationService
        {
            private readonly IQuoteValidationService _actual;
            private readonly FixedClock _clock;

            public AdvancingQuoteValidator(IQuoteValidationService actual, FixedClock clock)
            {
                _actual = actual;
                _clock = clock;
            }

            public QuoteTokenPayload VerifyForCheckout(string token)
            {
                QuoteTokenPayload result = _actual.VerifyForCheckout(token);
                _clock.UtcNow = Now.AddMinutes(6);
                return result;
            }

            public QuoteTokenPayload Validate(string token)
            {
                return _actual.Validate(token);
            }
        }

        private sealed class FakePhotoReader : IProductPhotoReader
        {
            public string GetReadUrl(string immutableStorageKey)
            {
                return "https://photos.example/" + immutableStorageKey;
            }
        }
    }
}
