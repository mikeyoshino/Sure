using System.Net;
using System.Text;
using System.Text.Json;
using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class ProductFlowTests
    {
        private static readonly Guid ProductId = Guid.Parse("cd9b8013-0117-47a8-a9af-2208eaa71810");
        private static readonly Guid PhotoId = Guid.Parse("152cbe8c-4959-45f6-9573-f87b89ed5016");
        private const string BootstrapJson = """{"success":true,"data":{"csrfToken":"csrf","policies":{"terms":{"version":"v1","url":"https://localhost:7285/dev-policies/terms"},"privacy":{"version":"v1","url":"https://localhost:7285/dev-policies/privacy"},"dealTerms":{"version":"v1","url":"https://localhost:7285/dev-policies/deal"}},"limits":{"maxDisplayNameLength":40,"maxPhotoBytes":10485760},"pricing":{"currency":"THB"},"auth":{"otpLength":6}}}""";
        private const string ProductJson = """{"success":true,"data":{"id":"cd9b8013-0117-47a8-a9af-2208eaa71810","revision":4,"status":"draft","title":null,"description":null,"condition":null,"hasDefects":null,"defectsDescription":null,"itemPriceMinor":null,"shippingFeeMinor":null,"currency":"THB","inspectionHours":24,"photos":[],"amounts":null,"shareUrl":null,"seller":{"displayName":"ผู้ขาย","verificationStatus":"pending"},"createdAt":"2026-12-01T01:00:00Z","updatedAt":"2026-12-01T01:00:00Z"}}""";

        [Fact]
        public async Task GetProductsAsync_ParsesItemsAndOpaqueNextCursor()
        {
            string? path = null;
            using SureApiClient client = new SureApiClient(new Uri("https://localhost:7285/"), new FakeHandler(request =>
            {
                path = request.RequestUri!.PathAndQuery;
                return Reply(HttpStatusCode.OK, """{"success":true,"data":{"items":[{"id":"cd9b8013-0117-47a8-a9af-2208eaa71810","revision":4,"status":"draft","title":"กล้อง","coverPhotoUrl":null,"itemPriceMinor":12345,"currency":"THB","shareUrl":null,"updatedAt":"2026-12-01T01:00:00Z"}],"nextCursor":"a/b+=?"}}""");
            }));

            ApiResult<ProductListResponse> result = await client.GetProductsAsync("draft", 20, "prior+/=", CancellationToken.None);

            Assert.Equal("/api/v1/me/products?status=draft&limit=20&cursor=prior%2B%2F%3D", path);
            Assert.Equal("a/b+=?", result.Data?.NextCursor);
            Assert.Equal(12345, Assert.Single(result.Data!.Items).ItemPriceMinor);
        }

        [Fact]
        public async Task GetProductsAsync_WhenItemsMissing_DoesNotInventEmptyList()
        {
            using SureApiClient client = Client(request =>
                Reply(HttpStatusCode.OK, """{"success":true,"data":{"nextCursor":null}}"""));

            ApiResult<ProductListResponse> result = await client.GetProductsAsync(null, 20, null, CancellationToken.None);

            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Fact]
        public async Task CreateAndGetProductAsync_UseMemberSessionAndOwnedPath()
        {
            List<(string Path, string? Csrf, string? Cookie, string? Body)> requests = [];
            using SureApiClient client = new SureApiClient(new Uri("https://localhost:7285/"), new FakeHandler(request =>
            {
                requests.Add((request.RequestUri!.AbsolutePath,
                    request.Headers.TryGetValues("X-CSRF-Token", out var csrf) ? csrf.Single() : null,
                    request.Headers.TryGetValues("Cookie", out var cookies) ? cookies.Single() : null,
                    request.Content?.ReadAsStringAsync().GetAwaiter().GetResult()));
                if (requests.Count == 1)
                {
                    HttpResponseMessage response = Reply(HttpStatusCode.OK, BootstrapJson);
                    response.Headers.TryAddWithoutValidation("Set-Cookie", "__Host-Sure=member; Path=/; Secure; HttpOnly");
                    return response;
                }

                return Reply(request.Method == HttpMethod.Post ? HttpStatusCode.Created : HttpStatusCode.OK, ProductJson);
            }));
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<ProductResponse> created = await client.CreateProductAsync(CancellationToken.None);
            ApiResult<ProductResponse> owned = await client.GetProductAsync(ProductId, CancellationToken.None);

            Assert.Equal("{}", requests[1].Body);
            Assert.Equal("csrf", requests[1].Csrf);
            Assert.Contains("__Host-Sure=member", requests[1].Cookie);
            Assert.Equal("/api/v1/products/" + ProductId, requests[2].Path);
            Assert.Equal(4, created.Data?.Revision);
            Assert.Null(owned.Data?.Amounts);
        }

        [Fact]
        public async Task GetProductAsync_WhenRevisionMissing_DoesNotAllowEditingInventedRevision()
        {
            using SureApiClient client = Client(request =>
                Reply(HttpStatusCode.OK, """{"success":true,"data":{"id":"cd9b8013-0117-47a8-a9af-2208eaa71810","status":"draft","photos":[]}}"""));

            ApiResult<ProductResponse> result = await client.GetProductAsync(ProductId, CancellationToken.None);

            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Fact]
        public async Task UpdateProductAsync_SendsFullBodyAndIntegerSatang()
        {
            string? body = null;
            using SureApiClient client = Client(request =>
            {
                body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return Reply(HttpStatusCode.OK, ProductJson);
            });
            ProductUpdateRequest update = new ProductUpdateRequest
            {
                ExpectedRevision = 4,
                Title = "กล้อง",
                Description = "ดี",
                Condition = "good",
                HasDefects = true,
                DefectsDescription = "รอย",
                DefectPhotoIds = [PhotoId],
                ItemPriceMinor = MoneyAmount.ParseMinor("1,234.50"),
                ShippingFeeMinor = 0
            };

            await client.BootstrapAsync(CancellationToken.None);
            await client.UpdateProductAsync(ProductId, update, CancellationToken.None);

            using JsonDocument document = JsonDocument.Parse(body!);
            JsonElement root = document.RootElement;
            Assert.Equal(11, root.EnumerateObject().Count());
            Assert.Equal("physical", root.GetProperty("productType").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("digitalDetails").ValueKind);
            Assert.Equal(123450, root.GetProperty("itemPriceMinor").GetInt64());
            Assert.Equal(4, root.GetProperty("expectedRevision").GetInt32());
            Assert.Equal(PhotoId, Guid.Parse(root.GetProperty("defectPhotoIds")[0].GetString()!));
            Assert.Equal(0, root.GetProperty("shippingFeeMinor").GetInt64());
        }

        [Fact]
        public async Task UploadPhotoAsync_UsesMultipartFileRevisionAndCaptionAndCsrf()
        {
            string? contentType = null;
            string? body = null;
            string? csrf = null;
            using SureApiClient client = Client(request =>
            {
                contentType = request.Content?.Headers.ContentType?.MediaType;
                body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                csrf = request.Headers.TryGetValues("X-CSRF-Token", out var values) ? values.Single() : null;
                return Reply(HttpStatusCode.Created, """{"success":true,"data":{"productId":"cd9b8013-0117-47a8-a9af-2208eaa71810","revision":5,"photos":[]}}""");
            });
            await client.BootstrapAsync(CancellationToken.None);
            using Stream image = new MemoryStream([1, 2, 3]);

            ApiResult<PhotoMutationResponse> result = await client.UploadPhotoAsync(
                ProductId, 4, image, "photo.jpg", "image/jpeg", "รอย", true, CancellationToken.None);

            Assert.Equal("multipart/form-data", contentType);
            Assert.Contains("name=file; filename=photo.jpg", body);
            Assert.Contains("name=expectedRevision", body);
            Assert.Contains("name=caption", body);
            Assert.Contains("name=isDefect", body);
            Assert.Equal("csrf", csrf);
            Assert.Equal(5, result.Data?.Revision);
        }

        [Fact]
        public async Task PhotoMutationsAndPublish_UseCurrentRevisionAndReturnShareUrl()
        {
            List<string> paths = [];
            List<string?> bodies = [];
            using SureApiClient client = Client(request =>
            {
                paths.Add(request.Method + " " + request.RequestUri!.PathAndQuery);
                bodies.Add(request.Content?.ReadAsStringAsync().GetAwaiter().GetResult());
                if (request.RequestUri.AbsolutePath.EndsWith("publish", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, """{"success":true,"data":{"productId":"cd9b8013-0117-47a8-a9af-2208eaa71810","revision":7,"status":"active","shareToken":"opaque","shareUrl":"https://localhost:7285/deals/opaque","canCheckout":false,"checkoutBlockCode":5002}}""");
                }

                return Reply(HttpStatusCode.OK, """{"success":true,"data":{"productId":"cd9b8013-0117-47a8-a9af-2208eaa71810","revision":6,"photos":[]}}""");
            });
            await client.BootstrapAsync(CancellationToken.None);
            await client.UpdatePhotoAsync(ProductId, PhotoId, 4, "หลัง", false, CancellationToken.None);
            await client.ReorderPhotosAsync(ProductId, 5, [PhotoId], CancellationToken.None);
            await client.DeletePhotoAsync(ProductId, PhotoId, 6, CancellationToken.None);
            ApiResult<PublishResponse> published = await client.PublishProductAsync(ProductId, 7, CancellationToken.None);

            Assert.Contains("PUT /api/v1/products/" + ProductId + "/photos/" + PhotoId, paths);
            Assert.Contains("PUT /api/v1/products/" + ProductId + "/photos/order", paths);
            Assert.Contains("DELETE /api/v1/products/" + ProductId + "/photos/" + PhotoId + "?expectedRevision=6", paths);
            Assert.Contains("\"expectedRevision\":7", bodies[3]);
            Assert.Equal("https://localhost:7285/deals/opaque", published.Data?.ShareUrl);
            Assert.Equal(5002, published.Data?.CheckoutBlockCode);
        }

        [Fact]
        public async Task GetDealAsync_ParsesUnavailableQuoteWithoutInventingPayment()
        {
            string? path = null;
            using SureApiClient client = Client(request =>
            {
                path = request.RequestUri!.PathAndQuery;
                return Reply(HttpStatusCode.OK, """{"success":true,"data":{"productId":"cd9b8013-0117-47a8-a9af-2208eaa71810","revision":4,"status":"active","product":{"title":"กล้อง","description":"ดี","condition":"good","hasDefects":true,"defectsDescription":"รอย","seller":{"displayName":"ผู้ขาย","verificationStatus":"verified"},"photos":[]},"amounts":{"currency":"THB","itemPriceMinor":10000,"shippingFeeMinor":500,"buyerFeeMinor":200,"sellerFeeMinor":0,"buyerTotalMinor":10700,"sellerTotalMinor":10500},"inspectionHours":24,"dealTerms":{"version":"v1","url":"https://localhost:7285/deal"},"canCheckout":false,"checkoutBlockCode":5002,"quote":null}}""");
            });

            ApiResult<DealResponse> result = await client.GetDealAsync("opaque+/=", CancellationToken.None);

            Assert.Equal("/api/v1/deals/opaque%2B%2F%3D", path);
            Assert.False(result.Data!.CanCheckout);
            Assert.Equal(5002, result.Data.CheckoutBlockCode);
            Assert.Null(result.Data.Quote);
            Assert.Equal(10700, result.Data.Amounts.BuyerTotalMinor);
        }

        [Fact]
        public async Task GetDealAsync_WhenAmountsMissing_DoesNotInventZeroPrice()
        {
            using SureApiClient client = Client(request =>
                Reply(HttpStatusCode.OK, """{"success":true,"data":{"productId":"cd9b8013-0117-47a8-a9af-2208eaa71810","revision":4,"status":"active","product":{"title":"กล้อง"},"canCheckout":false,"checkoutBlockCode":5002,"quote":null}}"""));

            ApiResult<DealResponse> result = await client.GetDealAsync("opaque", CancellationToken.None);

            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Theory]
        [InlineData(HttpStatusCode.Conflict, 3003)]
        [InlineData(HttpStatusCode.UnprocessableEntity, 3004)]
        [InlineData(HttpStatusCode.Forbidden, 9008)]
        public async Task PublishProductAsync_WhenRejected_PreservesStatusAndNumericCode(
            HttpStatusCode status, int code)
        {
            using SureApiClient client = Client(request =>
                Reply(status, JsonSerializer.Serialize(new { success = false, code })));
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PublishResponse> result = await client.PublishProductAsync(ProductId, 4, CancellationToken.None);

            Assert.Equal(status, result.StatusCode);
            Assert.Equal(code, result.ErrorCode);
            Assert.False(result.IsSuccess);
        }

        [Theory]
        [InlineData("https://evil.example/photos/key")]
        [InlineData("//evil.example/photos/key")]
        [InlineData("http://localhost:7285/photos/key")]
        [InlineData("/api/v1/me")]
        [InlineData("/photos/%2e%2e/secret")]
        public async Task GetPhotoAsync_RefusesUntrustedPhotoUrl(string url)
        {
            int calls = 0;
            using SureApiClient client = Client(request =>
            {
                calls++;
                return Reply(HttpStatusCode.OK, "{}");
            });

            ApiResult<PhotoBytesResponse> result = await client.GetPhotoAsync(url, CancellationToken.None);

            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
            Assert.Equal(0, calls);
        }

        [Fact]
        public async Task GetPhotoAsync_UsesSameClientAndRejectsOversizedStream()
        {
            string? cookie = null;
            using SureApiClient client = new SureApiClient(new Uri("https://localhost:7285/"), new FakeHandler(request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v1/bootstrap")
                {
                    HttpResponseMessage bootstrap = Reply(HttpStatusCode.OK, BootstrapJson);
                    bootstrap.Headers.TryAddWithoutValidation("Set-Cookie", "__Host-Sure=private; Path=/; Secure");
                    return bootstrap;
                }

                cookie = request.Headers.TryGetValues("Cookie", out var values) ? values.Single() : null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new MemoryStream(new byte[10 * 1024 * 1024 + 1]))
                    {
                        Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg") }
                    }
                };
            }));
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PhotoBytesResponse> result = await client.GetPhotoAsync("/photos/immutable-key", CancellationToken.None);

            Assert.Null(cookie);
            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Fact]
        public async Task GetPhotoAsync_ReturnsSameOriginBytesWithoutLeakingSessionCookie()
        {
            string? path = null;
            string? cookie = null;
            using SureApiClient client = new SureApiClient(new Uri("https://localhost:7285/"), new FakeHandler(request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v1/bootstrap")
                {
                    HttpResponseMessage bootstrap = Reply(HttpStatusCode.OK, BootstrapJson);
                    bootstrap.Headers.TryAddWithoutValidation("Set-Cookie", "__Host-Sure=private; Path=/; Secure");
                    return bootstrap;
                }

                path = request.RequestUri.AbsolutePath;
                cookie = request.Headers.TryGetValues("Cookie", out var values) ? values.Single() : null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([1, 2, 3])
                    {
                        Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png") }
                    }
                };
            }));
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PhotoBytesResponse> result = await client.GetPhotoAsync("/photos/immutable-key.png", CancellationToken.None);

            Assert.Equal("/photos/immutable-key.png", path);
            Assert.Null(cookie);
            Assert.Equal([1, 2, 3], result.Data?.Bytes);
        }

        [Fact]
        public async Task GetDealTermsAsync_ReadsExactVersionedUrlWithPinnedClientAndWithoutCookie()
        {
            string? path = null;
            string? cookie = null;
            using SureApiClient client = new SureApiClient(new Uri("https://localhost:7285/"), new FakeHandler(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    HttpResponseMessage bootstrap = Reply(HttpStatusCode.OK, BootstrapJson);
                    bootstrap.Headers.TryAddWithoutValidation("Set-Cookie", "__Host-Sure=private; Path=/; Secure");
                    return bootstrap;
                }
                path = request.RequestUri.AbsolutePath;
                cookie = request.Headers.TryGetValues("Cookie", out var values) ? values.Single() : null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<h1>ข้อตกลงเวอร์ชันเดิม</h1>",
                        Encoding.UTF8, "text/html")
                };
            }));
            await client.BootstrapAsync(CancellationToken.None);
            PolicyDocument dealTerms = new PolicyDocument
            {
                Version = "old-v1",
                Url = "https://localhost:7285/dev-policies/deal-old.html"
            };

            ApiResult<PolicyTextResponse> result = await client.GetDealTermsAsync(
                dealTerms, CancellationToken.None);

            Assert.Equal("/dev-policies/deal-old.html", path);
            Assert.Null(cookie);
            Assert.Equal("old-v1", result.Data?.Version);
            Assert.Contains("ข้อตกลงเวอร์ชันเดิม", result.Data?.Text);
        }

        [Theory]
        [InlineData("http://localhost:7285/dev-policies/deal-old.html")]
        [InlineData("https://evil.example/dev-policies/deal-old.html")]
        [InlineData("https://localhost:7285@evil.example/dev-policies/deal-old.html")]
        [InlineData("https://localhost:7285/dev-policies/deal-old.html#fragment")]
        [InlineData("https://localhost:7285/dev-policies/deal-old.html?token=secret")]
        public async Task GetDealTermsAsync_RejectsUnsafeUrlBeforeNetwork(string url)
        {
            int calls = 0;
            using SureApiClient client = Client(request =>
            {
                calls++;
                return Reply(HttpStatusCode.OK, "{}");
            });

            ApiResult<PolicyTextResponse> result = await client.GetDealTermsAsync(
                new PolicyDocument { Version = "old-v1", Url = url }, CancellationToken.None);

            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
            Assert.Equal(0, calls);
        }

        [Theory]
        [InlineData("1,234.50", 123450)]
        [InlineData("0.01", 1)]
        public void ParseMinor_UsesDecimalWithoutFloatingPoint(string baht, long minor)
        {
            Assert.Equal(minor, MoneyAmount.ParseMinor(baht));
            Assert.Equal(baht, MoneyAmount.FormatBaht(minor));
        }

        [Theory]
        [InlineData("0")]
        [InlineData("1.234")]
        [InlineData("-1")]
        [InlineData("92233720368547759")]
        [InlineData("9999999999999999999999999999")]
        [InlineData("1,23")]
        [InlineData("12,34.50")]
        public void ParseMinor_RejectsInvalidOrOverflowAmount(string text)
        {
            Assert.Throws<FormatException>(() => MoneyAmount.ParseMinor(text));
        }

        [Fact]
        public void ParseMinor_InterpretsUngroupedDecimalAsBahtAndSatang()
        {
            Assert.Equal(123, MoneyAmount.ParseMinor("1.23"));
            Assert.Equal(0, MoneyAmount.ParseNonNegativeMinor("0.00"));
            Assert.Throws<FormatException>(() => MoneyAmount.ParseNonNegativeMinor("0,00"));
        }

        private static SureApiClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond)
        {
            return new SureApiClient(new Uri("https://localhost:7285/"), new FakeHandler(request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v1/bootstrap")
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson);
                }
                return respond(request);
            }));
        }

        private static HttpResponseMessage Reply(HttpStatusCode status, string json)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

            public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            {
                _respond = respond;
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(_respond(request));
            }
        }
    }
}
