using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using SkiaSharp;
using Sure.Api.Contracts;
using Sure.Api.Development.Fixtures;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Members;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Development.Fixtures
{
    public sealed class DevelopmentFixtureSeederTests
    {
        [Theory]
        [InlineData("Development", true, true, true)]
        [InlineData("Development", true, false, false)]
        [InlineData("Development", false, true, false)]
        [InlineData("Production", true, true, false)]
        public void AddDevelopmentFixtures_RegistersHostedStartupOnlyWithExplicitDevelopmentOptIn(
            string environmentName, bool enabled, bool seedOnStartup, bool shouldRegister)
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddConfiguration(Configuration(enabled))
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:DevelopmentFixtures:SeedOnStartup"] = seedOnStartup.ToString()
                }).Build();
            using ServiceProvider provider = Services(environmentName, configuration,
                "Host=127.0.0.1;Port=1;Database=nonexistent",
                "tests/Sure.Api.Tests/Development/Fixtures/unused").BuildServiceProvider();

            Assert.Equal(shouldRegister ? 1 : 0,
                provider.GetServices<IHostedService>().Count());
        }

        [Theory]
        [InlineData(null, "tests/Sure.Api.Tests/Development/Fixtures/unused",
            "ConnectionStrings:Sure")]
        [InlineData("Host=127.0.0.1;Port=1;Database=nonexistent", null,
            "Sure:PhotoStorageRoot")]
        [InlineData("not-a-connection-string",
            "tests/Sure.Api.Tests/Development/Fixtures/unused",
            "valid ConnectionStrings:Sure")]
        public async Task HostedStartup_WithMissingOrInvalidPrerequisite_FailsBeforeDatabase(
            string? connection, string? photoRoot, string expectedMessage)
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddConfiguration(Configuration(true))
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:DevelopmentFixtures:SeedOnStartup"] = "true",
                    ["ConnectionStrings:Sure"] = connection,
                    ["Sure:PhotoStorageRoot"] = photoRoot
                }).Build();
            using ServiceProvider provider = Services("Development", configuration,
                "Host=127.0.0.1;Port=1;Database=nonexistent",
                "tests/Sure.Api.Tests/Development/Fixtures/unused").BuildServiceProvider();

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
                async () =>
                {
                    await Assert.Single(provider.GetServices<IHostedService>())
                        .StartAsync(CancellationToken.None);
                });
            Assert.Contains(expectedMessage, error.Message);
        }

        [Fact]
        public async Task HostedStartup_WhenDatabaseIsUnavailable_FailsInsteadOfReportingSuccess()
        {
            string connection = "Host=127.0.0.1;Port=1;Database=nonexistent;" +
                "Username=test;Password=test";
            IConfiguration configuration = new ConfigurationBuilder()
                .AddConfiguration(Configuration(true))
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:DevelopmentFixtures:SeedOnStartup"] = "true",
                    ["ConnectionStrings:Sure"] = connection
                }).Build();
            using ServiceProvider provider = Services("Development", configuration,
                connection, "tests/Sure.Api.Tests/Development/Fixtures/unused")
                .BuildServiceProvider();

            await Assert.ThrowsAsync<NpgsqlException>(async () =>
            {
                await Assert.Single(provider.GetServices<IHostedService>())
                    .StartAsync(CancellationToken.None);
            });
        }

        [Fact]
        public void AddDevelopmentFixtures_WhenEnabledWithoutDatabaseOrPhotoRoot_RegistersExplicitSeederOnly()
        {
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:DevelopmentFixtures:Enabled"] = "true"
                }).Build();
            using ServiceProvider provider = Services("Development", configuration,
                "Host=127.0.0.1;Port=1;Database=nonexistent",
                "tests/Sure.Api.Tests/Development/Fixtures/unused").BuildServiceProvider();

            Assert.Empty(provider.GetServices<IHostedService>());
            using IServiceScope scope = provider.CreateScope();
            Assert.NotNull(scope.ServiceProvider
                .GetRequiredService<DevelopmentFixtureSeeder>());
        }

        [Fact]
        public async Task SeedAsync_OutsideDevelopmentOrWithoutOptIn_DoesNotTouchDatabaseOrFiles()
        {
            string root = Path.Combine("tests", "Sure.Api.Tests", "Development",
                "Fixtures", "disabled-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string environmentName in new[] { "Production", "Development" })
                {
                    IConfiguration configuration = new ConfigurationBuilder()
                        .AddConfiguration(Configuration(environmentName == "Production"))
                        .AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Sure:DevelopmentFixtures:SeedOnStartup"] = "true"
                        }).Build();
                    using ServiceProvider provider = Services(environmentName, configuration,
                        "Host=127.0.0.1;Port=1;Database=nonexistent", root).BuildServiceProvider();
                    Assert.Empty(provider.GetServices<IHostedService>());
                    await using AsyncServiceScope testScope = provider.CreateAsyncScope();
                    await testScope.ServiceProvider
                        .GetRequiredService<DevelopmentFixtureSeeder>()
                        .SeedAsync(CancellationToken.None);
                }

                IConfiguration disabled = Configuration(false);
                using ServiceProvider disabledProvider = Services("Development", disabled,
                    "Host=127.0.0.1;Port=1;Database=nonexistent", root).BuildServiceProvider();
                Assert.Empty(disabledProvider.GetServices<IHostedService>());
                await using AsyncServiceScope scope = disabledProvider.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<DevelopmentFixtureSeeder>()
                    .SeedAsync(CancellationToken.None);
                Assert.False(Directory.Exists(root));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [PostgreSqlFact]
        public async Task HostedStartup_WithExplicitDevelopmentOptIn_SeedsFreshDatabaseOnce()
        {
            NpgsqlConnectionStringBuilder admin = new NpgsqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("ConnectionStrings__Sure"));
            string databaseName = "sure_fixture_startup_" + Guid.NewGuid().ToString("N");
            string photoRoot = Path.Combine("tests", "Sure.Api.Tests", "Development",
                "Fixtures", "startup-photos-" + Guid.NewGuid().ToString("N"));
            admin.Database = "postgres";
            try
            {
                await using (NpgsqlConnection connection = new NpgsqlConnection(admin.ConnectionString))
                {
                    await connection.OpenAsync();
                    await using NpgsqlCommand create = new NpgsqlCommand(
                        "CREATE DATABASE " + databaseName, connection);
                    await create.ExecuteNonQueryAsync();
                }

                admin.Database = databaseName;
                string connectionString = admin.ConnectionString;
                DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(connectionString).Options;
                await using (SureDbContext database = new SureDbContext(options))
                {
                    await database.Database.MigrateAsync();
                }

                IConfiguration optedIn = new ConfigurationBuilder()
                    .AddConfiguration(Configuration(true))
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Sure:DevelopmentFixtures:SeedOnStartup"] = "true",
                        ["ConnectionStrings:Sure"] = connectionString,
                        ["Sure:PhotoStorageRoot"] = photoRoot
                    }).Build();
                using ServiceProvider production = Services("Production", optedIn,
                    connectionString, photoRoot).BuildServiceProvider();
                Assert.Empty(production.GetServices<IHostedService>());
                await SeedAsync(production);
                await using (SureDbContext empty = new SureDbContext(options))
                {
                    Assert.Empty(await empty.Users.ToArrayAsync());
                }

                HostApplicationBuilder builder = Host.CreateApplicationBuilder(
                    new HostApplicationBuilderSettings
                    {
                        EnvironmentName = Environments.Development,
                        DisableDefaults = true
                    });
                builder.Configuration.AddConfiguration(optedIn);
                builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
                builder.Services.Configure<HostOptions>(options =>
                {
                    options.ServicesStartConcurrently = true;
                });
                builder.Services.AddDbContext<SureDbContext>(databaseOptions =>
                {
                    databaseOptions.UseNpgsql(connectionString);
                });
                builder.Services.AddScoped<IProductPhotoStorage>(provider =>
                {
                    return new FileSystemProductPhotoStorage(photoRoot);
                });
                builder.Services.AddHostedService<FixtureServerProbe>();
                builder.Services.AddDevelopmentFixtures(
                    builder.Configuration, builder.Environment);
                using IHost host = builder.Build();
                await host.StartAsync();

                await using SureDbContext inspection = new SureDbContext(options);
                Assert.Equal(2, await inspection.Users.CountAsync());
                Assert.Equal(8, await inspection.Orders.CountAsync());
                Assert.Equal(11, await inspection.Products.CountAsync());
                Assert.Equal(16, await inspection.ProductPhotos.CountAsync());
                Assert.Equal(16, Directory.EnumerateFiles(photoRoot).Count());
                Assert.False(await inspection.Users.AnyAsync(user =>
                    user.PhoneE164 == "+66900000003"));

                Guid activeId = Guid.Parse("df170006-aaaa-4000-8000-000000000001");
                Guid soldId = Guid.Parse("df170006-aaaa-4000-8000-000000000002");
                Guid visualOrderId = Guid.Parse("df170008-aaaa-4000-8000-000000000001");
                Product active = await inspection.Products.SingleAsync(item => item.Id == activeId);
                Product sold = await inspection.Products.SingleAsync(item => item.Id == soldId);
                Assert.Equal("active", active.Status);
                Assert.Equal("sold", sold.Status);
                Assert.Matches("^[0-9a-f]{48}$", active.ShareToken!);
                Assert.Matches("^[0-9a-f]{48}$", sold.ShareToken!);
                Assert.NotEqual(active.ShareToken, sold.ShareToken);
                await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
                {
                    await scope.ServiceProvider
                        .GetRequiredService<DevelopmentFixtureSeeder>()
                        .SeedAsync(CancellationToken.None);
                }

                Assert.Equal(active.ShareToken, await inspection.Products.AsNoTracking()
                    .Where(item => item.Id == activeId)
                    .Select(item => item.ShareToken).SingleAsync());
                Assert.Equal(sold.ShareToken, await inspection.Products.AsNoTracking()
                    .Where(item => item.Id == soldId)
                    .Select(item => item.ShareToken).SingleAsync());
                Assert.Equal("[DEV TEST] Generic purple phone", active.Title);
                Assert.Equal(active.Title, sold.Title);
                Assert.Equal(1_500_000, active.ItemPriceMinor);
                Assert.Equal(10_000, active.ShippingFeeMinor);
                Assert.True(active.HasDefects);
                Assert.False(string.IsNullOrWhiteSpace(active.DefectsDescription));
                SellerBankAccount bank = await inspection.SellerBankAccounts.SingleAsync();
                User seller = await inspection.Users.SingleAsync(user =>
                    user.Id == DevelopmentFixtureSeeder.SellerId);
                Assert.True(new SellerReadinessEvaluator().Evaluate(seller, bank)
                    .CanAcceptPayment);

                ProductPhoto[] activePhotos = await inspection.ProductPhotos
                    .Where(photo => photo.ProductId == activeId)
                    .OrderBy(photo => photo.SortOrder).ToArrayAsync();
                ProductPhoto[] soldPhotos = await inspection.ProductPhotos
                    .Where(photo => photo.ProductId == soldId)
                    .OrderBy(photo => photo.SortOrder).ToArrayAsync();
                Assert.Equal(3, activePhotos.Length);
                Assert.Equal(3, soldPhotos.Length);
                Assert.True(activePhotos[2].IsDefect);
                Assert.True(soldPhotos[2].IsDefect);
                string[] imageHashes = new string[3];
                for (int index = 0; index < 3; index++)
                {
                    Assert.NotEqual(activePhotos[index].StorageKey, soldPhotos[index].StorageKey);
                    byte[] current = await File.ReadAllBytesAsync(
                        Path.Combine(photoRoot, activePhotos[index].StorageKey));
                    byte[] evidence = await File.ReadAllBytesAsync(
                        Path.Combine(photoRoot, soldPhotos[index].StorageKey));
                    Assert.Equal(current, evidence);
                    using SKBitmap bitmap = SKBitmap.Decode(current);
                    Assert.NotNull(bitmap);
                    Assert.True(bitmap.Width >= 320);
                    Assert.True(bitmap.Height >= 320);
                    imageHashes[index] = Convert.ToHexString(SHA256.HashData(current));
                }

                Assert.Equal(3, imageHashes.Distinct().Count());
                FileSystemProductPhotoStorage photos =
                    new FileSystemProductPhotoStorage(photoRoot);
                QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();
                SellerReadinessEvaluator readiness = new SellerReadinessEvaluator();
                ProductService products = new ProductService(inspection, optedIn,
                    TimeProvider.System, calculator, readiness, photos, photos);
                ProductListResponse latestProducts = await products.ListAsync(
                    DevelopmentFixtureSeeder.SellerId, "active", 20, null,
                    CancellationToken.None);
                Assert.Equal(activeId, latestProducts.Items[0].Id);
                ProductListResponse physicalPage = await products.ListAsync(
                    DevelopmentFixtureSeeder.SellerId, null, 1, null,
                    CancellationToken.None, "physical");
                Assert.Single(physicalPage.Items);
                Assert.Equal("physical", physicalPage.Items[0].ProductType);
                Assert.NotNull(physicalPage.NextCursor);
                ProductListResponse nextPhysicalPage = await products.ListAsync(
                    DevelopmentFixtureSeeder.SellerId, null, 1, physicalPage.NextCursor,
                    CancellationToken.None, "physical");
                Assert.Single(nextPhysicalPage.Items);
                Assert.NotEqual(physicalPage.Items[0].Id, nextPhysicalPage.Items[0].Id);
                ProductListResponse digitalPage = await products.ListAsync(
                    DevelopmentFixtureSeeder.SellerId, null, 20, null,
                    CancellationToken.None, "digital");
                Assert.Empty(digitalPage.Items);
                BusinessException wrongFilter = await Assert.ThrowsAsync<BusinessException>(
                    async () => await products.ListAsync(DevelopmentFixtureSeeder.SellerId,
                        null, 1, physicalPage.NextCursor, CancellationToken.None, "digital"));
                Assert.Equal(ApiErrorCode.RequestValidationFailed, wrongFilter.Code);
                BusinessException invalidType = await Assert.ThrowsAsync<BusinessException>(
                    async () => await products.ListAsync(DevelopmentFixtureSeeder.SellerId,
                        null, 20, null, CancellationToken.None, "unknown"));
                Assert.Equal(ApiErrorCode.RequestValidationFailed, invalidType.Code);
                Assert.Equal(photos.GetReadUrl(activePhotos[0].StorageKey),
                    latestProducts.Items[0].CoverPhotoUrl);
                OrderService orders = new OrderService(inspection, optedIn,
                    TimeProvider.System, readiness, photos,
                    new QuoteValidationService(optedIn, TimeProvider.System));
                OrderListResponse latestOrders = await orders.ListAsync(
                    DevelopmentFixtureSeeder.BuyerId, "buyer", null, 20, null,
                    CancellationToken.None);
                Assert.Equal(visualOrderId, latestOrders.Items[0].Id);
                OrderResponse detail = await orders.GetByIdAsync(
                    DevelopmentFixtureSeeder.BuyerId, visualOrderId,
                    CancellationToken.None);
                Assert.Equal("inspection", detail.Status);
                Assert.Equal(soldId, detail.ProductId);
                Assert.Equal(1_500_000, detail.Agreement.Amounts.ItemPriceMinor);
                Assert.Equal(10_000, detail.Agreement.Amounts.ShippingFeeMinor);
                Assert.Equal(30_000, detail.Agreement.Amounts.BuyerFeeMinor);
                Assert.NotNull(detail.Shipment.DeliveredAt);
                Assert.NotNull(detail.Payment?.AppliedAt);
                Assert.Null(detail.Payout);
                OrderAgreement agreement = await inspection.OrderAgreements
                    .SingleAsync(item => item.OrderId == visualOrderId);
                using JsonDocument snapshot = JsonDocument.Parse(agreement.ProductSnapshot);
                JsonElement[] snapshotPhotos = snapshot.RootElement
                    .GetProperty("photos").EnumerateArray().ToArray();
                Assert.Equal(3, snapshotPhotos.Length);
                for (int index = 0; index < 3; index++)
                {
                    Assert.Equal(soldPhotos[index].StorageKey,
                        snapshotPhotos[index].GetProperty("storageKey").GetString());
                }

                inspection.ProductPhotos.RemoveRange(activePhotos);
                inspection.Products.Remove(active);
                await inspection.SaveChangesAsync();
                await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
                {
                    await scope.ServiceProvider
                        .GetRequiredService<DevelopmentFixtureSeeder>()
                        .SeedAsync(CancellationToken.None);
                }

                string? newlyInsertedToken = await inspection.Products.AsNoTracking()
                    .Where(item => item.Id == activeId)
                    .Select(item => item.ShareToken).SingleAsync();
                Assert.Matches("^[0-9a-f]{48}$", newlyInsertedToken!);
                Assert.NotEqual(active.ShareToken, newlyInsertedToken);
                await host.StopAsync();
            }
            finally
            {
                admin.Database = "postgres";
                await using (NpgsqlConnection connection = new NpgsqlConnection(admin.ConnectionString))
                {
                    await connection.OpenAsync();
                    await using NpgsqlCommand drop = new NpgsqlCommand(
                        "DROP DATABASE IF EXISTS " + databaseName + " WITH (FORCE)", connection);
                    await drop.ExecuteNonQueryAsync();
                }

                if (Directory.Exists(photoRoot))
                {
                    foreach (string file in Directory.EnumerateFiles(photoRoot))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }

                    Directory.Delete(photoRoot, true);
                }
            }
        }

        [Fact]
        public async Task SeedAsync_WhenTestCarrierClaimsVerifiedDelivery_RejectsBeforeDatabase()
        {
            IConfiguration unsafeConfiguration = new ConfigurationBuilder()
                .AddConfiguration(Configuration(true))
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:Carriers:0:DeliveryTrackingSupported"] = "true"
                }).Build();
            using ServiceProvider provider = Services("Development", unsafeConfiguration,
                "Host=127.0.0.1;Port=1;Database=nonexistent",
                "tests/Sure.Api.Tests/Development/Fixtures/unsafe-carrier").BuildServiceProvider();

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
                async () =>
                {
                    await SeedAsync(provider);
                });
            Assert.Contains("non-tracking TEST carrier", error.Message);
        }

        [PostgreSqlFact]
        public async Task SeedAsync_TwiceAndConcurrently_PreservesRealEditsAndCoherentEvidence()
        {
            NpgsqlConnectionStringBuilder admin = new NpgsqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("ConnectionStrings__Sure"));
            string testDatabase = "sure_fixture_" + Guid.NewGuid().ToString("N");
            string root = Path.Combine("tests", "Sure.Api.Tests", "Development",
                "Fixtures", "photos-" + Guid.NewGuid().ToString("N"));
            admin.Database = "postgres";
            try
            {
                await using (NpgsqlConnection connection = new NpgsqlConnection(admin.ConnectionString))
                {
                    await connection.OpenAsync();
                    await using NpgsqlCommand create = new NpgsqlCommand(
                        "CREATE DATABASE " + testDatabase, connection);
                    await create.ExecuteNonQueryAsync();
                }

                admin.Database = testDatabase;
                string connectionString = admin.ConnectionString;
                DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(connectionString).Options;
                await using (SureDbContext database = new SureDbContext(options))
                {
                    await database.Database.MigrateAsync();
                }

                IConfiguration enabled = Configuration(true);
                string blockedRoot = root + "-blocked";
                try
                {
                    File.WriteAllText(blockedRoot, "not a directory");
                    using ServiceProvider blocked = Services("Development", enabled,
                        connectionString, blockedRoot).BuildServiceProvider();
                    await Assert.ThrowsAnyAsync<IOException>(async () =>
                    {
                        await SeedAsync(blocked);
                    });
                    await using SureDbContext rolledBack = new SureDbContext(options);
                    Assert.Empty(await rolledBack.Users.ToArrayAsync());
                    Assert.Empty(await rolledBack.Products.ToArrayAsync());
                    Assert.Empty(await rolledBack.SellerBankAccounts.ToArrayAsync());
                }
                finally
                {
                    File.Delete(blockedRoot);
                }

                using ServiceProvider first = Services("Development", enabled,
                    connectionString, root).BuildServiceProvider();
                using ServiceProvider second = Services("Development", enabled,
                    connectionString, root).BuildServiceProvider();
                Assert.Empty(first.GetServices<IHostedService>());
                await Task.WhenAll(
                    SeedAsync(first),
                    SeedAsync(second));
                await SeedAsync(first);

                string shareToken;
                await using (SureDbContext database = new SureDbContext(options))
                {
                    Assert.Equal(2, await database.Users.CountAsync());
                    Assert.False(await database.Users.AnyAsync(user =>
                        user.PhoneE164 == "+66900000003"));
                    User seller = await database.Users.SingleAsync(user =>
                        user.PhoneE164 == "+66900000002");
                    User buyer = await database.Users.SingleAsync(user =>
                        user.PhoneE164 == "+66900000001");
                    Assert.Equal("verified", seller.SellerStatus);
                    SellerBankAccount bank = await database.SellerBankAccounts.SingleAsync();
                    Assert.Equal(seller.Id, bank.UserId);
                    Assert.Equal("verified", bank.VerificationStatus);
                    Assert.True(bank.IsActive);
                    Assert.StartsWith("dev-fixture-token:", bank.AccountReference);
                    Assert.True(new SellerReadinessEvaluator().Evaluate(seller, bank)
                        .CanAcceptPayment);
                    MemberReadService memberReader = new MemberReadService(
                        database, new SellerReadinessEvaluator(),
                        new DashboardSnapshotReader(new FileSystemProductPhotoStorage(root)));
                    Assert.True((await memberReader.GetMemberAsync(
                        seller.Id, CancellationToken.None)).SellerReadiness.CanAcceptPayment);

                    Order[] orders = await database.Orders.OrderBy(order => order.OrderNumber)
                        .ToArrayAsync();
                    Assert.Equal(8, orders.Length);
                    Order[] originalOrders = orders.Where(order =>
                        order.OrderNumber.StartsWith("[DEV TEST] SUR-",
                            StringComparison.Ordinal)).ToArray();
                    Assert.Equal(7, originalOrders.Length);
                    Assert.Equal(7, originalOrders.Select(order =>
                        order.Status).Distinct().Count());
                    Order awaitingPayment = orders.Single(order =>
                        order.Status == "awaiting_payment");
                    Assert.InRange(awaitingPayment.ReservationExpiresAt!.Value,
                        DateTimeOffset.UtcNow.AddMinutes(29),
                        DateTimeOffset.UtcNow.AddMinutes(31));
                    Assert.All(orders, order =>
                    {
                        Assert.Equal(buyer.Id, order.BuyerId);
                        Assert.StartsWith("[DEV TEST]", order.OrderNumber);
                    });
                    Assert.Equal(8, await database.OrderAgreements.CountAsync());
                    Assert.Equal(8, await database.OrderShipments.CountAsync());
                    Assert.Equal(11, await database.Products.CountAsync());
                    Assert.Equal(16, await database.ProductPhotos.CountAsync());
                    Product listed = await database.Products.SingleAsync(product =>
                        product.Id == Guid.Parse(
                            "df170002-aaaa-4000-8000-000000000002"));
                    shareToken = listed.ShareToken!;
                    Assert.Matches("^[0-9a-f]{48}$", shareToken);
                    Assert.Equal(1, await database.OrderIssues.CountAsync());
                    Assert.Equal(6, await database.Payments.CountAsync());
                    Assert.Empty(await database.Payouts.ToArrayAsync());
                    foreach (Order order in orders)
                    {
                        Product product = await database.Products.SingleAsync(item =>
                            item.Id == order.ProductId);
                        OrderAgreement agreement = await database.OrderAgreements.SingleAsync(
                            item => item.OrderId == order.Id);
                        OrderShipment shipment = await database.OrderShipments.SingleAsync(
                            item => item.OrderId == order.Id);
                        Assert.Equal(agreement.ProductRevision, product.Revision);
                        Assert.Equal(order.Id, shipment.OrderId);
                        Assert.Equal("+66900000001", shipment.RecipientPhoneE164);
                        if (shipment.DeliveredAt != null)
                        {
                            Assert.StartsWith("[DEV TEST] SIMULATED DELIVERY",
                                shipment.TrackingNumber);
                            Assert.Equal("other", shipment.Carrier);
                        }

                        using JsonDocument snapshot = JsonDocument.Parse(agreement.ProductSnapshot);
                        Assert.Equal(product.Title, snapshot.RootElement
                            .GetProperty("title").GetString());
                        foreach (JsonElement photo in snapshot.RootElement
                                     .GetProperty("photos").EnumerateArray())
                        {
                            string key = photo.GetProperty("storageKey").GetString()!;
                            Assert.True(File.Exists(Path.Combine(root, key)));
                            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(root, key));
                            if (order.OrderNumber.StartsWith("[DEV TEST] SUR-",
                                    StringComparison.Ordinal))
                            {
                                Assert.Equal(Convert.FromBase64String(
                                    "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg=="),
                                    bytes);
                            }
                            else
                            {
                                using SKBitmap picture = SKBitmap.Decode(bytes);
                                Assert.NotNull(picture);
                                Assert.True(picture.Width >= 320);
                            }
                        }
                    }

                    foreach (Payment payment in await database.Payments.ToArrayAsync())
                    {
                        Assert.Equal("DEV TEST fixture (not a payment provider)",
                            payment.Provider);
                        Assert.StartsWith("[DEV TEST] SYNTHETIC RECEIPT",
                            payment.ProviderPaymentId);
                        Assert.Equal("succeeded", payment.Status);
                        Assert.NotNull(payment.PaidAt);
                        Assert.NotNull(payment.AppliedAt);
                    }

                    Order inspection = originalOrders.Single(order =>
                        order.Status == "inspection");
                    OrderShipment delivered = await database.OrderShipments.SingleAsync(
                        shipment => shipment.OrderId == inspection.Id);
                    Assert.NotNull(delivered.DeliveredAt);
                    Assert.True(delivered.DeliveredAt > inspection.CreatedAt);
                    Product edited = await database.Products.SingleAsync(item =>
                        item.Id == inspection.ProductId);
                    edited.Title = "[DEV TEST] Locally edited";
                    ProductPhoto oldPhoto = await database.ProductPhotos.SingleAsync(photo =>
                        photo.ProductId == edited.Id && photo.SortOrder == 0);
                    database.ProductPhotos.Remove(oldPhoto);
                    Product visualActive = await database.Products.SingleAsync(item =>
                        item.Id == Guid.Parse(
                            "df170006-aaaa-4000-8000-000000000001"));
                    visualActive.Title = "[DEV TEST] Generic purple phone - locally edited";
                    ProductPhoto visualCover = await database.ProductPhotos.SingleAsync(
                        photo => photo.ProductId == Guid.Parse(
                            "df170006-aaaa-4000-8000-000000000002") &&
                            photo.SortOrder == 0);
                    database.ProductPhotos.Remove(visualCover);
                    await database.SaveChangesAsync();
                }

                await SeedAsync(second);
                await using (SureDbContext verify = new SureDbContext(options))
                {
                    Assert.Equal("[DEV TEST] Locally edited",
                        await verify.Products.Where(item => item.Id ==
                                (verify.Orders.Where(order => order.Status == "inspection")
                                    .Select(order => order.ProductId).Single()))
                            .Select(item => item.Title).SingleAsync());
                    Assert.Equal(8, await verify.Orders.CountAsync());
                    Assert.Equal(6, await verify.Payments.CountAsync());
                    Assert.Equal(14, await verify.ProductPhotos.CountAsync());
                    Assert.Equal("[DEV TEST] Generic purple phone - locally edited",
                        await verify.Products.Where(item => item.Id == Guid.Parse(
                                "df170006-aaaa-4000-8000-000000000001"))
                            .Select(item => item.Title).SingleAsync());
                    Assert.Equal(shareToken, await verify.Products
                        .Where(product => product.Id == Guid.Parse(
                            "df170002-aaaa-4000-8000-000000000002"))
                        .Select(product => product.ShareToken).SingleAsync());

                    Order inspected = await verify.Orders.SingleAsync(order =>
                        order.OrderNumber == "[DEV TEST] SUR-004");
                    FileSystemProductPhotoStorage storage =
                        new FileSystemProductPhotoStorage(root);
                    OrderService service = new OrderService(verify, enabled,
                        TimeProvider.System, new SellerReadinessEvaluator(),
                        storage, new QuoteValidationService(enabled, TimeProvider.System));
                    OrderResponse buyerView = await service.GetByIdAsync(
                        DevelopmentFixtureSeeder.BuyerId, inspected.Id, CancellationToken.None);
                    OrderResponse sellerView = await service.GetByIdAsync(
                        DevelopmentFixtureSeeder.SellerId, inspected.Id, CancellationToken.None);
                    Assert.Equal("buyer", buyerView.ViewerRole);
                    Assert.Equal("seller", sellerView.ViewerRole);
                    Assert.Equal("[DEV TEST] inspection product", buyerView.Agreement.Product.Title);
                    Assert.StartsWith("/photos/", buyerView.Agreement.Product.Photos[0].Url);
                    Assert.True(File.Exists(Path.Combine(root,
                        buyerView.Agreement.Product.Photos[0].Url["/photos/".Length..])));
                    OrderResponse visualOrder = await service.GetByIdAsync(
                        DevelopmentFixtureSeeder.BuyerId,
                        Guid.Parse("df170008-aaaa-4000-8000-000000000001"),
                        CancellationToken.None);
                    Assert.Equal("[DEV TEST] Generic purple phone",
                        visualOrder.Agreement.Product.Title);
                    Assert.Equal(3, visualOrder.Agreement.Product.Photos.Length);
                    string preservedKey = visualOrder.Agreement.Product.Photos[0].Url
                        ["/photos/".Length..];
                    Assert.True(File.Exists(Path.Combine(root, preservedKey)));
                    using SKBitmap preserved = SKBitmap.Decode(
                        await File.ReadAllBytesAsync(Path.Combine(root, preservedKey)));
                    Assert.NotNull(preserved);
                    Assert.True(preserved.Width >= 320);

                    Guid strangerId = Guid.NewGuid();
                    verify.Users.Add(new User
                    {
                        Id = strangerId,
                        AuthSubject = "unrelated-fixture-test-" + strangerId,
                        PhoneE164 = "+668" + (BitConverter.ToUInt32(
                            strangerId.ToByteArray()) % 100000000).ToString("D8"),
                        PhoneVerifiedAt = DateTimeOffset.UtcNow,
                        DisplayName = "Unrelated test member",
                        AccountStatus = "active",
                        SellerStatus = "not_started",
                        TermsVersion = "dev-v1",
                        TermsAcceptedAt = DateTimeOffset.UtcNow,
                        PrivacyNoticeVersion = "dev-v1",
                        PrivacyNoticeShownAt = DateTimeOffset.UtcNow,
                        CreatedAt = DateTimeOffset.UtcNow,
                        UpdatedAt = DateTimeOffset.UtcNow
                    });
                    await verify.SaveChangesAsync();
                    BusinessException denied = await Assert.ThrowsAsync<BusinessException>(
                        async () =>
                        {
                            await service.GetByIdAsync(
                                strangerId, inspected.Id, CancellationToken.None);
                        });
                    Assert.Equal(ApiErrorCode.OrderNotFound, denied.Code);
                }
            }
            finally
            {
                admin.Database = "postgres";
                await using (NpgsqlConnection connection = new NpgsqlConnection(admin.ConnectionString))
                {
                    await connection.OpenAsync();
                    await using NpgsqlCommand drop = new NpgsqlCommand(
                        "DROP DATABASE IF EXISTS " + testDatabase + " WITH (FORCE)", connection);
                    await drop.ExecuteNonQueryAsync();
                }

                if (Directory.Exists(root))
                {
                    foreach (string file in Directory.EnumerateFiles(root))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }

                    Directory.Delete(root, true);
                }
            }
        }

        private static async Task SeedAsync(ServiceProvider provider)
        {
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DevelopmentFixtureSeeder>()
                .SeedAsync(CancellationToken.None);
        }

        private static IConfiguration Configuration(bool enabled)
        {
            return new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:DevelopmentFixtures:Enabled"] = enabled.ToString(),
                    ["Sure:ReservationMinutes"] = "30",
                    ["Sure:Carriers:0:Code"] = "other",
                    ["Sure:Carriers:0:DeliveryTrackingSupported"] = "false",
                    ["Sure:PhotoStorageRoot"] = "tests/Sure.Api.Tests/Development/Fixtures/photos",
                    ["Sure:PublicBaseUrl"] = "https://localhost:7285",
                    ["Sure:QuoteSigningKey"] = Convert.ToBase64String(
                        System.Text.Encoding.UTF8.GetBytes(
                            "development-fixture-test-cursor-key-32-bytes")),
                    ["Sure:Policies:Terms:Version"] = "dev-v1",
                    ["Sure:Policies:Privacy:Version"] = "dev-v1",
                    ["Sure:Policies:DealTerms:Version"] = "dev-v1",
                    ["Sure:Policies:Terms:Url"] = "https://localhost/dev-policies/terms",
                    ["Sure:Policies:Privacy:Url"] = "https://localhost/dev-policies/privacy",
                    ["Sure:Policies:DealTerms:Url"] = "https://localhost/dev-policies/deal-terms"
                }).Build();
        }

        private static ServiceCollection Services(
            string environmentName, IConfiguration configuration, string connection, string root)
        {
            ServiceCollection services = new ServiceCollection();
            services.AddSingleton<IHostEnvironment>(new TestEnvironment(environmentName));
            services.AddSingleton(configuration);
            services.AddLogging();
            services.AddSingleton<TimeProvider>(TimeProvider.System);
            services.AddDbContext<SureDbContext>(options =>
            {
                options.UseNpgsql(connection);
            });
            services.AddScoped<IProductPhotoStorage>(provider =>
            {
                return new FileSystemProductPhotoStorage(root);
            });
            services.AddDevelopmentFixtures(configuration,
                new TestEnvironment(environmentName));
            return services;
        }

        private sealed class FixtureServerProbe : IHostedService
        {
            private readonly IServiceScopeFactory _scopes;

            public FixtureServerProbe(IServiceScopeFactory scopes)
            {
                _scopes = scopes;
            }

            public async Task StartAsync(CancellationToken cancellationToken)
            {
                await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
                SureDbContext database =
                    scope.ServiceProvider.GetRequiredService<SureDbContext>();
                if (!await database.Users.AnyAsync(cancellationToken))
                {
                    throw new InvalidOperationException(
                        "A hosted API service started before development fixtures.");
                }
            }

            public Task StopAsync(CancellationToken cancellationToken)
            {
                return Task.CompletedTask;
            }
        }

        private sealed class TestEnvironment : IHostEnvironment
        {
            public string EnvironmentName { get; set; }
            public string ApplicationName { get; set; } = "Sure.Api.Tests";
            public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
            public IFileProvider ContentRootFileProvider { get; set; } =
                new NullFileProvider();

            public TestEnvironment(string environmentName)
            {
                EnvironmentName = environmentName;
            }
        }
    }
}
