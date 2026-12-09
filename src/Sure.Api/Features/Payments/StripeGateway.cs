using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Payments
{
    public sealed class StripeGateway : IStripeGateway
    {
        private readonly HttpClient _client;
        private readonly string _apiKey;
        private readonly bool _liveMode;
        private readonly string _successUrl;
        private readonly string _cancelUrl;

        public StripeGateway(HttpClient client, string apiKey, bool liveMode,
            string successUrl, string cancelUrl)
        {
            if (string.IsNullOrWhiteSpace(apiKey) ||
                (!liveMode && !apiKey.StartsWith("sk_test_", StringComparison.Ordinal)) ||
                (liveMode && !apiKey.StartsWith("sk_live_", StringComparison.Ordinal)) ||
                !IsHttps(successUrl) || !IsHttps(cancelUrl))
            {
                throw new InvalidOperationException("Stripe account credentials or HTTPS return URLs are invalid.");
            }

            _client = client;
            _apiKey = apiKey;
            _liveMode = liveMode;
            _successUrl = successUrl;
            _cancelUrl = cancelUrl;
        }

        public async Task<StripeSession> CreateSessionAsync(
            Payment payment, DateTimeOffset expiresAt, CancellationToken cancellationToken)
        {
            Dictionary<string, string> fields = new Dictionary<string, string>
            {
                ["mode"] = "payment",
                ["payment_method_types[0]"] = payment.Method,
                ["client_reference_id"] = payment.OrderId.ToString("D"),
                ["line_items[0][price_data][currency]"] = "thb",
                ["line_items[0][price_data][unit_amount]"] =
                    payment.AmountMinor.ToString(CultureInfo.InvariantCulture),
                ["line_items[0][price_data][product_data][name]"] = "Sure order",
                ["line_items[0][quantity]"] = "1",
                ["metadata[paymentId]"] = payment.Id.ToString("D"),
                ["metadata[orderId]"] = payment.OrderId.ToString("D"),
                ["metadata[method]"] = payment.Method,
                ["payment_intent_data[metadata][paymentId]"] = payment.Id.ToString("D"),
                ["payment_intent_data[metadata][orderId]"] = payment.OrderId.ToString("D"),
                ["success_url"] = _successUrl,
                ["cancel_url"] = _cancelUrl,
                ["expires_at"] = expiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
            };
            using HttpRequestMessage request = CreateRequest(
                HttpMethod.Post, "checkout/sessions");
            request.Headers.Add("Idempotency-Key", "sure:checkout:" + payment.Id.ToString("N"));
            request.Content = new FormUrlEncodedContent(fields);
            using JsonDocument document = await SendAsync(request, cancellationToken);
            return ParseSession(document.RootElement);
        }

        public async Task<StripeSession> GetSessionAsync(
            string sessionId, CancellationToken cancellationToken)
        {
            if (!sessionId.StartsWith("cs_", StringComparison.Ordinal) ||
                sessionId.Length > 255 || sessionId.Any(character => !char.IsAsciiLetterOrDigit(character) &&
                    character != '_'))
            {
                throw new InvalidOperationException("Invalid Stripe session reference.");
            }

            using HttpRequestMessage request = CreateRequest(HttpMethod.Get,
                "checkout/sessions/" + sessionId + "?expand[]=payment_intent.latest_charge");
            using JsonDocument document = await SendAsync(request, cancellationToken);
            return ParseSession(document.RootElement);
        }

        public async Task<StripeSession> GetSessionForRefundAsync(
            string refundId, CancellationToken cancellationToken)
        {
            if (!refundId.StartsWith("re_", StringComparison.Ordinal) ||
                refundId.Length > 255 || refundId.Any(character => !char.IsAsciiLetterOrDigit(character) &&
                    character != '_'))
            {
                throw new InvalidOperationException("Invalid Stripe refund reference.");
            }

            using HttpRequestMessage refundRequest = CreateRequest(HttpMethod.Get, "refunds/" + refundId);
            using JsonDocument refund = await SendAsync(refundRequest, cancellationToken);
            string intentId = RequiredString(refund.RootElement, "payment_intent");
            if (!intentId.StartsWith("pi_", StringComparison.Ordinal) ||
                intentId.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
            {
                throw new InvalidOperationException("Invalid Stripe refund payment intent.");
            }

            using HttpRequestMessage sessionsRequest = CreateRequest(HttpMethod.Get,
                "checkout/sessions?payment_intent=" + intentId + "&limit=10");
            using JsonDocument sessions = await SendAsync(sessionsRequest, cancellationToken);
            JsonElement items = sessions.RootElement.GetProperty("data");
            if (items.GetArrayLength() != 1)
            {
                throw new InvalidOperationException("Stripe refund could not be tied to one checkout.");
            }

            StripeSession session = await GetSessionAsync(
                RequiredString(items[0], "id"), cancellationToken);
            if (RequiredString(refund.RootElement, "currency") != "thb" ||
                RequiredString(refund.RootElement, "status") != "succeeded" ||
                session.RefundedMinor < refund.RootElement.GetProperty("amount").GetInt64())
            {
                // Negative refund amount signals a durable payout hold in the payment state.
                return new StripeSession(session.Id, session.PaymentId, session.OrderId,
                    session.Method, session.AmountMinor, session.Currency, session.PaymentStatus,
                    session.Status, session.Url, session.ExpiresAt, session.VerifiedReceipt,
                    session.AmountReceived, -1);
            }

            bool full = false;
            if (session.RefundedMinor == session.AmountReceived)
            {
                using HttpRequestMessage allRefundsRequest = CreateRequest(HttpMethod.Get,
                    "refunds?payment_intent=" + intentId + "&limit=100");
                using JsonDocument allRefunds = await SendAsync(allRefundsRequest, cancellationToken);
                if (allRefunds.RootElement.GetProperty("has_more").GetBoolean())
                {
                    throw new InvalidOperationException("Stripe refund list needs pagination reconciliation.");
                }

                decimal succeededAmount = 0;
                foreach (JsonElement item in allRefunds.RootElement.GetProperty("data").EnumerateArray())
                {
                    if (RequiredString(item, "status") == "succeeded")
                    {
                        succeededAmount += item.GetProperty("amount").GetInt64();
                    }
                }

                full = succeededAmount == session.AmountReceived;
            }

            return new StripeSession(session.Id, session.PaymentId, session.OrderId,
                session.Method, session.AmountMinor, session.Currency, session.PaymentStatus,
                session.Status, session.Url, session.ExpiresAt, session.VerifiedReceipt,
                session.AmountReceived, session.RefundedMinor, verifiedFullRefund: full);
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, string path)
        {
            HttpRequestMessage request = new HttpRequestMessage(method,
                "https://api.stripe.com/v1/" + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            request.Headers.Add("Stripe-Version", StripeWebhookVerifier.ApiVersion);
            return request;
        }

        private async Task<JsonDocument> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using HttpResponseMessage response = await _client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // Do not surface provider payloads (which may contain secrets or PII).
                throw new InvalidOperationException(
                    "Stripe operation failed with HTTP " + (int)response.StatusCode + ".");
            }

            await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        }

        private StripeSession ParseSession(JsonElement root)
        {
            string sessionId = RequiredString(root, "id");
            if (RequiredString(root, "object") != "checkout.session" ||
                RequiredString(root, "mode") != "payment" ||
                root.GetProperty("livemode").GetBoolean() != _liveMode)
            {
                throw new InvalidOperationException("Stripe session account or mode mismatch.");
            }

            JsonElement metadata = root.GetProperty("metadata");
            if (!Guid.TryParse(RequiredString(metadata, "paymentId"), out Guid paymentId) ||
                !Guid.TryParse(RequiredString(metadata, "orderId"), out Guid orderId))
            {
                throw new InvalidOperationException("Stripe session metadata mismatch.");
            }

            string currency = RequiredString(root, "currency").ToUpperInvariant();
            string paymentStatus = RequiredString(root, "payment_status");
            string status = RequiredString(root, "status");
            long amount = root.GetProperty("amount_total").GetInt64();
            bool verifiedReceipt = false;
            bool confirmedFailure = false;
            long received = 0;
            long refunded = 0;
            if (paymentStatus == "paid")
            {
                JsonElement intent = root.GetProperty("payment_intent");
                if (intent.ValueKind != JsonValueKind.Object ||
                    RequiredString(intent, "status") != "succeeded" ||
                    RequiredString(intent, "currency") != RequiredString(root, "currency"))
                {
                    throw new InvalidOperationException("Stripe receipt has no verified payment intent.");
                }
                verifiedReceipt = true;
                received = intent.GetProperty("amount_received").GetInt64();
                if (intent.TryGetProperty("latest_charge", out JsonElement charge) &&
                    charge.ValueKind == JsonValueKind.Object)
                {
                    refunded = charge.GetProperty("amount_refunded").GetInt64();
                }
                else
                {
                    throw new InvalidOperationException("Stripe receipt requires charge reconciliation.");
                }
            }
            else if (paymentStatus == "unpaid" && status == "complete" &&
                root.TryGetProperty("payment_intent", out JsonElement failedIntent) &&
                failedIntent.ValueKind == JsonValueKind.Object)
            {
                string intentStatus = RequiredString(failedIntent, "status");
                confirmedFailure = (intentStatus is "requires_payment_method" or "canceled") &&
                    RequiredString(failedIntent, "currency") == RequiredString(root, "currency") &&
                    failedIntent.GetProperty("amount_received").GetInt64() == 0;
            }

            string? url = null;
            if (root.TryGetProperty("url", out JsonElement redirect) &&
                redirect.ValueKind == JsonValueKind.String)
            {
                url = redirect.GetString();
                if (url != null && !IsStripeCheckoutUrl(url))
                {
                    throw new InvalidOperationException("Stripe returned an unexpected redirect origin.");
                }
            }

            return new StripeSession(sessionId, paymentId, orderId, RequiredString(metadata, "method"),
                amount, currency, paymentStatus, status, url,
                DateTimeOffset.FromUnixTimeSeconds(root.GetProperty("expires_at").GetInt64()),
                verifiedReceipt, received, refunded, confirmedFailure);
        }

        private static string RequiredString(JsonElement root, string property)
        {
            string? result = root.GetProperty(property).GetString();
            if (string.IsNullOrWhiteSpace(result))
            {
                throw new InvalidOperationException("Stripe response is missing " + property + ".");
            }

            return result;
        }

        private static bool IsHttps(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
                uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo) &&
                uri.Fragment.Length == 0;
        }

        public static bool IsStripeCheckoutUrl(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
                uri.Scheme == Uri.UriSchemeHttps &&
                uri.Host.Equals("checkout.stripe.com", StringComparison.OrdinalIgnoreCase) &&
                uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo);
        }
    }
}
