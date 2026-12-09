using System.Net;
using System.Text;
using System.Text.Json;
using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class OrderFlowTests
    {
        private static readonly Guid OrderId = Guid.Parse("7b20a646-015e-43cf-9120-034e65008a28");
        private static readonly Guid PaymentId = Guid.Parse("6b20a646-015e-43cf-9120-034e65008a28");
        private const string Bootstrap = """{"success":true,"data":{"csrfToken":"csrf","policies":{"terms":{"version":"v1","url":"https://localhost:7285/terms"},"privacy":{"version":"v1","url":"https://localhost:7285/privacy"},"dealTerms":{"version":"v1","url":"https://localhost:7285/deal"}},"limits":{"maxDisplayNameLength":40},"pricing":{"currency":"THB"},"auth":{"otpLength":6},"paymentMethods":["card"],"carriers":[{"code":"other","label":"อื่น ๆ","deliveryTrackingSupported":false}]}}""";
        private const string Order = """{"success":true,"data":{"id":"7b20a646-015e-43cf-9120-034e65008a28","orderNumber":"S-1","productId":"cd9b8013-0117-47a8-a9af-2208eaa71810","viewerRole":"buyer","status":"inspection","createdAt":"2026-12-01T01:00:00Z","updatedAt":"2026-12-01T01:00:00Z","reservationExpiresAt":null,"buyerConfirmedAt":null,"releaseEligibleAt":null,"agreement":{"productRevision":5,"product":{"title":"กล้อง","description":"ดี","condition":"good","hasDefects":true,"defectsDescription":"รอย","seller":{"displayName":"ผู้ขาย","verificationStatus":"verified"},"photos":[{"id":"152cbe8c-4959-45f6-9573-f87b89ed5016","url":"/photos/evidence","sortOrder":1,"caption":"ตำหนิ","isDefect":true}]},"amounts":{"currency":"THB","itemPriceMinor":10000,"shippingFeeMinor":500,"buyerFeeMinor":200,"sellerFeeMinor":0,"buyerTotalMinor":10700,"sellerTotalMinor":10500},"inspectionHours":24,"termsVersion":"v1","termsUrl":"https://localhost:7285/deal","agreedAt":"2026-12-01T01:00:00Z"},"shipment":{"recipient":{"name":"Buyer","phoneE164":"+66900000001","address":"123 Some Street"},"carrier":"other","trackingNumber":"TRACK123","shippedAt":"2026-12-01T02:00:00Z","deliveredAt":"2026-12-01T03:00:00Z"},"inspectionDeadlineAt":"2026-12-02T03:00:00Z","payment":{"id":"6b20a646-015e-43cf-9120-034e65008a28","method":"card","status":"succeeded","amountMinor":10700,"currency":"THB","paidAt":"2026-12-01T01:30:00Z","appliedAt":"2026-12-01T01:31:00Z","refundedAt":null},"issue":null,"refundPending":false,"payout":{"status":"processing","amountMinor":10500,"currency":"THB","paidAt":null},"allowedActions":["confirm_receipt","report_issue"]}}""";
        private const string List = """{"success":true,"data":{"items":[{"id":"7b20a646-015e-43cf-9120-034e65008a28","orderNumber":"S-1","viewerRole":"seller","status":"shipped","title":"กล้อง","coverPhotoUrl":"/photos/evidence","itemPriceMinor":10000,"buyerTotalMinor":10700,"sellerTotalMinor":10500,"currency":"THB","payoutStatus":null,"createdAt":"2026-12-01T01:00:00Z"}],"nextCursor":"abc+/="}}""";

        [Fact]
        public async Task GetOrdersAsync_UsesMemberRoleStatusAndEncodedCursor()
        {
            string? path = null;
            using SureApiClient client = Client(request =>
            {
                path = request.RequestUri!.PathAndQuery;
                return Reply(HttpStatusCode.OK, List);
            });

            ApiResult<OrderListResponse> result = await client.GetOrdersAsync("seller", "shipped", 20, "prior+/=", CancellationToken.None);

            Assert.Equal("/api/v1/me/orders?role=seller&status=shipped&limit=20&cursor=prior%2B%2F%3D", path);
            Assert.Equal("abc+/=", result.Data?.NextCursor);
            Assert.Equal("seller", Assert.Single(result.Data!.Items).ViewerRole);
        }

        [Theory]
        [InlineData("staff")]
        [InlineData("")]
        public async Task GetOrdersAsync_RejectsUnsupportedRoleWithoutRequest(string role)
        {
            int calls = 0;
            using SureApiClient client = Client(request =>
            {
                calls++;
                return Reply(HttpStatusCode.OK, List);
            });

            await Assert.ThrowsAsync<ArgumentException>(() => client.GetOrdersAsync(role, null, 20, null, CancellationToken.None));

            Assert.Equal(0, calls);
        }

        [Fact]
        public async Task GetOrderAsync_ParsesImmutableAgreementTimelineAndPendingPayout()
        {
            using SureApiClient client = Client(request => Reply(HttpStatusCode.OK, Order));

            ApiResult<OrderResponse> result = await client.GetOrderAsync(OrderId, CancellationToken.None);

            Assert.Equal(5, result.Data?.Agreement.ProductRevision);
            Assert.True(Assert.Single(result.Data!.Agreement.Product.Photos).IsDefect);
            Assert.Equal(10700, result.Data.Agreement.Amounts.BuyerTotalMinor);
            Assert.Equal("processing", result.Data.Payout?.Status);
            Assert.NotNull(result.Data.Payment?.AppliedAt);
            Assert.Equal("123 Some Street", result.Data.Shipment.Recipient?.Address);
            Assert.Equal(2, result.Data.AllowedActions.Length);
        }

        [Fact]
        public async Task GetOrderAsync_PreservesRefundPendingAndResolvedIssueSeparatelyFromPayout()
        {
            string payload = Order.Replace(
                "\"issue\":null,\"refundPending\":false,\"payout\":{\"status\":\"processing\"",
                "\"issue\":{\"description\":\"damaged\",\"openedAt\":\"2026-12-01T04:00:00Z\",\"resolution\":\"refund_buyer\",\"resolvedAt\":\"2026-12-01T05:00:00Z\"},\"refundPending\":true,\"payout\":{\"status\":\"processing\"");
            using SureApiClient client = Client(request => Reply(HttpStatusCode.OK, payload));

            ApiResult<OrderResponse> result = await client.GetOrderAsync(OrderId, CancellationToken.None);

            Assert.True(result.Data!.RefundPending);
            Assert.Equal("refund_buyer", result.Data.Issue?.Resolution);
            Assert.Null(result.Data.Payment?.RefundedAt);
            Assert.Null(result.Data.Payout?.PaidAt);
        }

        [Fact]
        public async Task GetOrdersAsync_MissingItemsIsProtocolError()
        {
            using SureApiClient client = Client(request => Reply(HttpStatusCode.OK, """{"success":true,"data":{"nextCursor":null}}"""));

            ApiResult<OrderListResponse> result = await client.GetOrdersAsync("buyer", null, 20, null, CancellationToken.None);

            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Fact]
        public async Task CreateOrderAsync_WhenQuoteAbsent_DoesNotSendRequest()
        {
            int calls = 0;
            using SureApiClient client = Client(request =>
            {
                calls++;
                return Reply(HttpStatusCode.Created, Order);
            });
            DealResponse deal = new DealResponse
            {
                ProductId = Guid.NewGuid(),
                Revision = 1,
                Status = "active",
                Product = new ProductSnapshotResponse(),
                Amounts = new AmountResponse { Currency = "THB" },
                CanCheckout = false,
                CheckoutBlockCode = 5002,
                Quote = null
            };

            ApiResult<OrderResponse> result = await client.CreateOrderAsync(
                deal, new OrderRecipientRequest { Name = "Buyer", PhoneNumber = "0900000001", Address = "123 Some Street" },
                true, CancellationToken.None);

            Assert.Equal(5002, result.ErrorCode);
            Assert.Equal(0, calls);
        }

        [Theory]
        [InlineData(3002, HttpStatusCode.Conflict)]
        [InlineData(2001, HttpStatusCode.Conflict)]
        [InlineData(5002, HttpStatusCode.UnprocessableEntity)]
        public async Task CreateOrderAsync_BlockedQuotePreservesReasonableHttpStatus(
            int blockCode, HttpStatusCode expectedStatus)
        {
            using SureApiClient client = Client(request =>
            {
                throw new InvalidOperationException("Blocked checkout must not send requests.");
            });
            DealResponse deal = new DealResponse
            {
                ProductId = Guid.NewGuid(),
                Revision = 1,
                Status = "active",
                Product = new ProductSnapshotResponse(),
                Amounts = new AmountResponse { Currency = "THB" },
                CanCheckout = false,
                CheckoutBlockCode = blockCode,
                Quote = null
            };

            ApiResult<OrderResponse> result = await client.CreateOrderAsync(
                deal, new OrderRecipientRequest(), true, CancellationToken.None);

            Assert.Equal(blockCode, result.ErrorCode);
            Assert.Equal(expectedStatus, result.StatusCode);
        }

        [Fact]
        public async Task CreateOrderAsync_SendsOnlyServerQuoteRecipientAndAcceptance()
        {
            string? body = null;
            string? csrf = null;
            using SureApiClient client = Client(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, Bootstrap);
                }
                body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                csrf = request.Headers.GetValues("X-CSRF-Token").Single();
                return Reply(HttpStatusCode.Created, Order);
            });
            await client.BootstrapAsync(CancellationToken.None);
            DealResponse deal = new DealResponse
            {
                ProductId = Guid.NewGuid(),
                Revision = 5,
                Status = "active",
                Product = new ProductSnapshotResponse(),
                Amounts = new AmountResponse { Currency = "THB" },
                CanCheckout = true,
                Quote = new QuoteResponse { Token = "signed", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10), AvailablePaymentMethods = ["card"] }
            };

            ApiResult<OrderResponse> result = await client.CreateOrderAsync(
                deal, new OrderRecipientRequest { Name = "Buyer", PhoneNumber = "0900000001", Address = "123 Some Street" },
                true, CancellationToken.None);

            using JsonDocument json = JsonDocument.Parse(body!);
            Assert.Equal(3, json.RootElement.EnumerateObject().Count());
            Assert.Equal("signed", json.RootElement.GetProperty("quoteToken").GetString());
            Assert.Equal(3, json.RootElement.GetProperty("recipient").EnumerateObject().Count());
            Assert.Equal("csrf", csrf);
            Assert.Equal(OrderId, result.Data?.Id);
        }

        [Fact]
        public async Task CreateOrderAsync_HandsetThinksQuoteExpired_ServerStillDecides4004()
        {
            int orderRequests = 0;
            using SureApiClient client = Client(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, Bootstrap);
                }
                orderRequests++;
                return Reply(HttpStatusCode.Conflict, """{"success":false,"code":4004}""");
            });
            await client.BootstrapAsync(CancellationToken.None);
            DealResponse deal = new DealResponse
            {
                ProductId = Guid.NewGuid(),
                Revision = 5,
                Status = "active",
                Product = new ProductSnapshotResponse(),
                Amounts = new AmountResponse { Currency = "THB" },
                CanCheckout = true,
                Quote = new QuoteResponse
                {
                    Token = "signed",
                    ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1),
                    AvailablePaymentMethods = ["card"]
                }
            };

            ApiResult<OrderResponse> result = await client.CreateOrderAsync(
                deal, new OrderRecipientRequest { Name = "Buyer", PhoneNumber = "0900000001", Address = "123 Some Street" },
                true, CancellationToken.None);

            Assert.Equal(1, orderRequests);
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
            Assert.Equal(4004, result.ErrorCode);
        }

        [Fact]
        public async Task StartPaymentAsync_OnlyAdvertisedMethodUsesUuidIdempotencyHeader()
        {
            string? key = null;
            string? body = null;
            int calls = 0;
            using SureApiClient client = Client(request =>
            {
                calls++;
                if (calls == 1)
                {
                    return Reply(HttpStatusCode.OK, Bootstrap);
                }
                key = request.Headers.GetValues("Idempotency-Key").Single();
                body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return Reply(HttpStatusCode.Accepted, """{"success":true,"data":{"payment":{"id":"6b20a646-015e-43cf-9120-034e65008a28","method":"card","status":"pending","amountMinor":10700,"currency":"THB"},"nextAction":null,"retryAfterSeconds":30}}""");
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PaymentActionResponse> blocked = await client.StartPaymentAsync(OrderId, "promptpay", Guid.NewGuid(), CancellationToken.None);
            ApiResult<PaymentActionResponse> started = await client.StartPaymentAsync(OrderId, "card", Guid.NewGuid(), CancellationToken.None);

            Assert.Equal(5002, blocked.ErrorCode);
            Assert.Equal(2, calls);
            Assert.True(Guid.TryParse(key, out _));
            Assert.Equal("""{"method":"card"}""", body);
            Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
            Assert.Equal(30, started.Data?.RetryAfterSeconds);
        }

        [Fact]
        public async Task StartPaymentAsync_SameKeyCanRecoverUncertainOutcome()
        {
            List<string> keys = [];
            using SureApiClient client = Client(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, Bootstrap);
                }
                keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
                return Reply(HttpStatusCode.Accepted, """{"success":true,"data":{"payment":{"id":"6b20a646-015e-43cf-9120-034e65008a28","method":"card","status":"pending","amountMinor":10700,"currency":"THB"},"nextAction":null,"retryAfterSeconds":30}}""");
            });
            await client.BootstrapAsync(CancellationToken.None);
            Guid key = Guid.NewGuid();

            await client.StartPaymentAsync(OrderId, "card", key, CancellationToken.None);
            await client.StartPaymentAsync(OrderId, "card", key, CancellationToken.None);

            Assert.Equal([key.ToString("D"), key.ToString("D")], keys);
        }

        [Fact]
        public async Task StartPaymentAsync_WhenBootstrapHasNoMethods_DoesNotStartAttempt()
        {
            int calls = 0;
            using SureApiClient client = Client(request =>
            {
                calls++;
                return Reply(HttpStatusCode.OK, Bootstrap.Replace(
                    "\"paymentMethods\":[\"card\"]", "\"paymentMethods\":[]"));
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PaymentActionResponse> result = await client.StartPaymentAsync(
                OrderId, "card", Guid.NewGuid(), CancellationToken.None);

            Assert.Equal(5002, result.ErrorCode);
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task GetOrderAsync_RequestCancellationPropagates()
        {
            using SureApiClient client = new SureApiClient(
                new Uri("https://localhost:7285/"), new WaitingHandler());
            using CancellationTokenSource cancellation = new CancellationTokenSource();

            Task<ApiResult<OrderResponse>> pending = client.GetOrderAsync(OrderId, cancellation.Token);
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }

        [Fact]
        public async Task SubmitShipmentAsync_RejectsCarrierNotInBootstrap()
        {
            int calls = 0;
            using SureApiClient client = Client(request =>
            {
                calls++;
                return Reply(HttpStatusCode.OK, Bootstrap);
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<OrderResponse> result = await client.SubmitShipmentAsync(OrderId, "fake_carrier", "TRACK123", CancellationToken.None);

            Assert.Equal(6001, result.ErrorCode);
            Assert.Equal(1, calls);
        }

        [Theory]
        [InlineData(4001, "ไม่พบ")]
        [InlineData(5004, "รอผล")]
        [InlineData(6004, "ส่งถึง")]
        [InlineData(7001, "ตรวจรับ")]
        [InlineData(7002, "หมด")]
        [InlineData(7008, "ปัญหา")]
        [InlineData(8003, "ดำเนินการ")]
        public void OrderErrorText_KnownCodeExplainsStateWithoutClaimingSuccess(int code, string expected)
        {
            Assert.Contains(expected, OrderErrorText.Get(code));
        }

        [Fact]
        public async Task GetPhotoBytesAsync_UsesPinnedClientTransportWithoutMemberCookie()
        {
            string? cookie = null;
            using SureApiClient client = Client(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    HttpResponseMessage bootstrap = Reply(HttpStatusCode.OK, Bootstrap);
                    bootstrap.Headers.TryAddWithoutValidation("Set-Cookie", "__Host-Sure=private; Path=/; Secure");
                    return bootstrap;
                }
                cookie = request.Headers.TryGetValues("Cookie", out var cookies) ? cookies.Single() : null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([1, 2, 3])
                    {
                        Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png") }
                    }
                };
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PhotoBytesResponse> result = await client.GetPhotoBytesAsync("/photos/evidence", CancellationToken.None);

            Assert.Null(cookie);
            Assert.Equal([1, 2, 3], result.Data?.Bytes);
        }

        [Fact]
        public async Task ResumePaymentAsync_ReadsExistingAttemptWithoutMutation()
        {
            string? path = null;
            using SureApiClient client = Client(request =>
            {
                path = request.Method + " " + request.RequestUri!.AbsolutePath;
                return Reply(HttpStatusCode.OK, """{"success":true,"data":{"payment":{"id":"6b20a646-015e-43cf-9120-034e65008a28","method":"card","status":"processing","amountMinor":10700,"currency":"THB"},"nextAction":null,"retryAfterSeconds":10}}""");
            });

            ApiResult<PaymentActionResponse> result = await client.ResumePaymentAsync(OrderId, PaymentId, CancellationToken.None);

            Assert.Equal("GET /api/v1/orders/" + OrderId + "/payments/" + PaymentId, path);
            Assert.Null(result.Data?.NextAction);
        }

        [Theory]
        [InlineData("shipment", "PUT", "carrier", "other")]
        [InlineData("receipt", "POST", "accepted", "true")]
        [InlineData("issue", "POST", "description", "damaged")]
        public async Task OrderActions_UseOwnedOrderPathAndExpectedBody(
            string action, string method, string field, string value)
        {
            string? path = null;
            string? body = null;
            using SureApiClient client = Client(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, Bootstrap);
                }
                path = request.Method + " " + request.RequestUri.AbsolutePath;
                body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert.Equal("csrf", request.Headers.GetValues("X-CSRF-Token").Single());
                return Reply(action == "issue" ? HttpStatusCode.Created : HttpStatusCode.OK, Order);
            });
            await client.BootstrapAsync(CancellationToken.None);

            if (action == "shipment")
            {
                await client.SubmitShipmentAsync(OrderId, "other", "TRACK123", CancellationToken.None);
            }
            else if (action == "receipt")
            {
                await client.ConfirmReceiptAsync(OrderId, CancellationToken.None);
            }
            else
            {
                await client.ReportIssueAsync(OrderId, "damaged", CancellationToken.None);
            }

            Assert.StartsWith(method + " /api/v1/orders/" + OrderId, path);
            using JsonDocument json = JsonDocument.Parse(body!);
            Assert.Equal(action == "shipment" ? 2 : 1, json.RootElement.EnumerateObject().Count());
            Assert.Equal(value, json.RootElement.GetProperty(field).ToString().ToLowerInvariant());
            if (action == "shipment")
            {
                Assert.Equal("TRACK123", json.RootElement.GetProperty("trackingNumber").GetString());
            }
        }

        [Theory]
        [InlineData(HttpStatusCode.Forbidden, 9008)]
        [InlineData(HttpStatusCode.Conflict, 7002)]
        [InlineData(HttpStatusCode.NotFound, 4001)]
        public async Task ReportIssueAsync_PreservesFailureStatusAndCode(HttpStatusCode status, int code)
        {
            using SureApiClient client = Client(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, Bootstrap);
                }
                return Reply(status, JsonSerializer.Serialize(new { success = false, code }));
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<OrderResponse> result = await client.ReportIssueAsync(OrderId, "damaged", CancellationToken.None);

            Assert.Equal(status, result.StatusCode);
            Assert.Equal(code, result.ErrorCode);
        }

        private static SureApiClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond)
        {
            return new SureApiClient(new Uri("https://localhost:7285/"), new FakeHandler(respond));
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

        private sealed class WaitingHandler : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("Request was expected to be cancelled.");
            }
        }
    }
}
