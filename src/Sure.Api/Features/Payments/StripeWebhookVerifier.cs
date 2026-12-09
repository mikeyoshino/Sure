using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Payments
{
    public sealed class StripeWebhookEvent
    {
        public string Id { get; }
        public string Type { get; }
        public string ObjectId { get; }

        public StripeWebhookEvent(string id, string type, string objectId)
        {
            Id = id;
            Type = type;
            ObjectId = objectId;
        }
    }

    public sealed class StripeWebhookVerifier
    {
        public const string ApiVersion = "2024-06-20";
        private readonly byte[] _secret;
        private readonly bool _liveMode;
        private readonly TimeProvider _clock;

        public StripeWebhookVerifier(string secret, bool liveMode, TimeProvider clock)
        {
            if (string.IsNullOrWhiteSpace(secret))
            {
                throw new ArgumentException("Stripe webhook signing secret is required.", nameof(secret));
            }

            _secret = Encoding.UTF8.GetBytes(secret);
            _liveMode = liveMode;
            _clock = clock;
        }

        public StripeWebhookEvent Verify(byte[] body, string? signature)
        {
            string? timestamp = null;
            List<string> signatures = new List<string>();
            foreach (string part in (signature ?? string.Empty).Split(','))
            {
                string[] pair = part.Trim().Split('=', 2);
                if (pair.Length != 2)
                {
                    continue;
                }

                if (pair[0] == "t")
                {
                    timestamp = pair[1];
                }
                else if (pair[0] == "v1")
                {
                    signatures.Add(pair[1]);
                }
            }

            if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture,
                    out long seconds) || signatures.Count == 0 ||
                Math.Abs(_clock.GetUtcNow().ToUnixTimeSeconds() - seconds) > 300)
            {
                throw new BusinessException(ApiErrorCode.WebhookSignatureInvalid);
            }

            byte[] prefix = Encoding.ASCII.GetBytes(timestamp + ".");
            byte[] signedBody = new byte[prefix.Length + body.Length];
            prefix.CopyTo(signedBody, 0);
            body.CopyTo(signedBody, prefix.Length);
            byte[] expected = HMACSHA256.HashData(_secret, signedBody);
            bool valid = false;
            foreach (string supplied in signatures)
            {
                if (supplied.Length != 64)
                {
                    continue;
                }

                try
                {
                    byte[] actual = Convert.FromHexString(supplied);
                    valid |= CryptographicOperations.FixedTimeEquals(expected, actual);
                }
                catch (FormatException)
                {
                    continue;
                }
            }

            if (!valid)
            {
                throw new BusinessException(ApiErrorCode.WebhookSignatureInvalid);
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("id", out JsonElement id) ||
                    !root.TryGetProperty("type", out JsonElement type) ||
                    !root.TryGetProperty("api_version", out JsonElement version) ||
                    version.GetString() != ApiVersion ||
                    !root.TryGetProperty("livemode", out JsonElement liveMode) ||
                    liveMode.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    liveMode.GetBoolean() != _liveMode ||
                    (root.TryGetProperty("account", out JsonElement account) &&
                     account.ValueKind != JsonValueKind.Null) ||
                    !root.TryGetProperty("created", out JsonElement created) ||
                    !created.TryGetInt64(out _) ||
                    !root.TryGetProperty("data", out JsonElement data) ||
                    !data.TryGetProperty("object", out JsonElement payload) ||
                    !payload.TryGetProperty("id", out JsonElement objectId) ||
                    string.IsNullOrWhiteSpace(id.GetString()) ||
                    string.IsNullOrWhiteSpace(type.GetString()) ||
                    string.IsNullOrWhiteSpace(objectId.GetString()))
                {
                    throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
                }

                return new StripeWebhookEvent(id.GetString()!, type.GetString()!, objectId.GetString()!);
            }
            catch (JsonException)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }
            catch (InvalidOperationException)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }
            catch (KeyNotFoundException)
            {
                throw new BusinessException(ApiErrorCode.IntegrationEventInvalid);
            }
        }
    }
}
