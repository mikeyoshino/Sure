using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class ProductPhotoStorageTests
    {
        private static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg==");
        private static readonly byte[] TinyWebp = Convert.FromBase64String(
            "UklGRjwAAABXRUJQVlA4IDAAAADQAQCdASoCAAIAAUAmJaACdLoB+AADsAD+8ut//NgVzXPv9//S4P0uD9Lg/9KQAAA=");
        private static readonly byte[] OversizedPixelPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAH0AAAB9ACAIAAACJkzqjAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg==");

        [Theory]
        [InlineData("image/png", ".png")]
        [InlineData("image/webp", ".webp")]
        public async Task StoreImmutableAsync_WhenImageDecodes_PreservesBytesWithRandomKey(
            string contentType, string extension)
        {
            string root = NewRoot();
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
                byte[] bytes = contentType == "image/png" ? TinyPng : TinyWebp;

                StoredProductPhoto saved = await storage.StoreImmutableAsync(
                    bytes, contentType, CancellationToken.None);
                StoredProductPhoto second = await storage.StoreImmutableAsync(
                    bytes, contentType, CancellationToken.None);
                await using StoredProductPhotoFile read =
                    await storage.OpenReadAsync(saved.StorageKey, CancellationToken.None);
                using MemoryStream result = new MemoryStream();
                await read.Content.CopyToAsync(result);

                Assert.NotEqual(saved.StorageKey, second.StorageKey);
                Assert.EndsWith(extension, saved.StorageKey);
                Assert.Equal(bytes, result.ToArray());
                Assert.Equal(contentType, read.ContentType);
                Assert.Equal("/photos/" + saved.StorageKey, storage.GetReadUrl(saved.StorageKey));
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public async Task StoreImmutableAsync_WhenJpegDecodes_PreservesOriginalJpeg()
        {
            string root = NewRoot();
            try
            {
                using SKBitmap bitmap = new SKBitmap(2, 2);
                bitmap.Erase(SKColors.Red);
                using SKImage image = SKImage.FromBitmap(bitmap);
                using SKData encoded = image.Encode(SKEncodedImageFormat.Jpeg, 90);
                byte[] original = encoded.ToArray();
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);

                StoredProductPhoto photo = await storage.StoreImmutableAsync(
                    original, "image/jpeg", CancellationToken.None);
                await using StoredProductPhotoFile read =
                    await storage.OpenReadAsync(photo.StorageKey, CancellationToken.None);
                using MemoryStream data = new MemoryStream();
                await read.Content.CopyToAsync(data);

                Assert.EndsWith(".jpg", photo.StorageKey);
                Assert.Equal(original, data.ToArray());
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public async Task StoreImmutableAsync_WhenImageIsCorrupt_RejectsWithoutWriting()
        {
            string root = NewRoot();
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
                byte[] corrupt = TinyPng[..16];

                BusinessException exception = await Assert.ThrowsAsync<BusinessException>(async () =>
                {
                    await storage.StoreImmutableAsync(corrupt, "image/png", CancellationToken.None);
                });

                Assert.Equal(ApiErrorCode.ProductPhotoInvalid, exception.Code);
                Assert.False(Directory.Exists(root) && Directory.EnumerateFiles(root).Any());
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Theory]
        [InlineData("image/jpeg")]
        [InlineData("application/octet-stream")]
        public async Task StoreImmutableAsync_WhenClaimedTypeDoesNotMatchDecodedContent_Rejects(
            string contentType)
        {
            string root = NewRoot();
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);

                BusinessException exception = await Assert.ThrowsAsync<BusinessException>(async () =>
                {
                    await storage.StoreImmutableAsync(TinyPng, contentType, CancellationToken.None);
                });

                Assert.Equal(ApiErrorCode.ProductPhotoInvalid, exception.Code);
                Assert.False(Directory.Exists(root) && Directory.EnumerateFiles(root).Any());
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public async Task StoreImmutableAsync_WhenDecodedPixelsExceedThirtyMillion_Rejects()
        {
            string root = NewRoot();
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);

                BusinessException exception = await Assert.ThrowsAsync<BusinessException>(async () =>
                {
                    await storage.StoreImmutableAsync(
                        OversizedPixelPng, "image/png", CancellationToken.None);
                });

                Assert.Equal(ApiErrorCode.ProductPhotoInvalid, exception.Code);
                Assert.False(Directory.Exists(root) && Directory.EnumerateFiles(root).Any());
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public async Task StoreImmutableAsync_WhenDecodedFormatIsGif_Rejects()
        {
            string root = NewRoot();
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
                byte[] gif = Convert.FromBase64String(
                    "R0lGODlhAQABAAD/ACwAAAAAAQABAAACADs=");

                BusinessException exception = await Assert.ThrowsAsync<BusinessException>(async () =>
                {
                    await storage.StoreImmutableAsync(gif, "image/gif", CancellationToken.None);
                });

                Assert.Equal(ApiErrorCode.ProductPhotoInvalid, exception.Code);
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public async Task StoreImmutableAsync_WhenFileExceedsTenMiB_Returns413()
        {
            FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(NewRoot());
            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(async () =>
            {
                await storage.StoreImmutableAsync(new byte[10485761],
                    "image/png", CancellationToken.None);
            });

            Assert.Equal(ApiErrorCode.RequestBodyTooLarge, exception.Code);
        }

        [Fact]
        public async Task OpenReadAsync_WhenKeyContainsTraversal_Rejects()
        {
            FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(NewRoot());

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(async () =>
            {
                await storage.OpenReadAsync("..%2fsecrets.png", CancellationToken.None);
            });

            Assert.Equal(ApiErrorCode.ProductPhotoNotFound, exception.Code);
        }

        [Fact]
        public async Task DeleteOrphanAsync_WhenStorageWritten_RemovesOnlySpecifiedFile()
        {
            string root = NewRoot();
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
                StoredProductPhoto first = await storage.StoreImmutableAsync(
                    TinyPng, "image/png", CancellationToken.None);
                StoredProductPhoto retained = await storage.StoreImmutableAsync(
                    TinyPng, "image/png", CancellationToken.None);

                await storage.DeleteOrphanAsync(first.StorageKey, CancellationToken.None);

                await Assert.ThrowsAsync<BusinessException>(async () =>
                {
                    await storage.OpenReadAsync(first.StorageKey, CancellationToken.None);
                });
                await using StoredProductPhotoFile photo =
                    await storage.OpenReadAsync(retained.StorageKey, CancellationToken.None);
                Assert.Equal("image/png", photo.ContentType);
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public async Task AddProductDealFeatures_WithExplicitRoot_RegistersFilesystemAdapter()
        {
            string root = NewRoot();
            try
            {
                IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(
                    new Dictionary<string, string?> { ["Sure:PhotoStorageRoot"] = root }).Build();
                ServiceCollection services = new ServiceCollection();
                services.AddSingleton(configuration);
                services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(
                    Environments.Development));
                services.AddProductDealFeatures();
                using ServiceProvider provider = services.BuildServiceProvider();
                using IServiceScope scope = provider.CreateScope();
                IProductPhotoStorage storage =
                    scope.ServiceProvider.GetRequiredService<IProductPhotoStorage>();
                IProductPhotoReader reader =
                    scope.ServiceProvider.GetRequiredService<IProductPhotoReader>();
                StoredProductPhoto photo = await storage.StoreImmutableAsync(
                    TinyPng, "image/png", CancellationToken.None);

                Assert.IsType<FileSystemProductPhotoStorage>(storage);
                Assert.Same(storage, reader);
                Assert.Equal("/photos/" + photo.StorageKey,
                    reader.GetReadUrl(photo.StorageKey));
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public void AddProductDealFeatures_InProductionWithPhotoRoot_FailsClosed()
        {
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:PhotoStorageRoot"] = Path.Combine("tests", "Sure.Api.Tests", "Products")
                }).Build();
            ServiceCollection services = new ServiceCollection();
            services.AddSingleton(configuration);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(
                Environments.Production));
            services.AddProductDealFeatures();
            using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();

            IProductPhotoStorage storage =
                scope.ServiceProvider.GetRequiredService<IProductPhotoStorage>();

            Assert.IsType<UnavailableProductPhotoReader>(storage);
        }

        [Fact]
        public void AddProductDealFeatures_ByDefault_DoesNotHostPhotoReconciliation()
        {
            ServiceCollection services = new ServiceCollection();

            services.AddProductDealFeatures();

            Assert.Contains(services, registration =>
                registration.ServiceType == typeof(PhotoOrphanReconciler));
            Assert.DoesNotContain(services, registration =>
                registration.ServiceType == typeof(IHostedService) &&
                registration.ImplementationType == typeof(ProductPhotoCleanupWorker));
        }

        [Fact]
        public void AddProductDealFeatures_WhenPhotoCleanupEnabled_RegistersWorker()
        {
            ServiceCollection services = new ServiceCollection();

            services.AddProductDealFeatures(runPhotoCleanup: true);

            Assert.Contains(services, registration =>
                registration.ServiceType == typeof(IHostedService) &&
                registration.ImplementationType == typeof(ProductPhotoCleanupWorker));
        }

        [Fact]
        public async Task PhotoCleanupWorker_WithoutDatabaseConnection_DoesNotStartReconciliation()
        {
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:PhotoStorageRoot"] = Path.GetFullPath(NewRoot())
                }).Build();
            using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
            ProductPhotoCleanupWorker worker = new ProductPhotoCleanupWorker(
                configuration, new TestHostEnvironment(Environments.Development),
                provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System,
                NullLogger<ProductPhotoCleanupWorker>.Instance);

            await worker.StartAsync(CancellationToken.None);
            try
            {
                await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(1));
                Assert.True(worker.ExecuteTask.IsCompletedSuccessfully);
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }
        }

        private static string NewRoot()
        {
            return Path.Combine("tests", "Sure.Api.Tests", "Products",
                "photo-storage-" + Guid.NewGuid().ToString("N"));
        }

        private static void RemoveRoot(string root)
        {
            if (Directory.Exists(root))
            {
                foreach (string file in Directory.EnumerateFiles(root))
                {
                    File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
                }

                Directory.Delete(root, true);
            }
        }

        private sealed class TestHostEnvironment : IHostEnvironment
        {
            public string EnvironmentName { get; set; }
            public string ApplicationName { get; set; } = "Sure.Api.Tests";
            public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

            public TestHostEnvironment(string environmentName)
            {
                EnvironmentName = environmentName;
            }
        }
    }
}
