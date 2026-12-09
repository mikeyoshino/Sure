using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sure.Api;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class PhotoReadPipelineTests
    {
        private static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg==");

        [Fact]
        public async Task Get_WhenPhotoExists_ReturnsOriginalBytesWithoutAuthentication()
        {
            string root = NewRoot();
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
                StoredProductPhoto photo = await storage.StoreImmutableAsync(
                    TinyPng, "image/png", CancellationToken.None);
                await using WebApplicationFactory<Program> factory = CreateFactory(root);
                using HttpClient client = factory.CreateClient();

                using HttpResponseMessage response = await client.GetAsync(
                    "/photos/" + photo.StorageKey);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
                Assert.Equal(TinyPng, await response.Content.ReadAsByteArrayAsync());
                Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        [Fact]
        public async Task Get_WhenPhotoKeyDoesNotExist_Returns404Envelope()
        {
            string root = NewRoot();
            await using WebApplicationFactory<Program> factory = CreateFactory(root);
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync(
                "/photos/" + new string('a', 64) + ".png");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)ApiErrorCode.ProductPhotoNotFound,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Get_WhenStorageRootIsUnconfigured_DoesNotReturnFakeImage()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory(null);
            using HttpClient client = factory.CreateClient();

            using HttpResponseMessage response = await client.GetAsync(
                "/photos/" + new string('a', 64) + ".png");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using JsonDocument document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal((int)ApiErrorCode.UnexpectedSystemError,
                document.RootElement.GetProperty("code").GetInt32());
        }

        [Fact]
        public async Task Get_WithAbsoluteRootAndNoDatabase_DoesNotStartPhotoCleanup()
        {
            string root = Path.GetFullPath(NewRoot());
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
                StoredProductPhoto photo = await storage.StoreImmutableAsync(
                    TinyPng, "image/png", CancellationToken.None);
                await using WebApplicationFactory<Program> factory = CreateFactory(root, false);
                using HttpClient client = factory.CreateClient();

                Assert.DoesNotContain(factory.Services.GetServices<IHostedService>(),
                    service => service is ProductPhotoCleanupWorker);
                using HttpResponseMessage response = await client.GetAsync(
                    "/photos/" + photo.StorageKey);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(TinyPng, await response.Content.ReadAsByteArrayAsync());
            }
            finally
            {
                RemoveRoot(root);
            }
        }

        private static WebApplicationFactory<Program> CreateFactory(
            string? root, bool configureDatabase = true)
        {
            WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>();
            return factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((context, configuration) =>
                {
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Sure"] =
                            "Host=localhost;Port=5432;Database=photo_route_test;Username=unused;Password=unused",
                        ["Sure:PhotoStorageRoot"] = root ?? string.Empty
                    });
                    if (!configureDatabase)
                    {
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Sure"] = string.Empty
                        });
                    }
                });
            });
        }

        private static string NewRoot()
        {
            return Path.Combine("tests", "Sure.Api.Tests", "Products",
                "photo-http-" + Guid.NewGuid().ToString("N"));
        }

        private static void RemoveRoot(string root)
        {
            if (!Directory.Exists(root))
            {
                return;
            }

            foreach (string file in Directory.EnumerateFiles(root))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }

            Directory.Delete(root, true);
        }
    }
}
