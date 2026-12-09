using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sure.Mobile.Core
{
    public sealed class SureApiClient : IDisposable
    {
        private const int MaxPolicyBytes = 65536;
        private const int MaxPhotoBytes = 10 * 1024 * 1024;
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private readonly HttpClient _httpClient;
        private readonly Uri _baseAddress;
        private readonly bool _isProduction;
        private string? _csrfToken;
        private long _bootstrapVersion;

        public BootstrapResponse? Bootstrap { get; private set; }

        public SureApiClient(Uri baseAddress, HttpMessageHandler? transport = null, bool isProduction = false)
        {
            if (baseAddress.Scheme != Uri.UriSchemeHttps)
            {
                throw new ArgumentException("Sure API requires HTTPS.", nameof(baseAddress));
            }

            _baseAddress = baseAddress;
            _isProduction = isProduction;
            HttpMessageHandler inner = transport ?? new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false
            };
            _httpClient = new HttpClient(new SessionCookieHandler(new CookieContainer(), inner))
            {
                BaseAddress = baseAddress,
                Timeout = TimeSpan.FromSeconds(20)
            };
        }

        public async Task<ApiResult<BootstrapResponse>> BootstrapAsync(CancellationToken cancellationToken)
        {
            long version = Interlocked.Increment(ref _bootstrapVersion);
            Bootstrap = null;
            _csrfToken = null;
            ApiResult<BootstrapResponse> result = await SendAsync<BootstrapResponse>(
                HttpMethod.Get, "api/v1/bootstrap", null, false, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (version != Volatile.Read(ref _bootstrapVersion))
            {
                return ApiResult<BootstrapResponse>.ProtocolError(result.StatusCode);
            }

            if (result.IsSuccess && result.Data != null &&
                !string.IsNullOrWhiteSpace(result.Data.CsrfToken) &&
                PoliciesAreAvailable(result.Data.Policies) &&
                result.Data.Auth.OtpLength > 0 &&
                result.Data.Limits.MaxDisplayNameLength > 0 &&
                result.Data.Pricing.Currency == "THB")
            {
                Bootstrap = result.Data;
                _csrfToken = result.Data.CsrfToken;
                return result;
            }

            if (result.IsSuccess)
            {
                return ApiResult<BootstrapResponse>.ProtocolError(result.StatusCode);
            }

            return result;
        }

        private bool PoliciesAreAvailable(BootstrapPolicies? policies)
        {
            if (policies == null)
            {
                return false;
            }

            PolicyDocument?[] documents = [policies.Terms, policies.Privacy, policies.DealTerms];
            foreach (PolicyDocument? document in documents)
            {
                if (document == null ||
                    string.IsNullOrWhiteSpace(document.Version) ||
                    !Uri.TryCreate(document.Url, UriKind.Absolute, out Uri? address) ||
                    address.Scheme != Uri.UriSchemeHttps ||
                    !string.IsNullOrEmpty(address.UserInfo) ||
                    !string.IsNullOrEmpty(address.Fragment))
                {
                    return false;
                }

                if (_isProduction)
                {
                    if (document.Version.StartsWith("dev-", StringComparison.OrdinalIgnoreCase) ||
                        address.IsLoopback ||
                        address.LocalPath.StartsWith("/dev-policies/", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                else if (address.IdnHost != _baseAddress.IdnHost ||
                         address.Port != _baseAddress.Port)
                {
                    return false;
                }
            }

            return true;
        }

        public async Task<ApiResult<OtpChallengeResponse>> RequestOtpAsync(
            string phoneNumber, CancellationToken cancellationToken)
        {
            if (Bootstrap == null)
            {
                return ApiResult<OtpChallengeResponse>.ProtocolError(null);
            }

            ApiResult<OtpChallengeResponse> result = await SendAsync<OtpChallengeResponse>(
                HttpMethod.Post, "api/v1/auth/otp/requests",
                new { phoneNumber, privacyNoticeVersion = Bootstrap.Policies.Privacy.Version },
                true, cancellationToken);
            if (result.IsSuccess && result.Data != null &&
                (string.IsNullOrWhiteSpace(result.Data.ChallengeId) ||
                 string.IsNullOrWhiteSpace(result.Data.PhoneMasked) ||
                 result.Data.ExpiresAt == default ||
                 result.Data.ResendAvailableAt == default ||
                 result.Data.RemainingAttempts <= 0))
            {
                return ApiResult<OtpChallengeResponse>.ProtocolError(result.StatusCode);
            }

            return result;
        }

        public async Task<ApiResult<AuthResultResponse>> VerifyOtpAsync(
            string challengeId, string otp, CancellationToken cancellationToken)
        {
            ApiResult<AuthResultResponse> result = await SendAsync<AuthResultResponse>(
                HttpMethod.Post, "api/v1/auth/otp/verifications",
                new { challengeId, otp }, true, cancellationToken);
            if (!result.IsSuccess || result.Data == null)
            {
                return result;
            }

            if (result.Data.NextStep == "ready" && result.Data.Member != null)
            {
                ApiResult<BootstrapResponse> refreshed = await BootstrapAsync(cancellationToken);
                if (!refreshed.IsSuccess)
                {
                    return ApiResult<AuthResultResponse>.FromFailure(refreshed);
                }
            }
            else if (result.Data.NextStep != "complete_profile" ||
                     string.IsNullOrWhiteSpace(result.Data.RegistrationToken))
            {
                return ApiResult<AuthResultResponse>.ProtocolError(result.StatusCode);
            }

            return result;
        }

        public async Task<ApiResult<MemberResponse>> RegisterAsync(
            string registrationToken, string displayName, bool acceptTerms,
            CancellationToken cancellationToken)
        {
            if (Bootstrap == null)
            {
                return ApiResult<MemberResponse>.ProtocolError(null);
            }

            ApiResult<MemberResponse> result = await SendAsync<MemberResponse>(
                HttpMethod.Post, "api/v1/auth/registration",
                new
                {
                    registrationToken,
                    displayName,
                    acceptTerms,
                    termsVersion = Bootstrap.Policies.Terms.Version,
                    privacyNoticeVersion = Bootstrap.Policies.Privacy.Version
                }, true, cancellationToken);
            if (result.IsSuccess)
            {
                ApiResult<BootstrapResponse> refreshed = await BootstrapAsync(cancellationToken);
                if (!refreshed.IsSuccess)
                {
                    return ApiResult<MemberResponse>.FromFailure(refreshed);
                }
            }

            return result;
        }

        public async Task<ApiResult<MemberResponse>> GetMeAsync(CancellationToken cancellationToken)
        {
            return await SendAsync<MemberResponse>(
                HttpMethod.Get, "api/v1/me", null, false, cancellationToken);
        }

        public async Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken)
        {
            return await SendAsync<DashboardResponse>(
                HttpMethod.Get, "api/v1/me/dashboard", null, false, cancellationToken);
        }

        public async Task<ApiResult<BuyerDashboardResponse>> GetBuyerDashboardAsync(
            CancellationToken cancellationToken)
        {
            ApiResult<BuyerDashboardResponse> result = await SendAsync<BuyerDashboardResponse>(
                HttpMethod.Get, "api/v1/me/dashboard?role=buyer", null, false, cancellationToken);
            if (result.IsSuccess && result.Data?.Role != "buyer")
            {
                return ApiResult<BuyerDashboardResponse>.ProtocolError(result.StatusCode);
            }

            return result;
        }

        public async Task<ApiResult<ProductListResponse>> GetProductsAsync(
            string? status, int limit, string? cursor, CancellationToken cancellationToken)
        {
            return await GetProductsAsync(status, null, limit, cursor, cancellationToken);
        }

        public async Task<ApiResult<ProductListResponse>> GetProductsAsync(
            string? status, string? productType, int limit, string? cursor,
            CancellationToken cancellationToken)
        {
            if (limit < 1 || limit > 50)
            {
                throw new ArgumentOutOfRangeException(nameof(limit));
            }
            ValidateProductType(productType);

            string path = "api/v1/me/products?";
            if (!string.IsNullOrEmpty(status))
            {
                path += "status=" + Uri.EscapeDataString(status) + "&";
            }
            if (productType != null)
            {
                path += "productType=" + productType + "&";
            }
            path += "limit=" + limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(cursor))
            {
                path += "&cursor=" + Uri.EscapeDataString(cursor);
            }

            ApiResult<ProductListResponse> result = await SendAsync<ProductListResponse>(
                HttpMethod.Get, path, null, false, cancellationToken);
            if (result.IsSuccess && result.Data?.Items == null)
            {
                return ApiResult<ProductListResponse>.ProtocolError(result.StatusCode);
            }
            return result;
        }

        public async Task<ApiResult<GameListResponse>> GetGamesAsync(
            string? query, int limit, string? cursor, CancellationToken cancellationToken)
        {
            if (limit < 1 || limit > 30)
            {
                throw new ArgumentOutOfRangeException(nameof(limit));
            }

            string path = "api/v1/games?limit=" +
                limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (query != null)
            {
                path += "&q=" + Uri.EscapeDataString(query);
            }
            if (cursor != null)
            {
                path += "&cursor=" + Uri.EscapeDataString(cursor);
            }

            ApiResult<GameListResponse> result = await SendAsync<GameListResponse>(
                HttpMethod.Get, path, null, false, cancellationToken);
            if (result.IsSuccess && result.Data?.Items == null)
            {
                return ApiResult<GameListResponse>.ProtocolError(result.StatusCode);
            }

            return result;
        }

        public async Task<ApiResult<GameResponse>> AddGameAsync(
            string name, CancellationToken cancellationToken)
        {
            return await SendAsync<GameResponse>(
                HttpMethod.Post, "api/v1/games", new { name }, true, cancellationToken);
        }

        public async Task<ApiResult<DealResponse>> GetDealAsync(
            string shareToken, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(shareToken))
            {
                return ApiResult<DealResponse>.ProtocolError(null);
            }

            ApiResult<DealResponse> result = await SendAsync<DealResponse>(
                HttpMethod.Get, "api/v1/deals/" + Uri.EscapeDataString(shareToken),
                null, false, cancellationToken);
            if (result.IsSuccess && (result.Data?.Product == null ||
                result.Data.Amounts == null || result.Data.ProductId == Guid.Empty ||
                result.Data.Amounts.Currency != "THB" ||
                (!result.Data.CanCheckout && result.Data.Quote != null)))
            {
                return ApiResult<DealResponse>.ProtocolError(result.StatusCode);
            }
            return result;
        }

        public async Task<ApiResult<OrderResponse>> CreateOrderAsync(
            DealResponse deal, OrderRecipientRequest? recipient, bool agreementAccepted,
            CancellationToken cancellationToken)
        {
            if (!CheckoutSubmission.CanAttempt(deal))
            {
                HttpStatusCode status = HttpStatusCode.UnprocessableEntity;
                if (deal.CheckoutBlockCode is 2001 or 2002 or 2003 or 3002 or 3003)
                {
                    status = HttpStatusCode.Conflict;
                }
                return ApiResult<OrderResponse>.Failed(
                    status, deal.CheckoutBlockCode ?? 5002, null);
            }
            if (!agreementAccepted)
            {
                return ApiResult<OrderResponse>.Failed(
                    HttpStatusCode.UnprocessableEntity, 4005, null);
            }

            if (deal.Product.ProductType == "digital")
            {
                ApiResult<OrderResponse> digital = await SendAsync<OrderResponse>(
                    HttpMethod.Post, "api/v1/orders",
                    new { quoteToken = deal.Quote!.Token, agreementAccepted },
                    true, cancellationToken);
                return ValidateOrder(digital);
            }

            if (recipient == null)
            {
                return ApiResult<OrderResponse>.Failed(
                    HttpStatusCode.BadRequest, 9001, null);
            }

            ApiResult<OrderResponse> physical = await SendAsync<OrderResponse>(
                HttpMethod.Post, "api/v1/orders",
                new { quoteToken = deal.Quote!.Token, recipient, agreementAccepted },
                true, cancellationToken);
            return ValidateOrder(physical);
        }

        public async Task<ApiResult<OrderListResponse>> GetOrdersAsync(
            string role, string? status, int limit, string? cursor,
            CancellationToken cancellationToken)
        {
            return await GetOrdersAsync(role, status, null, null, limit, cursor, cancellationToken);
        }

        public async Task<ApiResult<OrderListResponse>> GetOrdersAsync(
            string role, string? status, string? productType, string? deliveryStatus,
            int limit, string? cursor, CancellationToken cancellationToken)
        {
            if (role != "buyer" && role != "seller")
            {
                throw new ArgumentException("Only buyer and seller roles are supported.", nameof(role));
            }
            if (limit < 1 || limit > 50)
            {
                throw new ArgumentOutOfRangeException(nameof(limit));
            }
            ValidateProductType(productType);
            if (deliveryStatus != null && (role != "buyer" || deliveryStatus != "ready"))
            {
                throw new ArgumentException("Only a buyer's ready digital deliveries can be filtered.",
                    nameof(deliveryStatus));
            }

            string path = "api/v1/me/orders?role=" + role;
            if (!string.IsNullOrEmpty(status))
            {
                path += "&status=" + Uri.EscapeDataString(status);
            }
            if (productType != null)
            {
                path += "&productType=" + productType;
            }
            if (deliveryStatus != null)
            {
                path += "&deliveryStatus=" + deliveryStatus;
            }
            path += "&limit=" + limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(cursor))
            {
                path += "&cursor=" + Uri.EscapeDataString(cursor);
            }

            ApiResult<OrderListResponse> result = await SendAsync<OrderListResponse>(
                HttpMethod.Get, path, null, false, cancellationToken);
            if (result.IsSuccess && result.Data?.Items == null)
            {
                return ApiResult<OrderListResponse>.ProtocolError(result.StatusCode);
            }
            return result;
        }

        public async Task<ApiResult<OrderResponse>> GetOrderAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            ApiResult<OrderResponse> result = await SendAsync<OrderResponse>(
                HttpMethod.Get, "api/v1/orders/" + orderId, null, false, cancellationToken);
            return ValidateOrder(result);
        }

        public async Task<ApiResult<PaymentActionResponse>> StartPaymentAsync(
            Guid orderId, string method, Guid idempotencyKey, CancellationToken cancellationToken)
        {
            if (Bootstrap == null || !Bootstrap.PaymentMethods.Contains(method, StringComparer.Ordinal) ||
                (method != "card" && method != "promptpay"))
            {
                return ApiResult<PaymentActionResponse>.Failed(
                    HttpStatusCode.UnprocessableEntity, 5002, null);
            }
            if (idempotencyKey == Guid.Empty)
            {
                return ApiResult<PaymentActionResponse>.Failed(
                    HttpStatusCode.BadRequest, 9011, null);
            }

            using HttpContent content = JsonContent.Create(new { method }, options: JsonOptions);
            ApiResult<PaymentActionResponse> result = await SendContentAsync<PaymentActionResponse>(
                HttpMethod.Post, "api/v1/orders/" + orderId + "/payments",
                content, true, cancellationToken, idempotencyKey.ToString("D"));
            return ValidatePaymentAction(result);
        }

        public async Task<ApiResult<PaymentActionResponse>> ResumePaymentAsync(
            Guid orderId, Guid paymentId, CancellationToken cancellationToken)
        {
            ApiResult<PaymentActionResponse> result = await SendAsync<PaymentActionResponse>(
                HttpMethod.Get, "api/v1/orders/" + orderId + "/payments/" + paymentId,
                null, false, cancellationToken);
            return ValidatePaymentAction(result);
        }

        public async Task<ApiResult<OrderResponse>> SubmitShipmentAsync(
            Guid orderId, string carrier, string trackingNumber, CancellationToken cancellationToken)
        {
            if (Bootstrap == null || !Bootstrap.Carriers.Any(item => item.Code == carrier))
            {
                return ApiResult<OrderResponse>.Failed(
                    HttpStatusCode.UnprocessableEntity, 6001, null);
            }
            ApiResult<OrderResponse> result = await SendAsync<OrderResponse>(
                HttpMethod.Put, "api/v1/orders/" + orderId + "/shipment",
                new { carrier, trackingNumber }, true, cancellationToken);
            return ValidateOrder(result);
        }

        public async Task<ApiResult<OrderResponse>> ConfirmReceiptAsync(
            Guid orderId, CancellationToken cancellationToken)
        {
            ApiResult<OrderResponse> result = await SendAsync<OrderResponse>(
                HttpMethod.Post, "api/v1/orders/" + orderId + "/confirm-receipt",
                new { accepted = true }, true, cancellationToken);
            return ValidateOrder(result);
        }

        public async Task<ApiResult<OrderResponse>> ReportIssueAsync(
            Guid orderId, string description, CancellationToken cancellationToken)
        {
            ApiResult<OrderResponse> result = await SendAsync<OrderResponse>(
                HttpMethod.Post, "api/v1/orders/" + orderId + "/issue",
                new { description }, true, cancellationToken);
            return ValidateOrder(result);
        }

        private static ApiResult<OrderResponse> ValidateOrder(ApiResult<OrderResponse> result)
        {
            if (result.IsSuccess && (result.Data?.Id == Guid.Empty ||
                result.Data?.Agreement?.Product == null ||
                result.Data.Agreement.Amounts?.Currency != "THB" ||
                (result.Data.Agreement.Product.ProductType == "digital"
                    ? result.Data.Shipment != null || result.Data.DigitalDelivery == null
                    : result.Data.Shipment == null) ||
                result.Data.AllowedActions == null))
            {
                return ApiResult<OrderResponse>.ProtocolError(result.StatusCode);
            }
            return result;
        }

        private static void ValidateProductType(string? productType)
        {
            if (productType != null && productType != "physical" && productType != "digital")
            {
                throw new ArgumentException("Product type must be physical or digital.",
                    nameof(productType));
            }
        }

        private static ApiResult<PaymentActionResponse> ValidatePaymentAction(
            ApiResult<PaymentActionResponse> result)
        {
            if (result.IsSuccess && (result.Data?.Payment == null ||
                result.Data.Payment.Id == Guid.Empty ||
                result.Data.Payment.Currency != "THB"))
            {
                return ApiResult<PaymentActionResponse>.ProtocolError(result.StatusCode);
            }
            return result;
        }

        public async Task<ApiResult<ProductResponse>> CreateProductAsync(CancellationToken cancellationToken)
        {
            return await SendAsync<ProductResponse>(
                HttpMethod.Post, "api/v1/products", new { }, true, cancellationToken);
        }

        public async Task<ApiResult<ProductResponse>> CreateProductAsync(
            string productType, CancellationToken cancellationToken)
        {
            ValidateProductType(productType);
            if (productType == "digital" && Bootstrap?.Capabilities.DigitalTradingEnabled != true)
            {
                return ApiResult<ProductResponse>.Failed(HttpStatusCode.Conflict, 4012, null);
            }

            return await SendAsync<ProductResponse>(
                HttpMethod.Post, "api/v1/products", new { productType }, true, cancellationToken);
        }

        public async Task<ApiResult<ProductResponse>> GetProductAsync(
            Guid productId, CancellationToken cancellationToken)
        {
            return await SendAsync<ProductResponse>(
                HttpMethod.Get, "api/v1/products/" + productId, null, false, cancellationToken);
        }

        public async Task<ApiResult<ProductResponse>> UpdateProductAsync(
            Guid productId, ProductUpdateRequest update, CancellationToken cancellationToken)
        {
            return await SendAsync<ProductResponse>(
                HttpMethod.Put, "api/v1/products/" + productId, update, true, cancellationToken);
        }

        public async Task<ApiResult<DigitalDeliveryDraftMutationResponse>> SaveDigitalDeliveryAsync(
            Guid productId, int expectedRevision, string content, CancellationToken cancellationToken)
        {
            if (Bootstrap?.Capabilities.DigitalTradingEnabled != true)
            {
                return ApiResult<DigitalDeliveryDraftMutationResponse>.Failed(
                    HttpStatusCode.Conflict, 4012, null);
            }
            if (string.IsNullOrWhiteSpace(content) ||
                Encoding.UTF8.GetByteCount(content) > Bootstrap.Limits.MaxDigitalDeliveryBytes)
            {
                return ApiResult<DigitalDeliveryDraftMutationResponse>.Failed(
                    HttpStatusCode.UnprocessableEntity, 6102, null);
            }

            return await SendAsync<DigitalDeliveryDraftMutationResponse>(
                HttpMethod.Put, "api/v1/products/" + productId + "/digital-delivery",
                new { expectedRevision, content }, true, cancellationToken);
        }

        public async Task<ApiResult<DigitalDeliveryRevealResponse>> RevealDigitalDeliveryAsync(
            Guid orderId, Guid idempotencyKey, CancellationToken cancellationToken)
        {
            if (Bootstrap?.Capabilities.DigitalTradingEnabled != true)
            {
                return ApiResult<DigitalDeliveryRevealResponse>.Failed(
                    HttpStatusCode.Conflict, 4012, null);
            }
            if (idempotencyKey == Guid.Empty)
            {
                return ApiResult<DigitalDeliveryRevealResponse>.Failed(
                    HttpStatusCode.BadRequest, 9011, null);
            }

            using HttpContent content = JsonContent.Create(
                new { acknowledgeInspectionStart = true }, options: JsonOptions);
            ApiResult<DigitalDeliveryRevealResponse> result =
                await SendContentAsync<DigitalDeliveryRevealResponse>(
                    HttpMethod.Post, "api/v1/orders/" + orderId + "/digital-delivery/reveal",
                    content, true, cancellationToken, idempotencyKey.ToString("D"));
            if (result.IsSuccess && (result.Data?.OrderId != orderId ||
                string.IsNullOrEmpty(result.Data.Content) ||
                result.Data.FirstRevealedAt == default ||
                result.Data.InspectionDeadlineAt <= result.Data.FirstRevealedAt))
            {
                return ApiResult<DigitalDeliveryRevealResponse>.ProtocolError(result.StatusCode);
            }

            return result;
        }

        public async Task<ApiResult<PhotoMutationResponse>> UploadPhotoAsync(
            Guid productId, int expectedRevision, Stream image, string fileName,
            string contentType, string? caption, bool isDefect, CancellationToken cancellationToken)
        {
            if (image.CanSeek && image.Length - image.Position > MaxPhotoBytes)
            {
                return ApiResult<PhotoMutationResponse>.ProtocolError(null);
            }
            if (contentType != "image/jpeg" && contentType != "image/png" && contentType != "image/webp")
            {
                return ApiResult<PhotoMutationResponse>.ProtocolError(null);
            }
            if (string.IsNullOrWhiteSpace(_csrfToken))
            {
                return ApiResult<PhotoMutationResponse>.ProtocolError(null);
            }

            using MultipartFormDataContent form = new MultipartFormDataContent();
            using StreamContent file = new StreamContent(image);
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(file, "file", Path.GetFileName(fileName));
            form.Add(new StringContent(expectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                "expectedRevision");
            if (!string.IsNullOrWhiteSpace(caption))
            {
                form.Add(new StringContent(caption), "caption");
            }
            form.Add(new StringContent(isDefect ? "true" : "false"), "isDefect");
            return await SendContentAsync<PhotoMutationResponse>(
                HttpMethod.Post, "api/v1/products/" + productId + "/photos",
                form, true, cancellationToken);
        }

        public async Task<ApiResult<PhotoMutationResponse>> UpdatePhotoAsync(
            Guid productId, Guid photoId, int expectedRevision, string? caption,
            bool isDefect, CancellationToken cancellationToken)
        {
            return await SendAsync<PhotoMutationResponse>(HttpMethod.Put,
                "api/v1/products/" + productId + "/photos/" + photoId,
                new { expectedRevision, caption, isDefect }, true, cancellationToken);
        }

        public async Task<ApiResult<PhotoMutationResponse>> ReorderPhotosAsync(
            Guid productId, int expectedRevision, Guid[] photoIds, CancellationToken cancellationToken)
        {
            return await SendAsync<PhotoMutationResponse>(HttpMethod.Put,
                "api/v1/products/" + productId + "/photos/order",
                new { expectedRevision, photoIds }, true, cancellationToken);
        }

        public async Task<ApiResult<PhotoMutationResponse>> DeletePhotoAsync(
            Guid productId, Guid photoId, int expectedRevision, CancellationToken cancellationToken)
        {
            return await SendAsync<PhotoMutationResponse>(HttpMethod.Delete,
                "api/v1/products/" + productId + "/photos/" + photoId +
                "?expectedRevision=" + expectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
                null, true, cancellationToken);
        }

        public async Task<ApiResult<PublishResponse>> PublishProductAsync(
            Guid productId, int expectedRevision, CancellationToken cancellationToken)
        {
            return await SendAsync<PublishResponse>(HttpMethod.Post,
                "api/v1/products/" + productId + "/publish",
                new { expectedRevision }, true, cancellationToken);
        }

        public async Task<ApiResult<PhotoBytesResponse>> GetPhotoAsync(
            string url, CancellationToken cancellationToken)
        {
            if (!url.StartsWith("/photos/", StringComparison.Ordinal) ||
                url.Length <= "/photos/".Length ||
                !Regex.IsMatch(url.AsSpan("/photos/".Length), @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z") ||
                url.Contains("..", StringComparison.Ordinal))
            {
                return ApiResult<PhotoBytesResponse>.ProtocolError(null);
            }

            HttpStatusCode? receivedStatus = null;
            try
            {
                using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get,
                    new Uri(_baseAddress, url));
                request.Options.Set(SessionCookieHandler.WithoutCookies, true);
                using HttpResponseMessage response = await _httpClient.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                receivedStatus = response.StatusCode;
                string? type = response.Content.Headers.ContentType?.MediaType;
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxPhotoBytes ||
                    (type != "image/jpeg" && type != "image/png" && type != "image/webp"))
                {
                    return ApiResult<PhotoBytesResponse>.ProtocolError(receivedStatus);
                }

                await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken);
                using MemoryStream data = new MemoryStream();
                byte[] buffer = new byte[8192];
                int count;
                while ((count = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (data.Length + count > MaxPhotoBytes)
                    {
                        return ApiResult<PhotoBytesResponse>.ProtocolError(receivedStatus);
                    }
                    data.Write(buffer, 0, count);
                }
                return ApiResult<PhotoBytesResponse>.Succeeded(
                    new PhotoBytesResponse(data.ToArray(), type), receivedStatus.Value);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return ApiResult<PhotoBytesResponse>.NetworkError();
            }
            catch (HttpRequestException)
            {
                return ApiResult<PhotoBytesResponse>.NetworkError();
            }
            catch (IOException)
            {
                return ApiResult<PhotoBytesResponse>.NetworkError();
            }
        }

        public async Task<ApiResult<PhotoBytesResponse>> GetPhotoBytesAsync(
            string url, CancellationToken cancellationToken)
        {
            return await GetPhotoAsync(url, cancellationToken);
        }

        public async Task<ApiResult<PolicyTextResponse>> GetPolicyAsync(
            PolicyKind kind, CancellationToken cancellationToken)
        {
            if (Bootstrap == null)
            {
                return ApiResult<PolicyTextResponse>.ProtocolError(null);
            }

            PolicyDocument policy;
            switch (kind)
            {
                case PolicyKind.Terms:
                    policy = Bootstrap.Policies.Terms;
                    break;
                case PolicyKind.Privacy:
                    policy = Bootstrap.Policies.Privacy;
                    break;
                case PolicyKind.DealTerms:
                    policy = Bootstrap.Policies.DealTerms;
                    break;
                default:
                    return ApiResult<PolicyTextResponse>.ProtocolError(null);
            }

            if (!Uri.TryCreate(policy.Url, UriKind.Absolute, out Uri? address) ||
                address.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(address.UserInfo) ||
                !string.IsNullOrEmpty(address.Fragment))
            {
                return ApiResult<PolicyTextResponse>.ProtocolError(null);
            }

            bool sameOrigin = address.Scheme == _baseAddress.Scheme &&
                address.IdnHost == _baseAddress.IdnHost &&
                address.Port == _baseAddress.Port;
            if (!sameOrigin && (!_isProduction || address.IsLoopback))
            {
                return ApiResult<PolicyTextResponse>.ProtocolError(null);
            }

            return await ReadPolicyAsync(policy, address, !sameOrigin, cancellationToken);
        }

        public async Task<ApiResult<PolicyTextResponse>> GetDealTermsAsync(
            PolicyDocument policy, CancellationToken cancellationToken)
        {
            if (policy == null || string.IsNullOrWhiteSpace(policy.Version) ||
                !Uri.TryCreate(policy.Url, UriKind.Absolute, out Uri? address) ||
                address.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(address.UserInfo) ||
                !string.IsNullOrEmpty(address.Query) ||
                !string.IsNullOrEmpty(address.Fragment) ||
                address.IdnHost != _baseAddress.IdnHost ||
                address.Port != _baseAddress.Port)
            {
                return ApiResult<PolicyTextResponse>.ProtocolError(null);
            }

            return await ReadPolicyAsync(policy, address, true, cancellationToken);
        }

        private async Task<ApiResult<PolicyTextResponse>> ReadPolicyAsync(
            PolicyDocument policy, Uri address, bool withoutCookies,
            CancellationToken cancellationToken)
        {
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, address);
            if (withoutCookies)
            {
                request.Options.Set(SessionCookieHandler.WithoutCookies, true);
            }

            HttpStatusCode? receivedStatus = null;
            try
            {
                using HttpResponseMessage response = await _httpClient.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                receivedStatus = response.StatusCode;
                if (!response.IsSuccessStatusCode ||
                    response.Content.Headers.ContentLength > MaxPolicyBytes)
                {
                    return ApiResult<PolicyTextResponse>.ProtocolError(response.StatusCode);
                }

                string? mediaType = response.Content.Headers.ContentType?.MediaType;
                string? charset = response.Content.Headers.ContentType?.CharSet;
                if ((mediaType != "text/html" && mediaType != "text/plain") ||
                    (charset != null && !string.Equals(
                        charset.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase)))
                {
                    return ApiResult<PolicyTextResponse>.ProtocolError(response.StatusCode);
                }

                await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using MemoryStream data = new MemoryStream();
                byte[] buffer = new byte[4096];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (data.Length + read > MaxPolicyBytes)
                    {
                        return ApiResult<PolicyTextResponse>.ProtocolError(response.StatusCode);
                    }

                    data.Write(buffer, 0, read);
                }

                string text = StrictUtf8.GetString(data.ToArray());
                if (mediaType == "text/html")
                {
                    text = ToReadableText(text);
                }

                if (string.IsNullOrWhiteSpace(text))
                {
                    return ApiResult<PolicyTextResponse>.ProtocolError(response.StatusCode);
                }

                return ApiResult<PolicyTextResponse>.Succeeded(
                    new PolicyTextResponse(policy.Version, text), response.StatusCode);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return ApiResult<PolicyTextResponse>.NetworkError();
            }
            catch (HttpRequestException)
            {
                return ApiResult<PolicyTextResponse>.NetworkError();
            }
            catch (IOException)
            {
                return ApiResult<PolicyTextResponse>.NetworkError();
            }
            catch (DecoderFallbackException)
            {
                return ApiResult<PolicyTextResponse>.ProtocolError(receivedStatus);
            }
            catch (RegexMatchTimeoutException)
            {
                return ApiResult<PolicyTextResponse>.ProtocolError(receivedStatus);
            }
        }

        private static string ToReadableText(string html)
        {
            TimeSpan timeout = TimeSpan.FromSeconds(1);
            string text = Regex.Replace(html, @"<(head|script|style)\b[^>]*>.*?</\1\s*>",
                "", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, timeout);
            text = Regex.Replace(text, @"</(p|div|li|h[1-6])\s*>|<br\s*/?>",
                "\n", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, timeout);
            text = Regex.Replace(text, @"<[^>]+>", " ",
                RegexOptions.CultureInvariant, timeout);
            text = WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, @"[ \t]{2,}", " ", RegexOptions.CultureInvariant, timeout);
            return text.Trim();
        }

        public async Task<ApiResult<EmptyResponse>> LogoutAsync(CancellationToken cancellationToken)
        {
            ApiResult<EmptyResponse> result = await SendAsync<EmptyResponse>(
                HttpMethod.Post, "api/v1/auth/logout", new { }, true, cancellationToken);
            if (result.IsSuccess)
            {
                ApiResult<BootstrapResponse> refreshed = await BootstrapAsync(cancellationToken);
                if (!refreshed.IsSuccess)
                {
                    return ApiResult<EmptyResponse>.FromFailure(refreshed);
                }
            }

            return result;
        }

        private async Task<ApiResult<T>> SendAsync<T>(
            HttpMethod method, string path, object? body, bool requiresCsrf,
            CancellationToken cancellationToken) where T : class
        {
            if (requiresCsrf && string.IsNullOrWhiteSpace(_csrfToken))
            {
                return ApiResult<T>.ProtocolError(null);
            }

            using HttpContent? content = body == null ? null : JsonContent.Create(body, options: JsonOptions);
            return await SendContentAsync<T>(method, path, content, requiresCsrf, cancellationToken);
        }

        private async Task<ApiResult<T>> SendContentAsync<T>(
            HttpMethod method, string path, HttpContent? content, bool requiresCsrf,
            CancellationToken cancellationToken, string? idempotencyKey = null) where T : class
        {
            using HttpRequestMessage request = new HttpRequestMessage(method, path);
            if (requiresCsrf)
            {
                request.Headers.TryAddWithoutValidation("X-CSRF-Token", _csrfToken);
            }
            if (idempotencyKey != null)
            {
                request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
            }
            request.Content = content;
            HttpStatusCode? receivedStatus = null;
            try
            {
                using HttpResponseMessage response = await _httpClient.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                receivedStatus = response.StatusCode;
                await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                ApiEnvelope<T>? envelope = await JsonSerializer.DeserializeAsync<ApiEnvelope<T>>(
                    stream, JsonOptions, cancellationToken);
                if (envelope?.Success == true && response.IsSuccessStatusCode && envelope.Data != null)
                {
                    return ApiResult<T>.Succeeded(envelope.Data, response.StatusCode);
                }
                if (envelope?.Success == false && !response.IsSuccessStatusCode && envelope.Code.HasValue)
                {
                    TimeSpan? retryAfter = response.Headers.RetryAfter?.Delta;
                    if (!retryAfter.HasValue && response.Headers.RetryAfter?.Date is DateTimeOffset date)
                    {
                        TimeSpan remaining = date - DateTimeOffset.UtcNow;
                        retryAfter = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
                    }

                    return ApiResult<T>.Failed(response.StatusCode, envelope.Code.Value, retryAfter);
                }

                return ApiResult<T>.ProtocolError(response.StatusCode);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return ApiResult<T>.NetworkError();
            }
            catch (HttpRequestException)
            {
                return ApiResult<T>.NetworkError();
            }
            catch (IOException)
            {
                return ApiResult<T>.NetworkError();
            }
            catch (JsonException)
            {
                return ApiResult<T>.ProtocolError(receivedStatus);
            }
        }

        public void Dispose()
        {
            _httpClient.Dispose();
        }
    }

    public sealed class EmptyResponse
    {
    }

    internal sealed class SessionCookieHandler : DelegatingHandler
    {
        internal static readonly HttpRequestOptionsKey<bool> WithoutCookies =
            new HttpRequestOptionsKey<bool>("SurePolicyWithoutCookies");
        private readonly CookieContainer _cookies;

        public SessionCookieHandler(CookieContainer cookies, HttpMessageHandler inner)
            : base(inner)
        {
            _cookies = cookies;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri ?? throw new InvalidOperationException("Request URI is missing.");
            bool isolated = request.Options.TryGetValue(WithoutCookies, out bool skipCookies) && skipCookies;
            if (!isolated)
            {
                string cookieHeader = _cookies.GetCookieHeader(uri);
                if (!string.IsNullOrEmpty(cookieHeader))
                {
                    request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                }
            }

            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                response.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!isolated && response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? headers))
            {
                foreach (string header in headers)
                {
                    _cookies.SetCookies(uri, header);
                }
            }

            return response;
        }
    }
}
