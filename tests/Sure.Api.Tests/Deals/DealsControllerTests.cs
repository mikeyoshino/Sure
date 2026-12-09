using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Deals
{
    public sealed class DealsControllerTests
    {
        [Fact]
        public async Task GetAsync_WhenPublicDealExists_ReturnsNoStoreAndNoPrivateSellerFields()
        {
            DealsController controller = CreateController(new FakeDealService());

            IActionResult result = await controller.GetAsync("share", CancellationToken.None);

            OkObjectResult ok = Assert.IsType<OkObjectResult>(result);
            string json = JsonSerializer.Serialize(ok.Value);
            Assert.Contains("\"Success\":true", json);
            Assert.DoesNotContain("phoneE164", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("accountReference", json, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        }

        [Fact]
        public async Task GetAsync_WhenLinkIsInvalid_ReturnsProductNotFound()
        {
            DealsController controller = CreateController(new FakeDealService(fail: true));

            IActionResult result = await controller.GetAsync("invalid", CancellationToken.None);

            ObjectResult response = Assert.IsType<ObjectResult>(result);
            Assert.Equal(404, response.StatusCode);
            Assert.Equal((int)ApiErrorCode.ProductNotFound,
                Assert.IsType<ApiFailureResponse>(response.Value).Code);
        }

        private static DealsController CreateController(IDealService service)
        {
            DealsController controller = new DealsController(
                service, NullLogger<DealsController>.Instance);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            };
            return controller;
        }

        private sealed class FakeDealService : IDealService
        {
            private readonly bool _fail;

            public FakeDealService(bool fail = false)
            {
                _fail = fail;
            }

            public Task<DealResponse> GetPublicAsync(string shareToken, CancellationToken cancellationToken)
            {
                if (_fail)
                {
                    throw new BusinessException(ApiErrorCode.ProductNotFound);
                }

                DealResponse response = new DealResponse
                {
                    ProductId = Guid.NewGuid(),
                    Revision = 3,
                    Status = "active",
                    Product = new ProductSnapshotResponse
                    {
                        Title = "Camera",
                        Description = "Good",
                        Condition = "good",
                        HasDefects = false,
                        Seller = new PublicSellerResponse
                        {
                            DisplayName = "seller",
                            VerificationStatus = "verified"
                        },
                        Photos = Array.Empty<PhotoResponse>()
                    },
                    Amounts = new QuoteAmounts(10000, 0, 200, 0, 10200, 10000),
                    InspectionHours = 24,
                    DealTerms = new PolicyDocument
                    {
                        Version = "v1",
                        Url = "https://example.test/terms/v1"
                    },
                    CanCheckout = false,
                    CheckoutBlockCode = (int)ApiErrorCode.PayoutAccountRequired
                };
                return Task.FromResult(response);
            }
        }
    }
}
