using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Orders
{
    public sealed class OrderCursor
    {
        public Guid MemberId { get; }
        public string Role { get; }
        public string? Status { get; }
        public string? ProductType { get; }
        public string? DeliveryStatus { get; }
        public DateTimeOffset CreatedAt { get; }
        public Guid Id { get; }

        public OrderCursor(
            Guid memberId, string role, string? status, DateTimeOffset createdAt, Guid id,
            string? productType = null, string? deliveryStatus = null)
        {
            MemberId = memberId;
            Role = role;
            Status = status;
            ProductType = productType;
            DeliveryStatus = deliveryStatus;
            CreatedAt = createdAt;
            Id = id;
        }
    }

    public sealed class OrderCursorCodec
    {
        private readonly byte[] _key;

        public OrderCursorCodec(string base64Key)
        {
            _key = Convert.FromBase64String(base64Key);
            if (_key.Length < 32)
            {
                throw new InvalidOperationException("The pagination signing key must contain at least 256 bits.");
            }
        }

        public string Encode(
            Guid memberId, string role, string? status, DateTimeOffset createdAt, Guid id)
        {
            return Encode(memberId, role, status, createdAt, id, null, null);
        }

        public string Encode(
            Guid memberId, string role, string? status, DateTimeOffset createdAt, Guid id,
            string? productType, string? deliveryStatus)
        {
            string data = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                new OrderCursor(memberId, role, status, createdAt, id, productType, deliveryStatus)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            byte[] mac = HMACSHA256.HashData(
                _key, Encoding.ASCII.GetBytes("sure-orders-v1." + data));
            string signature = Convert.ToBase64String(mac)
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return data + "." + signature;
        }

        public OrderCursor Decode(string value, Guid memberId, string role, string? status)
        {
            return Decode(value, memberId, role, status, null, null);
        }

        public OrderCursor Decode(string value, Guid memberId, string role, string? status,
            string? productType, string? deliveryStatus)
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
                byte[] expected = HMACSHA256.HashData(
                    _key, Encoding.ASCII.GetBytes("sure-orders-v1." + parts[0]));
                byte[] actual = DecodeBase64(parts[1]);
                if (!CryptographicOperations.FixedTimeEquals(expected, actual))
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }

                OrderCursor cursor = JsonSerializer.Deserialize<OrderCursor>(
                    DecodeBase64(parts[0]))
                    ?? throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                if (cursor.MemberId != memberId || cursor.Role != role ||
                    cursor.Status != status || cursor.ProductType != productType ||
                    cursor.DeliveryStatus != deliveryStatus || cursor.CreatedAt == default ||
                    cursor.Id == Guid.Empty)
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
            return Convert.FromBase64String(
                text.Replace('-', '+').Replace('_', '/') +
                new string('=', (4 - text.Length % 4) % 4));
        }
    }
}
