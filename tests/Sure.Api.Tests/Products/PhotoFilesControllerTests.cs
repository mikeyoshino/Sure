using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class PhotoFilesControllerTests
    {
        private static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslx/wAAAABJRU5ErkJggg==");

        [Fact]
        public async Task GetAsync_WhenValidKey_ReturnsOriginalImageBytesAndContentType()
        {
            string root = Path.Combine("tests", "Sure.Api.Tests", "Products",
                "photo-read-" + Guid.NewGuid().ToString("N"));
            try
            {
                FileSystemProductPhotoStorage storage = new FileSystemProductPhotoStorage(root);
                StoredProductPhoto photo = await storage.StoreImmutableAsync(
                    TinyPng, "image/png", CancellationToken.None);
                PhotoFilesController controller = CreateController(storage);

                IActionResult response = await controller.GetAsync(
                    photo.StorageKey, CancellationToken.None);

                FileStreamResult file = Assert.IsType<FileStreamResult>(response);
                using MemoryStream result = new MemoryStream();
                await file.FileStream.CopyToAsync(result);
                await file.FileStream.DisposeAsync();
                Assert.Equal(TinyPng, result.ToArray());
                Assert.Equal("image/png", file.ContentType);
                Assert.Equal("nosniff", controller.Response.Headers.XContentTypeOptions.ToString());
            }
            finally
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
        }

        [Fact]
        public async Task GetAsync_WhenKeyContainsTraversal_Returns404Envelope()
        {
            PhotoFilesController controller = CreateController(
                new FileSystemProductPhotoStorage(Path.Combine("tests", "Sure.Api.Tests", "Products")));

            IActionResult response = await controller.GetAsync("../secrets.png", CancellationToken.None);

            ObjectResult missing = Assert.IsType<ObjectResult>(response);
            Assert.Equal(404, missing.StatusCode);
            Assert.Equal((int)ApiErrorCode.ProductPhotoNotFound,
                Assert.IsType<ApiFailureResponse>(missing.Value).Code);
        }

        private static PhotoFilesController CreateController(IProductPhotoStorage storage)
        {
            PhotoFilesController controller = new PhotoFilesController(
                storage, NullLogger<PhotoFilesController>.Instance);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            };
            return controller;
        }
    }
}
