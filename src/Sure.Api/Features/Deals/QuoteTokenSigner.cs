using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Deals
{
    public sealed class QuoteTokenPayload
    {
        public Guid ProductId { get; }
        public int Revision { get; }
        public long ItemPriceMinor { get; }
        public long ShippingFeeMinor { get; }
        public long BuyerFeeMinor { get; }
        public long SellerFeeMinor { get; }
        public long BuyerTotalMinor { get; }
        public long SellerTotalMinor { get; }
        public string Currency { get; }
        public int InspectionHours { get; }
        public string TermsVersion { get; }
        public DateTimeOffset ExpiresAt { get; }

        [System.Text.Json.Serialization.JsonConstructor]
        public QuoteTokenPayload(
            Guid productId, int revision,
            long itemPriceMinor, long shippingFeeMinor, long buyerFeeMinor,
            long sellerFeeMinor, long buyerTotalMinor, long sellerTotalMinor,
            string currency, int inspectionHours, string termsVersion,
            DateTimeOffset expiresAt)
        {
            ProductId = productId;
            Revision = revision;
            ItemPriceMinor = itemPriceMinor;
            ShippingFeeMinor = shippingFeeMinor;
            BuyerFeeMinor = buyerFeeMinor;
            SellerFeeMinor = sellerFeeMinor;
            BuyerTotalMinor = buyerTotalMinor;
            SellerTotalMinor = sellerTotalMinor;
            Currency = currency;
            InspectionHours = inspectionHours;
            TermsVersion = termsVersion;
            ExpiresAt = expiresAt;
        }
    }

    public sealed class QuoteTokenSigner
    {
        private readonly byte[] _key;

        public QuoteTokenSigner(string base64Key)
        {
            _key = Convert.FromBase64String(base64Key);
            if (_key.Length < 32)
            {
                throw new InvalidOperationException("The quote signing key must contain at least 256 bits.");
            }
        }

        public string Sign(QuoteTokenPayload payload)
        {
            string body = Encode(JsonSerializer.SerializeToUtf8Bytes(payload));
            byte[] signature = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes("sure-quote-v1." + body));
            return body + "." + Encode(signature);
        }

        public QuoteTokenPayload Verify(string token, DateTimeOffset now)
        {
            QuoteTokenPayload payload = VerifySignature(token);
            if (payload.ExpiresAt <= now)
            {
                throw new BusinessException(ApiErrorCode.QuoteExpired);
            }

            return payload;
        }

        public QuoteTokenPayload VerifySignature(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                throw new BusinessException(ApiErrorCode.QuoteInvalid);
            }

            string[] parts = token.Split('.');
            if (parts.Length != 2 || parts[0].Length > 4096)
            {
                throw new BusinessException(ApiErrorCode.QuoteInvalid);
            }

            try
            {
                byte[] actual = Decode(parts[1]);
                byte[] expected = HMACSHA256.HashData(
                    _key, Encoding.ASCII.GetBytes("sure-quote-v1." + parts[0]));
                if (!CryptographicOperations.FixedTimeEquals(actual, expected) ||
                    !string.Equals(Encode(actual), parts[1], StringComparison.Ordinal))
                {
                    throw new BusinessException(ApiErrorCode.QuoteInvalid);
                }

                QuoteTokenPayload payload = JsonSerializer.Deserialize<QuoteTokenPayload>(Decode(parts[0]))
                    ?? throw new BusinessException(ApiErrorCode.QuoteInvalid);
                return payload;
            }
            catch (FormatException)
            {
                throw new BusinessException(ApiErrorCode.QuoteInvalid);
            }
            catch (JsonException)
            {
                throw new BusinessException(ApiErrorCode.QuoteInvalid);
            }
        }

        private static string Encode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static byte[] Decode(string value)
        {
            return Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') +
                new string('=', (4 - value.Length % 4) % 4));
        }
    }
}
