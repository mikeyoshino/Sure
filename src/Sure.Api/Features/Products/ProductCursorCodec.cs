using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Products
{
    public sealed class ProductCursor
    {
        public Guid OwnerId { get; }
        public string? Status { get; }
        public string? ProductType { get; }
        public DateTimeOffset CreatedAt { get; }
        public Guid Id { get; }

        [System.Text.Json.Serialization.JsonConstructor]
        public ProductCursor(Guid ownerId, string? status, DateTimeOffset createdAt, Guid id,
            string? productType = null)
        {
            OwnerId = ownerId;
            Status = status;
            ProductType = productType;
            CreatedAt = createdAt;
            Id = id;
        }
    }

    public sealed class ProductCursorCodec
    {
        private readonly byte[] _key;

        public ProductCursorCodec(string base64Key)
        {
            _key = Convert.FromBase64String(base64Key);
            if (_key.Length < 32)
            {
                throw new InvalidOperationException("The pagination signing key must contain at least 256 bits.");
            }
        }

        public string Encode(Guid ownerId, string? status, DateTimeOffset createdAt, Guid id,
            string? productType = null)
        {
            string data = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                new ProductCursor(ownerId, status, createdAt, id, productType)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            byte[] mac = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes("sure-products-v1." + data));
            string signature = Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return data + "." + signature;
        }

        public ProductCursor Decode(string value, Guid ownerId, string? status,
            string? productType = null)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 1024)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            string[] parts = value.Split('.');
            if (parts.Length != 2)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            try
            {
                byte[] mac = HMACSHA256.HashData(_key,
                    Encoding.ASCII.GetBytes("sure-products-v1." + parts[0]));
                byte[] actual = DecodeBase64(parts[1]);
                if (!CryptographicOperations.FixedTimeEquals(mac, actual))
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }

                ProductCursor cursor = JsonSerializer.Deserialize<ProductCursor>(DecodeBase64(parts[0]))
                    ?? throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                if (cursor.OwnerId != ownerId || cursor.Status != status ||
                    cursor.ProductType != productType ||
                    cursor.CreatedAt == default || cursor.Id == Guid.Empty)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }

                return cursor;
            }
            catch (FormatException)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
            catch (JsonException)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
        }

        private static byte[] DecodeBase64(string text)
        {
            return Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/') +
                new string('=', (4 - text.Length % 4) % 4));
        }
    }
}
