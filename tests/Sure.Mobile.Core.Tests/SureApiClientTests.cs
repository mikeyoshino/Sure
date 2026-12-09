using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class SureApiClientTests
    {
        private static readonly Uri BaseAddress = new Uri("https://localhost:7285/");

        [Fact]
        public async Task BootstrapAsync_WhenServerReturns500_DoesNotReportSuccess()
        {
            using SureApiClient client = CreateClient((request) =>
                Reply(HttpStatusCode.InternalServerError, """{"success":false,"code":9000}"""));

            ApiResult<BootstrapResponse> result = await client.BootstrapAsync(CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(9000, result.ErrorCode);
            Assert.Equal(HttpStatusCode.InternalServerError, result.StatusCode);
            Assert.Null(client.Bootstrap);
        }

        [Fact]
        public async Task RequestOtpAsync_IncludesCookieCsrfAndCurrentPrivacyVersion()
        {
            List<RecordedRequest> requests = new List<RecordedRequest>();
            using SureApiClient client = CreateClient((request) =>
            {
                requests.Add(Record(request));
                if (requests.Count == 1)
                {
                    HttpResponseMessage response = Reply(HttpStatusCode.OK, BootstrapJson("anon-csrf"));
                    response.Headers.TryAddWithoutValidation("Set-Cookie", "Sure.Antiforgery=abc; Path=/; Secure; HttpOnly");
                    return response;
                }

                return Reply(HttpStatusCode.OK, """{"success":true,"data":{"challengeId":"challenge","phoneMasked":"***001","expiresAt":"2026-12-02T09:00:00Z","resendAvailableAt":"2026-12-02T08:55:30Z","remainingAttempts":5}}""");
            });

            Assert.True((await client.BootstrapAsync(CancellationToken.None)).IsSuccess);
            ApiResult<OtpChallengeResponse> result = await client.RequestOtpAsync("0900000001", CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("anon-csrf", requests[1].Csrf);
            Assert.Contains("Sure.Antiforgery=abc", requests[1].Cookie);
            Assert.Equal("/api/v1/auth/otp/requests", requests[1].Path);
            using JsonDocument body = JsonDocument.Parse(requests[1].Body!);
            Assert.Equal("0900000001", body.RootElement.GetProperty("phoneNumber").GetString());
            Assert.Equal("dev-v1", body.RootElement.GetProperty("privacyNoticeVersion").GetString());
            Assert.Equal(2, body.RootElement.EnumerateObject().Count());
        }

        [Fact]
        public async Task VerifyOtpAsync_PreservesStringOtpAndRefreshesCsrfAfterSignIn()
        {
            List<RecordedRequest> requests = new List<RecordedRequest>();
            using SureApiClient client = CreateClient((request) =>
            {
                requests.Add(Record(request));
                if (requests.Count == 1)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("anonymous"));
                }
                if (requests.Count == 2)
                {
                    HttpResponseMessage response = Reply(HttpStatusCode.OK, """{"success":true,"data":{"nextStep":"ready","member":{"id":"a458c452-66ba-4ec1-ae8d-a54b59eb8cf3","displayName":"Test","phoneE164":"+66900000001","phoneVerifiedAt":"2026-12-02T08:00:00Z","accountStatus":"active","sellerStatus":"not_started","sellerReadiness":{"canAcceptPayment":false,"blockingCodes":[2001]},"activeBankAccount":null},"registrationToken":null,"registrationExpiresAt":null}}""");
                    response.Headers.TryAddWithoutValidation("Set-Cookie", "__Host-Sure=session; Path=/; Secure; HttpOnly");
                    return response;
                }
                if (requests.Count == 3 || requests.Count == 5)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("member-csrf"));
                }

                return Reply(HttpStatusCode.OK, """{"success":true,"data":{}}""");
            });

            await client.BootstrapAsync(CancellationToken.None);
            ApiResult<AuthResultResponse> verification = await client.VerifyOtpAsync("challenge", "012345", CancellationToken.None);
            Assert.True(verification.IsSuccess);
            Assert.Equal("ready", verification.Data?.NextStep);
            Assert.Equal(3, requests.Count);
            Assert.True((await client.LogoutAsync(CancellationToken.None)).IsSuccess);
            using JsonDocument body = JsonDocument.Parse(requests[1].Body!);
            Assert.Equal("012345", body.RootElement.GetProperty("otp").GetString());
            Assert.Equal(2, body.RootElement.EnumerateObject().Count());
            Assert.Equal("/api/v1/bootstrap", requests[2].Path);
            Assert.Contains("__Host-Sure=session", requests[2].Cookie);
            Assert.Equal("member-csrf", requests[3].Csrf);
            Assert.Equal(5, requests.Count);
        }

        [Fact]
        public async Task RegisterAsync_SendsOnlyContinuationAndCurrentPolicyVersions()
        {
            RecordedRequest? registration = null;
            using SureApiClient client = CreateClient((request) =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf"));
                }
                if (request.RequestUri.AbsolutePath.EndsWith("registration", StringComparison.Ordinal))
                {
                    registration = Record(request);
                    return Reply(HttpStatusCode.UnprocessableEntity, """{"success":false,"code":1009}""");
                }

                throw new InvalidOperationException("Unexpected request");
            });

            await client.BootstrapAsync(CancellationToken.None);
            ApiResult<MemberResponse> result = await client.RegisterAsync("continuation", "สมชาย", true, CancellationToken.None);

            Assert.Equal(1009, result.ErrorCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, result.StatusCode);
            using JsonDocument body = JsonDocument.Parse(registration!.Body!);
            Assert.Equal("continuation", body.RootElement.GetProperty("registrationToken").GetString());
            Assert.Equal("สมชาย", body.RootElement.GetProperty("displayName").GetString());
            Assert.True(body.RootElement.GetProperty("acceptTerms").GetBoolean());
            Assert.Equal("dev-v1", body.RootElement.GetProperty("termsVersion").GetString());
            Assert.Equal("dev-v1", body.RootElement.GetProperty("privacyNoticeVersion").GetString());
            Assert.Equal(5, body.RootElement.EnumerateObject().Count());
        }

        [Fact]
        public async Task RequestOtpAsync_WhenThrottled_ReportsCodeAndRetryAfter()
        {
            using SureApiClient client = CreateClient((request) =>
            {
                if (request.Method == HttpMethod.Get)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf"));
                }

                HttpResponseMessage response = Reply(HttpStatusCode.TooManyRequests, """{"success":false,"code":1004}""");
                response.Headers.TryAddWithoutValidation("Retry-After", "30");
                return response;
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<OtpChallengeResponse> result = await client.RequestOtpAsync("0900000001", CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(1004, result.ErrorCode);
            Assert.Equal(TimeSpan.FromSeconds(30), result.RetryAfter);
        }

        [Theory]
        [InlineData(HttpStatusCode.Unauthorized, 1010)]
        [InlineData(HttpStatusCode.Forbidden, 9008)]
        [InlineData(HttpStatusCode.InternalServerError, 9000)]
        public async Task BootstrapAsync_WhenHttpFails_PreservesStatusAndErrorCode(HttpStatusCode status, int code)
        {
            using SureApiClient client = CreateClient((request) =>
                Reply(status, JsonSerializer.Serialize(new { success = false, code })));
            ApiResult<BootstrapResponse> result = await client.BootstrapAsync(CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Equal(status, result.StatusCode);
            Assert.Equal(code, result.ErrorCode);
        }

        [Fact]
        public async Task BootstrapAsync_WhenNetworkUnavailable_ReportsNetworkFailure()
        {
            using SureApiClient client = CreateClient((request) => throw new HttpRequestException("offline"));

            ApiResult<BootstrapResponse> result = await client.BootstrapAsync(CancellationToken.None);

            Assert.Equal(ApiFailureKind.Network, result.FailureKind);
            Assert.Null(result.Data);
        }

        [Fact]
        public async Task GetDashboardAsync_WhenServerOmitsAmounts_DoesNotShowInventedZeros()
        {
            using SureApiClient client = CreateClient((request) =>
                Reply(HttpStatusCode.OK, """{"success":true,"data":{"currency":"THB"}}"""));

            ApiResult<DashboardResponse> result = await client.GetDashboardAsync(CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Fact]
        public async Task BootstrapAsync_WhenMissingPolicyVersions_DoesNotAllowAuthRequests()
        {
            using SureApiClient client = CreateClient((request) =>
                Reply(HttpStatusCode.OK, """{"success":true,"data":{"csrfToken":"csrf"}}"""));

            ApiResult<BootstrapResponse> result = await client.BootstrapAsync(CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Null(client.Bootstrap);
        }

        [Fact]
        public async Task BootstrapAsync_WhenServerReturnsInvalidJson_PreservesHttpStatus()
        {
            using SureApiClient client = CreateClient((request) =>
                Reply(HttpStatusCode.BadGateway, "<html>proxy failure</html>"));

            ApiResult<BootstrapResponse> result = await client.BootstrapAsync(CancellationToken.None);

            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
            Assert.Equal(HttpStatusCode.BadGateway, result.StatusCode);
        }

        [Fact]
        public async Task RequestOtpAsync_WhenChallengeIsIncomplete_DoesNotAdvanceToOtpScreen()
        {
            using SureApiClient client = CreateClient((request) =>
            {
                if (request.Method == HttpMethod.Get)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf"));
                }

                return Reply(HttpStatusCode.OK, """{"success":true,"data":{}}""");
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<OtpChallengeResponse> result = await client.RequestOtpAsync(
                "0900000001", CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Fact]
        public async Task GetPolicyAsync_LoadsBootstrapPrivacyDocumentAsReadableText()
        {
            List<RecordedRequest> requests = new List<RecordedRequest>();
            using SureApiClient client = CreateClient((request) =>
            {
                requests.Add(Record(request));
                if (requests.Count == 1)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf"));
                }

                HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.OK);
                response.Content = new StringContent(
                    "<!doctype html><html><head><title>TEST</title></head><body><h1>Privacy</h1><p>Read &amp; accept.</p></body></html>",
                    Encoding.UTF8, "text/html");
                return response;
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PolicyTextResponse> result = await client.GetPolicyAsync(
                PolicyKind.Privacy, CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("dev-v1", result.Data?.Version);
            Assert.Contains("Privacy", result.Data?.Text);
            Assert.Contains("Read & accept.", result.Data?.Text);
            Assert.DoesNotContain("<", result.Data?.Text);
            Assert.Equal("/dev-policies/privacy.html", requests[1].Path);
        }

        [Theory]
        [InlineData("http://localhost:7285/dev-policies/privacy.html")]
        [InlineData("https://evil.example/dev-policies/privacy.html")]
        [InlineData("https://localhost:7286/dev-policies/privacy.html")]
        public async Task GetPolicyAsync_RefusesNonOriginOrInsecureDevelopmentUrl(string url)
        {
            int calls = 0;
            using SureApiClient client = CreateClient((request) =>
            {
                calls++;
                if (calls == 1)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf").Replace(
                        "https://localhost:7285/dev-policies/privacy.html", url, StringComparison.Ordinal));
                }

                throw new InvalidOperationException("Disallowed policy URL was requested.");
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PolicyTextResponse> result = await client.GetPolicyAsync(
                PolicyKind.Privacy, CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task GetPolicyAsync_RejectsResponseBeyondByteLimitWithoutContentLength()
        {
            using SureApiClient client = CreateClient((request) =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("bootstrap", StringComparison.Ordinal))
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf"));
                }

                HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.OK);
                response.Content = new StreamContent(new MemoryStream(
                    Encoding.UTF8.GetBytes(new string('x', 65537))));
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
                return response;
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<PolicyTextResponse> result = await client.GetPolicyAsync(
                PolicyKind.Terms, CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
        }

        [Fact]
        public async Task GetPolicyAsync_WhenProductionPolicyHasDifferentTrustedHost_DoesNotSendSessionCookie()
        {
            List<RecordedRequest> requests = new List<RecordedRequest>();
            using SureApiClient client = new SureApiClient(
                new Uri("https://api.sure.example/"), new FakeHandler((request) =>
                {
                    requests.Add(Record(request));
                    if (requests.Count == 1)
                    {
                        HttpResponseMessage response = Reply(HttpStatusCode.OK, BootstrapJson("csrf")
                            .Replace("https://localhost:7285/dev-policies/", "https://policies.sure.example/", StringComparison.Ordinal)
                            .Replace("dev-v1", "v2026", StringComparison.Ordinal));
                        response.Headers.TryAddWithoutValidation(
                            "Set-Cookie", "SharedCookie=secret; Domain=.sure.example; Path=/; Secure");
                        return response;
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("Privacy policy text", Encoding.UTF8, "text/plain")
                    };
                }), isProduction: true);
            Assert.True((await client.BootstrapAsync(CancellationToken.None)).IsSuccess);

            ApiResult<PolicyTextResponse> result = await client.GetPolicyAsync(
                PolicyKind.Privacy, CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal(2, requests.Count);
            Assert.Null(requests[1].Cookie);
        }

        [Fact]
        public void DevelopmentCertificatePin_OnlyAcceptsExactCertificateOnDevEndpoint()
        {
            using RSA rsa = RSA.Create(2048);
            CertificateRequest request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            string fingerprint = Convert.ToHexString(SHA256.HashData(certificate.RawData));

            Assert.True(DevelopmentCertificatePin.Matches(certificate, fingerprint, BaseAddress));
            Assert.False(DevelopmentCertificatePin.Matches(certificate, new string('0', 64), BaseAddress));
            Assert.False(DevelopmentCertificatePin.Matches(certificate, null, BaseAddress));
            Assert.False(DevelopmentCertificatePin.Matches(certificate, fingerprint, new Uri("https://localhost:7286/")));
            Assert.False(DevelopmentCertificatePin.Matches(certificate, fingerprint, new Uri("https://example.com:7285/")));
        }

        [Fact]
        public async Task BootstrapAsync_WhenOlderResponseArrivesLast_DoesNotReplaceCurrentIdentityToken()
        {
            TaskCompletionSource<HttpResponseMessage> oldResponse =
                new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            int calls = 0;
            using SureApiClient client = new SureApiClient(BaseAddress, new AsyncFakeHandler((request) =>
            {
                calls++;
                if (calls == 1)
                {
                    return oldResponse.Task;
                }

                return Task.FromResult(Reply(HttpStatusCode.OK, BootstrapJson("current")));
            }));

            Task<ApiResult<BootstrapResponse>> older = client.BootstrapAsync(CancellationToken.None);
            Assert.True((await client.BootstrapAsync(CancellationToken.None)).IsSuccess);
            oldResponse.SetResult(Reply(HttpStatusCode.OK, BootstrapJson("stale")));
            ApiResult<BootstrapResponse> oldResult = await older;

            Assert.False(oldResult.IsSuccess);
            Assert.Equal("current", client.Bootstrap?.CsrfToken);
        }

        [Fact]
        public async Task BootstrapAsync_WhenPageIsCancelled_RejectsLateCookieAndKeepsResumedSession()
        {
            TaskCompletionSource<HttpResponseMessage> oldResponse =
                new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            int calls = 0;
            string? requestCookie = null;
            using SureApiClient client = new SureApiClient(BaseAddress, new AsyncFakeHandler((request) =>
            {
                calls++;
                if (calls == 1)
                {
                    return oldResponse.Task;
                }
                if (calls == 2)
                {
                    HttpResponseMessage response = Reply(HttpStatusCode.OK, BootstrapJson("current"));
                    response.Headers.TryAddWithoutValidation(
                        "Set-Cookie", "Sure.Antiforgery=current; Path=/; Secure; HttpOnly");
                    return Task.FromResult(response);
                }

                requestCookie = Record(request).Cookie;
                return Task.FromResult(Reply(HttpStatusCode.OK,
                    """{"success":true,"data":{"challengeId":"challenge","phoneMasked":"***001","expiresAt":"2026-12-02T09:00:00Z","resendAvailableAt":"2026-12-02T08:55:30Z","remainingAttempts":5}}"""));
            }));
            PageRequestLifetime lifetime = new PageRequestLifetime();
            PageRequestLease oldLease = lifetime.Activate();
            Task<ApiResult<BootstrapResponse>> older = client.BootstrapAsync(oldLease.Token);
            lifetime.Deactivate();
            PageRequestLease resumed = lifetime.Activate();
            Assert.True((await client.BootstrapAsync(resumed.Token)).IsSuccess);
            HttpResponseMessage stale = Reply(HttpStatusCode.OK, BootstrapJson("stale"));
            stale.Headers.TryAddWithoutValidation(
                "Set-Cookie", "Sure.Antiforgery=stale; Path=/; Secure; HttpOnly");
            oldResponse.SetResult(stale);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await older);
            await client.RequestOtpAsync("0900000001", resumed.Token);

            Assert.Equal("current", client.Bootstrap?.CsrfToken);
            Assert.Contains("Sure.Antiforgery=current", requestCookie);
            Assert.DoesNotContain("Sure.Antiforgery=stale", requestCookie);
        }

        [Theory]
        [InlineData("version")]
        [InlineData("dev-path")]
        [InlineData("loopback")]
        public async Task BootstrapAsync_InProduction_RejectsDevelopmentPolicy(string variant)
        {
            string json = BootstrapJson("csrf")
                .Replace("https://localhost:7285/dev-policies/", "https://api.sure.example/policies/", StringComparison.Ordinal)
                .Replace("dev-v1", "v2026", StringComparison.Ordinal);
            if (variant == "version")
            {
                json = json.Replace("\"version\":\"v2026\"", "\"version\":\"dev-v1\"", StringComparison.Ordinal);
            }
            else if (variant == "dev-path")
            {
                json = json.Replace("https://api.sure.example/policies/", "https://api.sure.example/dev-policies/", StringComparison.Ordinal);
            }
            else
            {
                json = json.Replace("https://api.sure.example/policies/", "https://localhost:7285/policies/", StringComparison.Ordinal);
            }

            using SureApiClient client = new SureApiClient(new Uri("https://api.sure.example/"),
                new FakeHandler((request) => Reply(HttpStatusCode.OK, json)), isProduction: true);

            ApiResult<BootstrapResponse> result = await client.BootstrapAsync(CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(ApiFailureKind.Protocol, result.FailureKind);
            Assert.Null(client.Bootstrap);
        }

        [Fact]
        public async Task BootstrapAsync_WhenDigitalCapabilityMissing_DisablesDigitalTrading()
        {
            using SureApiClient client = CreateClient((request) =>
                Reply(HttpStatusCode.OK, BootstrapJson("csrf")));

            ApiResult<BootstrapResponse> result = await client.BootstrapAsync(CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.False(result.Data!.Capabilities.DigitalTradingEnabled);
        }

        [Fact]
        public async Task GetGamesAsync_WhenSearching_EncodesQueryAndDoesNotUseDemoCatalog()
        {
            Uri? requested = null;
            using SureApiClient client = CreateClient((request) =>
            {
                requested = request.RequestUri;
                return Reply(HttpStatusCode.OK,
                    """{"success":true,"data":{"items":[],"nextCursor":null}}""");
            });

            ApiResult<GameListResponse> result = await client.GetGamesAsync(
                "เกม & test", 20, null, CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Empty(result.Data!.Items);
            Assert.Equal("/api/v1/games", requested!.AbsolutePath);
            Assert.Contains("q=", requested.Query);
            Assert.Contains("%26", requested.Query);
            Assert.Contains("limit=20", requested.Query);
        }

        [Fact]
        public async Task AddGameAsync_UsesAuthenticatedMutationAndCsrf()
        {
            RecordedRequest? mutation = null;
            using SureApiClient client = CreateClient((request) =>
            {
                if (request.Method == HttpMethod.Get)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf"));
                }

                mutation = Record(request);
                return Reply(HttpStatusCode.Created,
                    """{"success":true,"data":{"id":"a458c452-66ba-4ec1-ae8d-a54b59eb8cf3","name":"Sure Quest"}}""");
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<GameResponse> result = await client.AddGameAsync(
                "Sure Quest", CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("/api/v1/games", mutation!.Path);
            Assert.Equal("csrf", mutation.Csrf);
            using JsonDocument body = JsonDocument.Parse(mutation.Body!);
            Assert.Equal("Sure Quest", body.RootElement.GetProperty("name").GetString());
            Assert.Single(body.RootElement.EnumerateObject());
        }

        [Fact]
        public async Task GetOrdersAsync_WhenProductTypeAll_OmitsParameterButRetainsStatus()
        {
            Uri? requested = null;
            using SureApiClient client = CreateClient((request) =>
            {
                requested = request.RequestUri;
                return Reply(HttpStatusCode.OK,
                    """{"success":true,"data":{"items":[],"nextCursor":null}}""");
            });

            ApiResult<OrderListResponse> result = await client.GetOrdersAsync(
                "buyer", "inspection", null, null, 20, null, CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Contains("role=buyer", requested!.Query);
            Assert.Contains("status=inspection", requested.Query);
            Assert.DoesNotContain("productType=", requested.Query);
            Assert.DoesNotContain("deliveryStatus=", requested.Query);
        }

        [Fact]
        public async Task SaveDigitalDeliveryAsync_SendsSecretOnlyThroughDedicatedMutation()
        {
            RecordedRequest? mutation = null;
            Guid productId = Guid.NewGuid();
            using SureApiClient client = CreateClient((request) =>
            {
                if (request.Method == HttpMethod.Get)
                {
                    return Reply(HttpStatusCode.OK, DigitalBootstrapJson("csrf"));
                }

                mutation = Record(request);
                return Reply(HttpStatusCode.OK,
                    """{"success":true,"data":{"productId":"PRODUCT_ID","revision":2,"digitalDeliveryDraft":{"hasContent":true,"payloadVersion":1,"updatedAt":"2026-12-03T03:00:00Z"}}}"""
                        .Replace("PRODUCT_ID", productId.ToString("D"), StringComparison.Ordinal));
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<DigitalDeliveryDraftMutationResponse> result =
                await client.SaveDigitalDeliveryAsync(productId, 1, "  password\n", CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("/api/v1/products/" + productId + "/digital-delivery", mutation!.Path);
            Assert.Equal("csrf", mutation.Csrf);
            using JsonDocument body = JsonDocument.Parse(mutation.Body!);
            Assert.Equal("  password\n", body.RootElement.GetProperty("content").GetString());
            Assert.Equal(1, body.RootElement.GetProperty("expectedRevision").GetInt32());
            Assert.Equal(2, body.RootElement.EnumerateObject().Count());
            Assert.DoesNotContain("password", JsonSerializer.Serialize(result.Data));
        }

        [Fact]
        public async Task RevealDigitalDeliveryAsync_UsesExplicitAcknowledgmentAndOperationKey()
        {
            Guid orderId = Guid.NewGuid();
            Guid key = Guid.NewGuid();
            string? idempotencyHeader = null;
            RecordedRequest? mutation = null;
            using SureApiClient client = CreateClient((request) =>
            {
                if (request.Method == HttpMethod.Get)
                {
                    return Reply(HttpStatusCode.OK, DigitalBootstrapJson("csrf"));
                }

                mutation = Record(request);
                idempotencyHeader = request.Headers.GetValues("Idempotency-Key").Single();
                HttpResponseMessage response = Reply(HttpStatusCode.OK,
                    """{"success":true,"data":{"orderId":"ORDER_ID","content":"secret","firstRevealedAt":"2026-12-03T04:00:00Z","inspectionDeadlineAt":"2026-12-04T04:00:00Z"}}"""
                        .Replace("ORDER_ID", orderId.ToString("D"), StringComparison.Ordinal));
                response.Headers.TryAddWithoutValidation("Cache-Control", "private, no-store");
                return response;
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<DigitalDeliveryRevealResponse> result =
                await client.RevealDigitalDeliveryAsync(orderId, key, CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("secret", result.Data!.Content);
            Assert.Equal("csrf", mutation!.Csrf);
            Assert.Equal("/api/v1/orders/" + orderId + "/digital-delivery/reveal", mutation.Path);
            Assert.Equal(key.ToString("D"), idempotencyHeader);
            using JsonDocument body = JsonDocument.Parse(mutation.Body!);
            Assert.True(body.RootElement.GetProperty("acknowledgeInspectionStart").GetBoolean());
            Assert.Single(body.RootElement.EnumerateObject());
        }

        [Fact]
        public async Task SaveDigitalDeliveryAsync_WhenCapabilityDisabled_DoesNotSendSecret()
        {
            int calls = 0;
            using SureApiClient client = CreateClient((request) =>
            {
                calls++;
                if (request.Method == HttpMethod.Get)
                {
                    return Reply(HttpStatusCode.OK, BootstrapJson("csrf"));
                }

                throw new InvalidOperationException("Secret must not be sent while capability is disabled.");
            });
            await client.BootstrapAsync(CancellationToken.None);

            ApiResult<DigitalDeliveryDraftMutationResponse> result =
                await client.SaveDigitalDeliveryAsync(Guid.NewGuid(), 1, "secret", CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(4012, result.ErrorCode);
            Assert.Equal(1, calls);
        }

        private static SureApiClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> respond)
        {
            return new SureApiClient(BaseAddress, new FakeHandler(respond));
        }

        private static HttpResponseMessage Reply(HttpStatusCode status, string json)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }

        private static string BootstrapJson(string csrf)
        {
            return """{"success":true,"data":{"csrfToken":"CSRF_PLACEHOLDER","policies":{"terms":{"version":"dev-v1","url":"https://localhost:7285/dev-policies/terms.html"},"privacy":{"version":"dev-v1","url":"https://localhost:7285/dev-policies/privacy.html"},"dealTerms":{"version":"dev-v1","url":"https://localhost:7285/dev-policies/deal-terms.html"}},"limits":{"maxDisplayNameLength":40},"pricing":{"currency":"THB"},"auth":{"otpLength":6,"otpExpiresInSeconds":300,"otpResendAfterSeconds":30,"otpMaxAttempts":5},"paymentMethods":[],"carriers":[]}}""".Replace("CSRF_PLACEHOLDER", csrf, StringComparison.Ordinal);
        }

        private static string DigitalBootstrapJson(string csrf)
        {
            return BootstrapJson(csrf)
                .Replace("\"maxDisplayNameLength\":40",
                    "\"maxDisplayNameLength\":40,\"maxDigitalDeliveryBytes\":8000,\"maxGameNameLength\":100",
                    StringComparison.Ordinal)
                .Replace("\"carriers\":[]",
                    "\"carriers\":[],\"capabilities\":{\"digitalTradingEnabled\":true}",
                    StringComparison.Ordinal);
        }

        private static RecordedRequest Record(HttpRequestMessage request)
        {
            string? csrf = request.Headers.TryGetValues("X-CSRF-Token", out IEnumerable<string>? tokens)
                ? tokens.Single() : null;
            string? cookie = request.Headers.TryGetValues("Cookie", out IEnumerable<string>? cookies)
                ? cookies.Single() : null;
            return new RecordedRequest(request.RequestUri!.AbsolutePath, csrf, cookie,
                request.Content?.ReadAsStringAsync().GetAwaiter().GetResult());
        }

        private sealed record RecordedRequest(string Path, string? Csrf, string? Cookie, string? Body);

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

            public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            {
                _respond = respond;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(_respond(request));
            }
        }

        private sealed class AsyncFakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond;

            public AsyncFakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
            {
                _respond = respond;
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return _respond(request);
            }
        }
    }
}
