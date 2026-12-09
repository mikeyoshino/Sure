using System.Security.Cryptography;
using System.Text;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Products
{
    // The host must supply an external KMS-backed implementation before digital trading can be enabled.
    public interface IDigitalKeyWrapper
    {
        bool IsAvailable { get; }
        Task<(string KeyVersion, byte[] WrappedDek)> WrapAsync(
            byte[] dek, CancellationToken cancellationToken);
        Task<byte[]> UnwrapAsync(
            string keyVersion, byte[] wrappedDek, CancellationToken cancellationToken);
    }

    public sealed class UnavailableDigitalKeyWrapper : IDigitalKeyWrapper
    {
        public bool IsAvailable { get { return false; } }

        public Task<(string KeyVersion, byte[] WrappedDek)> WrapAsync(
            byte[] dek, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("An external digital key wrapper is required.");
        }

        public Task<byte[]> UnwrapAsync(
            string keyVersion, byte[] wrappedDek, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("An external digital key wrapper is required.");
        }
    }

    public sealed class DigitalPayloadProtector
    {
        private readonly IDigitalKeyWrapper _keys;

        public DigitalPayloadProtector(IDigitalKeyWrapper keys)
        {
            _keys = keys;
        }

        public async Task<DigitalDeliveryPayload> EncryptAsync(
            Guid payloadId, Guid productId, Guid? orderId, int version,
            string content, CancellationToken cancellationToken)
        {
            if (!_keys.IsAvailable)
            {
                throw new InvalidOperationException("External digital key management is unavailable.");
            }
            if (version <= 0 || payloadId == Guid.Empty || productId == Guid.Empty ||
                (orderId.HasValue && orderId == Guid.Empty))
            {
                throw new InvalidOperationException("Invalid digital payload identity.");
            }

            byte[] dek = RandomNumberGenerator.GetBytes(32);
            byte[] plaintext = Encoding.UTF8.GetBytes(content);
            try
            {
                (string keyVersion, byte[] wrappedDek) =
                    await _keys.WrapAsync(dek, cancellationToken);
                if (string.IsNullOrWhiteSpace(keyVersion) || wrappedDek.Length == 0)
                {
                    throw new InvalidOperationException("Digital key wrapping did not return an envelope.");
                }

                byte[] nonce = RandomNumberGenerator.GetBytes(12);
                byte[] cipher = new byte[plaintext.Length];
                byte[] tag = new byte[16];
                using (AesGcm aes = new AesGcm(dek, 16))
                {
                    aes.Encrypt(nonce, plaintext, cipher, tag,
                        MakeAad(productId, payloadId, orderId, version));
                }
                return new DigitalDeliveryPayload
                {
                    Id = payloadId, ProductId = productId, OrderId = orderId,
                    PayloadVersion = version, CryptoVersion = 1,
                    KmsKeyVersion = keyVersion, WrappedDek = wrappedDek,
                    Nonce = nonce, Ciphertext = [.. cipher, .. tag]
                };
            }
            finally
            {
                CryptographicOperations.ZeroMemory(dek);
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }

        public async Task<string> DecryptAsync(
            DigitalDeliveryPayload payload, CancellationToken cancellationToken)
        {
            if (!_keys.IsAvailable)
            {
                throw new InvalidOperationException("External digital key management is unavailable.");
            }
            if (payload.CryptoVersion != 1 || payload.WrappedDek == null ||
                payload.Ciphertext == null || payload.Ciphertext.Length < 16 ||
                payload.Nonce == null || payload.Nonce.Length != 12 || payload.PurgedAt != null)
            {
                throw new InvalidOperationException("The digital payload envelope is unavailable or invalid.");
            }

            byte[] dek = await _keys.UnwrapAsync(payload.KmsKeyVersion,
                payload.WrappedDek, cancellationToken);
            try
            {
                if (dek.Length != 32)
                {
                    throw new InvalidOperationException("Digital key unwrap returned an invalid key.");
                }
                int length = payload.Ciphertext.Length - 16;
                byte[] plaintext = new byte[length];
                try
                {
                    using (AesGcm aes = new AesGcm(dek, 16))
                    {
                        aes.Decrypt(payload.Nonce, payload.Ciphertext.AsSpan(0, length),
                            payload.Ciphertext.AsSpan(length, 16), plaintext,
                            MakeAad(payload.ProductId, payload.Id,
                                payload.OrderId, payload.PayloadVersion));
                    }
                    return Encoding.UTF8.GetString(plaintext);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plaintext);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(dek);
            }
        }

        private static byte[] MakeAad(
            Guid productId, Guid payloadId, Guid? orderId, int version)
        {
            string scope = orderId.HasValue ? "order" : "draft";
            return Encoding.UTF8.GetBytes(
                $"sure-digital-v1|{scope}|{productId:D}|{payloadId:D}|{version}|{orderId:D}");
        }
    }
}
