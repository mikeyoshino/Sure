using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class ProductsControllerTests
    {
        [Fact]
        public void ListAsync_ExposesProductTypeAsQueryFilter()
        {
            System.Reflection.ParameterInfo[] parameters =
                typeof(MyProductsController).GetMethod(nameof(MyProductsController.ListAsync))!
                    .GetParameters();

            Assert.Contains(parameters, parameter =>
                parameter.Name == "productType" &&
                parameter.ParameterType == typeof(string) &&
                parameter.GetCustomAttributes(typeof(FromQueryAttribute), false).Length == 1);
        }

        [Fact]
        public async Task ListAsync_WhenDigitalRequested_ForwardsFilterAndReturnsEnvelope()
        {
            Guid memberId = Guid.NewGuid();
            StubProductService service = new StubProductService(
                (ownerId, productId, token) => Task.FromResult(Product()));
            MyProductsController controller = new MyProductsController(service,
                NullLogger<MyProductsController>.Instance);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, memberId.ToString())
                    }, "cookie"))
                }
            };

            IActionResult result = await controller.ListAsync(
                null, "digital", 20, null, CancellationToken.None);

            OkObjectResult ok = Assert.IsType<OkObjectResult>(result);
            Assert.Empty(Assert.IsType<ApiSuccessResponse<ProductListResponse>>(ok.Value)
                .Data.Items);
            Assert.Equal("digital", service.LastProductType);
        }

        [Fact]
        public async Task GetAsync_WhenOwned_ReturnsProductEnvelope()
        {
            Guid ownerId = Guid.NewGuid();
            ProductResponse expected = Product();
            ProductsController controller = CreateController(
                new StubProductService((memberId, productId, token) =>
                    Task.FromResult(expected)), ownerId);

            IActionResult result = await controller.GetAsync(expected.Id, CancellationToken.None);

            OkObjectResult ok = Assert.IsType<OkObjectResult>(result);
            Assert.Same(expected,
                Assert.IsType<ApiSuccessResponse<ProductResponse>>(ok.Value).Data);
        }

        [Fact]
        public async Task GetAsync_WhenNotOwner_ReturnsNotFoundCode()
        {
            ProductsController controller = CreateController(
                new StubProductService((memberId, productId, token) =>
                    Task.FromException<ProductResponse>(
                        new BusinessException(ApiErrorCode.ProductNotFound))),
                Guid.NewGuid());

            IActionResult result = await controller.GetAsync(Guid.NewGuid(), CancellationToken.None);

            ObjectResult response = Assert.IsType<ObjectResult>(result);
            Assert.Equal(404, response.StatusCode);
            Assert.Equal((int)ApiErrorCode.ProductNotFound,
                Assert.IsType<ApiFailureResponse>(response.Value).Code);
        }

        [Fact]
        public async Task GetAsync_WhenStorageFails_WrapsOriginalException()
        {
            InvalidOperationException original = new InvalidOperationException("storage unavailable");
            CaptureLogger logger = new CaptureLogger();
            ProductsController controller = CreateController(
                new StubProductService((memberId, productId, token) =>
                    Task.FromException<ProductResponse>(original)), Guid.NewGuid(), logger);

            RequestProcessingException wrapper = await Assert.ThrowsAsync<RequestProcessingException>(
                async () => await controller.GetAsync(Guid.NewGuid(), CancellationToken.None));

            Assert.Same(original, wrapper.InnerException);
            Assert.Equal(1, logger.ErrorCount);
        }

        [Fact]
        public async Task GetAsync_WhenRequestCancelled_PropagatesCancellation()
        {
            using CancellationTokenSource source = new CancellationTokenSource();
            source.Cancel();
            ProductsController controller = CreateController(
                new StubProductService((memberId, productId, token) =>
                    Task.FromCanceled<ProductResponse>(token)), Guid.NewGuid());

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await controller.GetAsync(Guid.NewGuid(), source.Token));
        }

        [Fact]
        public async Task UploadPhotoAsync_WhenPhotoExceedsTenMiB_Returns413WithoutCallingService()
        {
            ProductsController controller = CreateController(
                new StubProductService((memberId, productId, token) =>
                    Task.FromResult(Product())), Guid.NewGuid());
            byte[] oversized = new byte[ProductPhotoImageValidator.MaxPhotoBytes + 1];
            PhotoUploadRequest request = new PhotoUploadRequest
            {
                File = NewFile(oversized, "image/png"),
                ExpectedRevision = 1
            };

            IActionResult result = await controller.UploadPhotoAsync(
                Guid.NewGuid(), request, CancellationToken.None);

            ObjectResult response = Assert.IsType<ObjectResult>(result);
            Assert.Equal(413, response.StatusCode);
            Assert.Equal((int)ApiErrorCode.RequestBodyTooLarge,
                Assert.IsType<ApiFailureResponse>(response.Value).Code);
        }

        [Fact]
        public async Task UploadPhotoAsync_WhenServiceSucceeds_Returns201WithPhotoMutationEnvelope()
        {
            Guid productId = Guid.NewGuid();
            PhotoMutationResponse saved = new PhotoMutationResponse
            {
                ProductId = productId,
                Revision = 2,
                Photos = new[]
                {
                    new PhotoResponse
                    {
                        Id = Guid.NewGuid(),
                        Url = "/photos/opaque.png",
                        SortOrder = 0,
                        IsDefect = false
                    }
                }
            };
            StubProductService service = new StubProductService(
                (memberId, id, token) => Task.FromResult(Product()));
            service.UploadResult = saved;
            ProductsController controller = CreateController(service, Guid.NewGuid());
            PhotoUploadRequest request = new PhotoUploadRequest
            {
                File = NewFile(new byte[] { 1, 2, 3 }, "image/png"),
                ExpectedRevision = 1
            };

            IActionResult result = await controller.UploadPhotoAsync(
                productId, request, CancellationToken.None);

            ObjectResult response = Assert.IsType<ObjectResult>(result);
            Assert.Equal(201, response.StatusCode);
            Assert.Same(saved,
                Assert.IsType<ApiSuccessResponse<PhotoMutationResponse>>(response.Value).Data);
            Assert.Equal(new byte[] { 1, 2, 3 }, service.LastUploadedBytes);
        }

        private static IFormFile NewFile(byte[] bytes, string contentType)
        {
            return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "photo")
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType
            };
        }

        private static ProductsController CreateController(
            IProductService service, Guid memberId, ILogger<ProductsController>? logger = null)
        {
            ProductsController controller = new ProductsController(
                service, logger ?? NullLogger<ProductsController>.Instance);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, memberId.ToString())
                    }, "cookie"))
                }
            };
            return controller;
        }

        private sealed class CaptureLogger : ILogger<ProductsController>
        {
            public int ErrorCount { get; private set; }

            public IDisposable BeginScope<TState>(TState state) where TState : notnull
            {
                return NullScope.Instance;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Error && exception != null)
                {
                    ErrorCount++;
                }
            }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new NullScope();

            public void Dispose()
            {
            }
        }

        private static ProductResponse Product()
        {
            return new ProductResponse
            {
                Id = Guid.NewGuid(),
                Revision = 1,
                Status = "draft",
                Currency = "THB",
                InspectionHours = 24,
                Photos = Array.Empty<PhotoResponse>(),
                Seller = new PublicSellerResponse
                {
                    DisplayName = "seller",
                    VerificationStatus = "not_started"
                },
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            };
        }

        private sealed class StubProductService : IProductService
        {
            private readonly Func<Guid, Guid, CancellationToken, Task<ProductResponse>> _get;
            public PhotoMutationResponse? UploadResult { get; set; }
            public byte[]? LastUploadedBytes { get; private set; }
            public string? LastProductType { get; private set; }

            public StubProductService(Func<Guid, Guid, CancellationToken, Task<ProductResponse>> get)
            {
                _get = get;
            }

            public Task<ProductResponse> GetOwnedAsync(Guid memberId, Guid productId, CancellationToken token)
            {
                return _get(memberId, productId, token);
            }

            public Task<ProductListResponse> ListAsync(Guid memberId, string? status, int? limit,
                string? cursor, CancellationToken token, string? productType = null)
            {
                LastProductType = productType;
                return Task.FromResult(new ProductListResponse
                {
                    Items = []
                });
            }

            public Task<ProductResponse> CreateAsync(Guid memberId, CancellationToken token)
            {
                throw new NotImplementedException();
            }

            public Task<PhotoMutationResponse> UploadPhotoAsync(
                Guid memberId, Guid productId, int expectedRevision,
                byte[] bytes, string contentType, string? caption, bool isDefect,
                CancellationToken token)
            {
                LastUploadedBytes = bytes;
                return Task.FromResult(UploadResult!);
            }

            public Task<ProductResponse> UpdateAsync(Guid memberId, Guid productId,
                ProductUpdateRequest request, CancellationToken token)
            {
                throw new NotImplementedException();
            }

            public Task<PhotoMutationResponse> UpdatePhotoAsync(Guid memberId, Guid productId,
                Guid photoId, ProductPhotoUpdateRequest request, CancellationToken token)
            {
                throw new NotImplementedException();
            }

            public Task<PhotoMutationResponse> ReorderPhotosAsync(Guid memberId, Guid productId,
                ProductPhotoOrderRequest request, CancellationToken token)
            {
                throw new NotImplementedException();
            }

            public Task<PhotoMutationResponse> DeletePhotoAsync(Guid memberId, Guid productId,
                Guid photoId, int expectedRevision, CancellationToken token)
            {
                throw new NotImplementedException();
            }

            public Task<PublishResponse> PublishAsync(Guid memberId, Guid productId, int expectedRevision,
                CancellationToken token)
            {
                throw new NotImplementedException();
            }
        }
    }
}
