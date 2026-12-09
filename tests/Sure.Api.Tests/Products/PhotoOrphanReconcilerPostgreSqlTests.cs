using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Members;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Products
{
    public sealed class PhotoOrphanReconcilerPostgreSqlTests
    {
        private static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg==");

        [PostgreSqlFact]
        public async Task ReconcileAsync_WhenUploadWasInterrupted_RemovesOnlyStaleUnreferencedPhoto()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            StoredProductPhoto abandoned = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            StoredProductPhoto recent = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            fixture.Age(abandoned.StorageKey);
            await using SureDbContext database = fixture.NewContext();
            PhotoOrphanReconciler reconciler = new PhotoOrphanReconciler(
                database, fixture.Storage, TimeProvider.System);

            int deleted = await reconciler.ReconcileAsync(CancellationToken.None);

            Assert.Equal(1, deleted);
            await Assert.ThrowsAsync<BusinessException>(async () =>
            {
                await fixture.Storage.OpenReadAsync(abandoned.StorageKey, CancellationToken.None);
            });
            await using StoredProductPhotoFile retained =
                await fixture.Storage.OpenReadAsync(recent.StorageKey, CancellationToken.None);
            Assert.Equal("image/png", retained.ContentType);
        }

        [PostgreSqlFact]
        public async Task ReconcileAsync_WhenCurrentPhotoReferencesOldFile_RetainsIt()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            StoredProductPhoto file = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            fixture.Age(file.StorageKey);
            await fixture.SeedDraftAsync(file.StorageKey);
            await using SureDbContext database = fixture.NewContext();
            PhotoOrphanReconciler reconciler = new PhotoOrphanReconciler(
                database, fixture.Storage, TimeProvider.System);

            int deleted = await reconciler.ReconcileAsync(CancellationToken.None);

            Assert.Equal(0, deleted);
            await using StoredProductPhotoFile retained =
                await fixture.Storage.OpenReadAsync(file.StorageKey, CancellationToken.None);
            Assert.Equal("image/png", retained.ContentType);
        }

        [PostgreSqlFact]
        public async Task ReconcileAsync_WhenDraftPhotoDeleted_ReclaimsCommittedUnreferencedBytes()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            StoredProductPhoto file = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            fixture.Age(file.StorageKey);
            await fixture.SeedDraftAsync(file.StorageKey);
            await fixture.DeletePhotoAsync();
            await using SureDbContext database = fixture.NewContext();
            PhotoOrphanReconciler reconciler = new PhotoOrphanReconciler(
                database, fixture.Storage, TimeProvider.System);

            int deleted = await reconciler.ReconcileAsync(CancellationToken.None);

            Assert.Equal(1, deleted);
            await Assert.ThrowsAsync<BusinessException>(async () =>
            {
                await fixture.Storage.OpenReadAsync(file.StorageKey, CancellationToken.None);
            });
        }

        [PostgreSqlFact]
        public async Task ReconcileAsync_WhenAgreementReferencesDeletedPhoto_PreservesEvidenceBytes()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            StoredProductPhoto file = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            fixture.Age(file.StorageKey);
            await fixture.SeedDraftAsync(file.StorageKey, withCancelledAgreement: true);
            await fixture.DeletePhotoAsync();
            await using SureDbContext database = fixture.NewContext();
            PhotoOrphanReconciler reconciler = new PhotoOrphanReconciler(
                database, fixture.Storage, TimeProvider.System);

            int deleted = await reconciler.ReconcileAsync(CancellationToken.None);

            Assert.Equal(0, deleted);
            await using StoredProductPhotoFile retained =
                await fixture.Storage.OpenReadAsync(file.StorageKey, CancellationToken.None);
            Assert.Equal(TinyPng, await ReadAllAsync(retained.Content));
        }

        [PostgreSqlFact]
        public async Task ReconcileAsync_WhenUploadTransactionIsUnresolved_WaitsBeforeDeleting()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await using SureDbContext writer = fixture.NewContext();
            await using var upload = await writer.Database.BeginTransactionAsync();
            await writer.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_xact_lock(7381150376638)");
            StoredProductPhoto file = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            fixture.Age(file.StorageKey);
            TaskCompletionSource started = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            await using SureDbContext scanner = fixture.NewContext(new LockStartInterceptor(started));
            PhotoOrphanReconciler reconciler = new PhotoOrphanReconciler(
                scanner, fixture.Storage, TimeProvider.System);

            Task<int> scan = reconciler.ReconcileAsync(CancellationToken.None);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(scan.IsCompleted);
            await using (StoredProductPhotoFile duringUpload =
                await fixture.Storage.OpenReadAsync(file.StorageKey, CancellationToken.None))
            {
                Assert.Equal(TinyPng, await ReadAllAsync(duringUpload.Content));
            }

            await upload.RollbackAsync();
            Assert.Equal(1, await scan);
            await Assert.ThrowsAsync<BusinessException>(async () =>
            {
                await fixture.Storage.OpenReadAsync(file.StorageKey, CancellationToken.None);
            });
        }

        [PostgreSqlFact]
        public async Task ReconcileAsync_WhenOneFileIsLocked_ContinuesAndReportsFailure()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            await using Fixture fixture = await Fixture.CreateAsync();
            StoredProductPhoto first = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            StoredProductPhoto second = await fixture.Storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            fixture.Age(first.StorageKey);
            fixture.Age(second.StorageKey);
            IReadOnlyList<string> candidates = fixture.Storage.GetStaleKeys(
                TimeProvider.System.GetUtcNow().AddDays(-1));
            Assert.Equal(2, candidates.Count);
            string lockedKey = candidates[0];
            string freeKey = candidates[1];
            await using SureDbContext database = fixture.NewContext();
            PhotoOrphanReconciler reconciler = new PhotoOrphanReconciler(
                database, fixture.Storage, TimeProvider.System);

            await using (FileStream held = new FileStream(
                fixture.PathFor(lockedKey), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await Assert.ThrowsAsync<AggregateException>(async () =>
                {
                    await reconciler.ReconcileAsync(CancellationToken.None);
                });
                Assert.False(File.Exists(fixture.PathFor(freeKey)));
                Assert.True((File.GetAttributes(fixture.PathFor(lockedKey)) &
                    FileAttributes.ReadOnly) != 0);
            }

            await using StoredProductPhotoFile retained =
                await fixture.Storage.OpenReadAsync(lockedKey, CancellationToken.None);
            Assert.Equal(TinyPng, await ReadAllAsync(retained.Content));
        }

        [PostgreSqlFact]
        public async Task ReconcileAsync_WhenProductUploadHasNotCommitted_WaitsAndRetainsCommittedBytes()
        {
            await using Fixture fixture = await Fixture.CreateAsync();
            await fixture.SeedDraftAsync(null);
            CommitPauseInterceptor pause = new CommitPauseInterceptor();
            await using SureDbContext writer = fixture.NewContext(pause);
            ProductService service = new ProductService(writer, new ConfigurationBuilder().Build(),
                TimeProvider.System, new QuoteAmountsCalculator(),
                new SellerReadinessEvaluator(), fixture.Storage, fixture.Storage);
            Task<PhotoMutationResponse> uploadTask = service.UploadPhotoAsync(
                fixture.SellerId, fixture.ProductId, 1, TinyPng,
                "image/png", null, false, CancellationToken.None);
            try
            {
                await pause.WaitForCommitAsync();
                string key = Assert.Single(fixture.Storage.GetStaleKeys(
                    TimeProvider.System.GetUtcNow().AddMinutes(1)));
                fixture.Age(key);
                TaskCompletionSource started = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                await using SureDbContext scanner = fixture.NewContext(
                    new LockStartInterceptor(started));
                await scanner.Database.OpenConnectionAsync();
                int scannerPid = await scanner.Database.SqlQuery<int>(
                    $"SELECT pg_backend_pid() AS \"Value\"").SingleAsync();
                PhotoOrphanReconciler reconciler = new PhotoOrphanReconciler(
                    scanner, fixture.Storage, TimeProvider.System);

                Task<int> scan = reconciler.ReconcileAsync(CancellationToken.None);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                bool blockedOnUpload = false;
                await using (SureDbContext inspector = fixture.NewContext())
                {
                    for (int attempt = 0; attempt < 30; attempt++)
                    {
                        blockedOnUpload = await inspector.Database.SqlQuery<bool>($"""
                            SELECT EXISTS (
                                SELECT 1 FROM pg_stat_activity
                                WHERE pid = {scannerPid} AND wait_event_type = 'Lock'
                            ) AS "Value"
                            """).SingleAsync();
                        if (blockedOnUpload)
                        {
                            break;
                        }

                        await Task.Delay(50);
                    }
                }

                Assert.True(blockedOnUpload,
                    "Cleanup must wait for the in-flight product upload's advisory lock.");
                pause.Release();
                PhotoMutationResponse result = await uploadTask;
                Assert.Single(result.Photos);
                Assert.Equal(0, await scan);
                await using StoredProductPhotoFile retained =
                    await fixture.Storage.OpenReadAsync(key, CancellationToken.None);
                Assert.Equal(TinyPng, await ReadAllAsync(retained.Content));
            }
            finally
            {
                pause.Release();
                await uploadTask;
            }
        }

        private static async Task<byte[]> ReadAllAsync(Stream source)
        {
            using MemoryStream data = new MemoryStream();
            await source.CopyToAsync(data);
            return data.ToArray();
        }

        private sealed class Fixture : IAsyncDisposable
        {
            private readonly DbContextOptions<SureDbContext> _options;
            private readonly string _baseConnection;
            private readonly string _schema;
            private readonly string _testConnection;
            private readonly Guid _sellerId = Guid.NewGuid();
            private readonly Guid _buyerId = Guid.NewGuid();
            private readonly Guid _productId = Guid.NewGuid();
            private readonly Guid _photoId = Guid.NewGuid();
            private readonly Guid _orderId = Guid.NewGuid();
            private readonly string _root = Path.Combine("tests", "Sure.Api.Tests", "Products",
                "photo-reconcile-" + Guid.NewGuid().ToString("N"));

            public FileSystemProductPhotoStorage Storage { get; }
            public Guid SellerId
            {
                get
                {
                    return _sellerId;
                }
            }

            public Guid ProductId
            {
                get
                {
                    return _productId;
                }
            }

            private Fixture(string connection, string schema)
            {
                _baseConnection = connection;
                _schema = schema;
                NpgsqlConnectionStringBuilder builder = new NpgsqlConnectionStringBuilder(connection)
                {
                    SearchPath = schema,
                    Pooling = false
                };
                _testConnection = builder.ConnectionString;
                _options = new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(_testConnection).Options;
                Storage = new FileSystemProductPhotoStorage(_root);
            }

            public static async Task<Fixture> CreateAsync()
            {
                string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")
                    ?? throw new InvalidOperationException("Set ConnectionStrings__Sure.");
                string schema = "photo_reconcile_" + Guid.NewGuid().ToString("N");
                Fixture fixture = new Fixture(connection, schema);
                await using NpgsqlConnection setup = new NpgsqlConnection(connection);
                await setup.OpenAsync();
                await using NpgsqlCommand command = setup.CreateCommand();
                command.CommandText = $"CREATE SCHEMA \"{schema}\"";
                await command.ExecuteNonQueryAsync();
                foreach (string table in new[]
                {
                    "users", "products", "product_photos", "orders", "order_agreements"
                })
                {
                    command.CommandText =
                        $"CREATE TABLE \"{schema}\".\"{table}\" (LIKE public.\"{table}\" INCLUDING ALL)";
                    await command.ExecuteNonQueryAsync();
                }

                return fixture;
            }

            public SureDbContext NewContext()
            {
                return new SureDbContext(_options);
            }

            public SureDbContext NewContext(IInterceptor interceptor)
            {
                DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(_testConnection).AddInterceptors(interceptor).Options;
                return new SureDbContext(options);
            }

            public void Age(string key)
            {
                string path = PathFor(key);
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            }

            public string PathFor(string key)
            {
                return Path.Combine(Path.GetFullPath(_root), key);
            }

            public async Task SeedDraftAsync(string? storageKey, bool withCancelledAgreement = false)
            {
                await using SureDbContext database = NewContext();
                DateTimeOffset now = DateTimeOffset.UtcNow;
                database.Users.Add(MakeUser(_sellerId, now));
                database.Products.Add(new Product
                {
                    Id = _productId,
                    SellerId = _sellerId,
                    Status = "draft",
                    Currency = "THB",
                    InspectionHours = 24,
                    Revision = 1,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                if (storageKey != null)
                {
                    database.ProductPhotos.Add(new ProductPhoto
                    {
                        Id = _photoId,
                        ProductId = _productId,
                        StorageKey = storageKey,
                        SortOrder = 0,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }
                if (withCancelledAgreement)
                {
                    database.Users.Add(MakeUser(_buyerId, now));
                    database.Orders.Add(new Order
                    {
                        Id = _orderId,
                        OrderNumber = "SUR-" + _orderId.ToString("N").ToUpperInvariant(),
                        ProductId = _productId,
                        BuyerId = _buyerId,
                        Status = "cancelled",
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                    database.OrderAgreements.Add(new OrderAgreement
                    {
                        OrderId = _orderId,
                        ProductRevision = 1,
                        ProductSnapshot = "{\"photos\":[{\"storageKey\":\"" + storageKey + "\"}]}",
                        Currency = "THB",
                        ItemPriceMinor = 10000,
                        InspectionHours = 24,
                        TermsVersion = "v1",
                        AgreedAt = now
                    });
                }

                await database.SaveChangesAsync();
            }

            public async Task DeletePhotoAsync()
            {
                await using SureDbContext database = NewContext();
                IConfiguration configuration = new ConfigurationBuilder().Build();
                ProductService service = new ProductService(database, configuration,
                    TimeProvider.System, new QuoteAmountsCalculator(),
                    new SellerReadinessEvaluator(), Storage, Storage);

                PhotoMutationResponse result = await service.DeletePhotoAsync(
                    _sellerId, _productId, _photoId, 1, CancellationToken.None);

                Assert.Equal(2, result.Revision);
                Assert.Empty(result.Photos);
            }

            private static User MakeUser(Guid id, DateTimeOffset now)
            {
                return new User
                {
                    Id = id,
                    AuthSubject = id.ToString(),
                    PhoneE164 = "+668" + (BitConverter.ToUInt32(id.ToByteArray()) % 100000000).ToString("D8"),
                    PhoneVerifiedAt = now,
                    DisplayName = "Test member",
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

            public async ValueTask DisposeAsync()
            {
                await using NpgsqlConnection cleanup = new NpgsqlConnection(_baseConnection);
                await cleanup.OpenAsync();
                await using NpgsqlCommand command = cleanup.CreateCommand();
                command.CommandText = $"DROP SCHEMA \"{_schema}\" CASCADE";
                await command.ExecuteNonQueryAsync();
                if (Directory.Exists(_root))
                {
                    foreach (string path in Directory.EnumerateFiles(_root))
                    {
                        File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                    }

                    Directory.Delete(_root, true);
                }
            }
        }

        private sealed class LockStartInterceptor : DbCommandInterceptor
        {
            private readonly TaskCompletionSource _started;

            public LockStartInterceptor(TaskCompletionSource started)
            {
                _started = started;
            }

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
                DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
            {
                if (command.CommandText.Contains("pg_advisory_xact_lock",
                    StringComparison.OrdinalIgnoreCase))
                {
                    _started.TrySetResult();
                }

                return ValueTask.FromResult(result);
            }
        }

        private sealed class CommitPauseInterceptor : DbTransactionInterceptor
        {
            private readonly TaskCompletionSource _committing = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource _resume = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);

            public async Task WaitForCommitAsync()
            {
                await _committing.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }

            public void Release()
            {
                _resume.TrySetResult();
            }

            public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
                DbTransaction transaction, TransactionEventData eventData,
                InterceptionResult result, CancellationToken cancellationToken = default)
            {
                _committing.TrySetResult();
                await _resume.Task.WaitAsync(cancellationToken);
                return result;
            }
        }
    }
}
