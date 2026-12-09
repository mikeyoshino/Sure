using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Members;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;
using Sure.Api.Tests.Integration;

namespace Sure.Api.Tests.Deals
{
    public sealed class DealSnapshotPostgreSqlTests
    {
        private static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg==");

        [PostgreSqlFact]
        public async Task GetPublicAsync_WhenProductChangesBetweenQueries_DoesNotMixPhotoRevision()
        {
            string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")!;
            DbContextOptions<SureDbContext> options = new DbContextOptionsBuilder<SureDbContext>()
                .UseNpgsql(connection).Options;
            Guid sellerId = Guid.NewGuid();
            Guid productId = Guid.NewGuid();
            Guid photoId = Guid.NewGuid();
            string root = Path.Combine("tests", "Sure.Api.Tests", "Deals",
                "deal-snapshot-" + Guid.NewGuid().ToString("N"));
            FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
            StoredProductPhoto file = await storage.StoreImmutableAsync(
                TinyPng, "image/png", CancellationToken.None);
            try
            {
                await using (SureDbContext seed = new SureDbContext(options))
                {
                    DateTimeOffset now = DateTimeOffset.UtcNow;
                    seed.Users.Add(new User
                    {
                        Id = sellerId,
                        AuthSubject = sellerId.ToString(),
                        PhoneE164 = "+668" + (BitConverter.ToUInt32(sellerId.ToByteArray()) % 100000000).ToString("D8"),
                        PhoneVerifiedAt = now,
                        DisplayName = "Test seller",
                        AccountStatus = "active",
                        SellerStatus = "verified",
                        TermsVersion = "v1",
                        TermsAcceptedAt = now,
                        PrivacyNoticeVersion = "v1",
                        PrivacyNoticeShownAt = now,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                    seed.SellerBankAccounts.Add(new SellerBankAccount
                    {
                        Id = Guid.NewGuid(),
                        UserId = sellerId,
                        BankCode = "test",
                        AccountHolderName = "Test seller",
                        AccountReference = Guid.NewGuid().ToString(),
                        AccountLast4 = "1234",
                        VerificationStatus = "verified",
                        VerifiedAt = now,
                        IsActive = true,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                    seed.Products.Add(new Product
                    {
                        Id = productId,
                        SellerId = sellerId,
                        ShareToken = Guid.NewGuid().ToString("N"),
                        Status = "active",
                        Title = "Before",
                        Description = "A description",
                        Condition = "good",
                        HasDefects = false,
                        ItemPriceMinor = 10000,
                        ShippingFeeMinor = 100,
                        Currency = "THB",
                        InspectionHours = 24,
                        Revision = 1,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                    seed.ProductPhotos.Add(new ProductPhoto
                    {
                        Id = photoId,
                        ProductId = productId,
                        StorageKey = file.StorageKey,
                        SortOrder = 0,
                        Caption = "before",
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                    await seed.SaveChangesAsync();
                }

                async Task UpdatePhotoAndRevisionAsync(CancellationToken cancellationToken)
                {
                    await using SureDbContext writer = new SureDbContext(options);
                    await using var transaction = await writer.Database.BeginTransactionAsync(cancellationToken);
                    Product product = await writer.Products.SingleAsync(
                        item => item.Id == productId, cancellationToken);
                    ProductPhoto photo = await writer.ProductPhotos.SingleAsync(
                        item => item.Id == photoId, cancellationToken);
                    product.Title = "After";
                    product.Revision = 2;
                    product.UpdatedAt = DateTimeOffset.UtcNow;
                    photo.Caption = "after";
                    photo.UpdatedAt = product.UpdatedAt;
                    await writer.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }

                ProductReadInterceptor interceptor = new ProductReadInterceptor(UpdatePhotoAndRevisionAsync);
                DbContextOptions<SureDbContext> readingOptions =
                    new DbContextOptionsBuilder<SureDbContext>()
                        .UseNpgsql(connection).AddInterceptors(interceptor).Options;
                await using SureDbContext reader = new SureDbContext(readingOptions);
                IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Sure:QuoteSigningKey"] = Convert.ToBase64String(new byte[32]),
                        ["Sure:PaymentMethods:0"] = "card",
                        ["Sure:Policies:DealTerms:Version"] = "v1",
                        ["Sure:Policies:DealTerms:Url"] = "https://example.org/deals/v1"
                    }).Build();
                QuoteAmountsCalculator calculator = new QuoteAmountsCalculator();
                ProductService products = new ProductService(reader, configuration,
                    TimeProvider.System, calculator, new SellerReadinessEvaluator(), storage, storage);
                DealService service = new DealService(reader, products, configuration,
                    calculator, TimeProvider.System);
                string shareToken;
                await using (SureDbContext lookup = new SureDbContext(options))
                {
                    shareToken = (await lookup.Products.AsNoTracking()
                        .SingleAsync(item => item.Id == productId)).ShareToken!;
                }

                DealResponse response = await service.GetPublicAsync(
                    shareToken, CancellationToken.None);

                Assert.True(interceptor.Triggered);
                Assert.Equal(1, response.Revision);
                Assert.Equal("Before", response.Product.Title);
                Assert.Equal("before", Assert.Single(response.Product.Photos).Caption);
                QuoteResponse quote = Assert.IsType<QuoteResponse>(response.Quote);
                QuoteTokenPayload signed = new QuoteTokenSigner(
                    Convert.ToBase64String(new byte[32])).Verify(
                        quote.Token, TimeProvider.System.GetUtcNow());
                Assert.Equal(1, signed.Revision);
            }
            finally
            {
                await using SureDbContext cleanup = new SureDbContext(options);
                await cleanup.ProductPhotos.Where(photo => photo.ProductId == productId)
                    .ExecuteDeleteAsync();
                await cleanup.Products.Where(product => product.Id == productId)
                    .ExecuteDeleteAsync();
                await cleanup.SellerBankAccounts.Where(account => account.UserId == sellerId)
                    .ExecuteDeleteAsync();
                await cleanup.Users.Where(user => user.Id == sellerId).ExecuteDeleteAsync();
                if (Directory.Exists(root))
                {
                    foreach (string path in Directory.EnumerateFiles(root))
                    {
                        File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                    }

                    Directory.Delete(root, true);
                }
            }
        }

        private sealed class ProductReadInterceptor : DbCommandInterceptor
        {
            private readonly Func<CancellationToken, Task> _afterProductRead;
            private int _triggered;

            public bool Triggered
            {
                get
                {
                    return _triggered != 0;
                }
            }

            public ProductReadInterceptor(Func<CancellationToken, Task> afterProductRead)
            {
                _afterProductRead = afterProductRead;
            }

            public override async ValueTask<DbDataReader> ReaderExecutedAsync(
                DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
                CancellationToken cancellationToken = default)
            {
                if (command.CommandText.Contains("FROM products", StringComparison.OrdinalIgnoreCase) &&
                    Interlocked.Exchange(ref _triggered, 1) == 0)
                {
                    await _afterProductRead(cancellationToken);
                }

                return result;
            }
        }
    }
}
