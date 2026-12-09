using Sure.Api.Features.Products;
using Sure.Api.Persistence;

namespace Sure.Api.Tests.Products
{
    public sealed class DigitalPayloadProtectorTests
    {
        [Fact]
        public async Task EncryptAsync_ThenDecryptAsync_PreservesUnicodeAndNewlines()
        {
            DigitalPayloadProtector protector = new DigitalPayloadProtector(new TestWrapper());
            DigitalDeliveryPayload payload = await protector.EncryptAsync(
                Guid.NewGuid(), Guid.NewGuid(), null, 1, " \nรหัส: TEST_ONLY \n",
                CancellationToken.None);

            Assert.NotNull(payload.Ciphertext);
            Assert.DoesNotContain("TEST_ONLY", Convert.ToBase64String(payload.Ciphertext));
            Assert.Equal(" \nรหัส: TEST_ONLY \n",
                await protector.DecryptAsync(payload, CancellationToken.None));
        }

        [Fact]
        public async Task DecryptAsync_WhenOrderContextOrTagChanges_FailsClosed()
        {
            DigitalPayloadProtector protector = new DigitalPayloadProtector(new TestWrapper());
            DigitalDeliveryPayload payload = await protector.EncryptAsync(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, "private",
                CancellationToken.None);
            payload.OrderId = Guid.NewGuid();
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await protector.DecryptAsync(payload, CancellationToken.None);
            });
        }

        private sealed class TestWrapper : IDigitalKeyWrapper
        {
            private readonly byte[] _key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            public bool IsAvailable { get { return true; } }

            public Task<(string KeyVersion, byte[] WrappedDek)> WrapAsync(
                byte[] dek, CancellationToken cancellationToken)
            {
                byte[] wrapped = new byte[dek.Length];
                for (int i = 0; i < dek.Length; i++)
                {
                    wrapped[i] = (byte)(dek[i] ^ _key[i]);
                }
                return Task.FromResult(("test-only", wrapped));
            }

            public Task<byte[]> UnwrapAsync(string keyVersion, byte[] wrappedDek,
                CancellationToken cancellationToken)
            {
                if (keyVersion != "test-only" || wrappedDek.Length != 32)
                {
                    throw new InvalidOperationException();
                }
                byte[] dek = new byte[32];
                for (int i = 0; i < 32; i++)
                {
                    dek[i] = (byte)(wrappedDek[i] ^ _key[i]);
                }
                return Task.FromResult(dek);
            }
        }
    }
}
