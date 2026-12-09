using System.Security.Cryptography;
using System.Text;
using Sure.Api.Contracts;
using Sure.Api.Features.Payments;

namespace Sure.Api.Tests.Payments
{
    public sealed class StripeWebhookVerifierTests
    {
        private readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(1796174640);

        [Fact]
        public void Verify_WhenSignedBodyChanges_RejectsSignature()
        {
            StripeWebhookVerifier verifier = new StripeWebhookVerifier("whsec_test", false,
                new FixedTimeProvider(_now));
            byte[] original = Encoding.UTF8.GetBytes("{}");
            string signature = Sign(original, _now.ToUnixTimeSeconds());

            BusinessException exception = Assert.Throws<BusinessException>(
                () => verifier.Verify(Encoding.UTF8.GetBytes("{ }"), signature));

            Assert.Equal(ApiErrorCode.WebhookSignatureInvalid, exception.Code);
        }

        [Fact]
        public void Verify_WhenTimestampIsOld_RejectsSignature()
        {
            StripeWebhookVerifier verifier = new StripeWebhookVerifier("whsec_test", false,
                new FixedTimeProvider(_now));
            byte[] body = Encoding.UTF8.GetBytes("{}");

            BusinessException exception = Assert.Throws<BusinessException>(
                () => verifier.Verify(body, Sign(body, _now.AddMinutes(-6).ToUnixTimeSeconds())));

            Assert.Equal(ApiErrorCode.WebhookSignatureInvalid, exception.Code);
        }

        [Fact]
        public void Verify_WhenEventIsFromConnectAccount_RejectsEvent()
        {
            StripeWebhookVerifier verifier = new StripeWebhookVerifier("whsec_test", false,
                new FixedTimeProvider(_now));
            byte[] body = Encoding.UTF8.GetBytes(
                """{"id":"evt_test","type":"checkout.session.completed","api_version":"2024-06-20","livemode":false,"created":1764630000,"account":"acct_other","data":{"object":{"id":"cs_test","object":"checkout.session"}}}""");

            BusinessException exception = Assert.Throws<BusinessException>(
                () => verifier.Verify(body, Sign(body, _now.ToUnixTimeSeconds())));

            Assert.Equal(ApiErrorCode.IntegrationEventInvalid, exception.Code);
        }

        [Fact]
        public void Verify_WhenValidSnapshotEvent_ReturnsTrustedEvent()
        {
            StripeWebhookVerifier verifier = new StripeWebhookVerifier("whsec_test", false,
                new FixedTimeProvider(_now));
            byte[] body = Encoding.UTF8.GetBytes(
                """{"id":"evt_test","type":"checkout.session.completed","api_version":"2024-06-20","livemode":false,"created":1764630000,"data":{"object":{"id":"cs_test","object":"checkout.session"}}}""");

            StripeWebhookEvent result = verifier.Verify(body,
                Sign(body, _now.ToUnixTimeSeconds()));

            Assert.Equal("cs_test", result.ObjectId);
        }

        private static string Sign(byte[] body, long timestamp)
        {
            byte[] prefix = Encoding.ASCII.GetBytes(timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
            byte[] signed = new byte[prefix.Length + body.Length];
            prefix.CopyTo(signed, 0);
            body.CopyTo(signed, prefix.Length);
            byte[] hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_test"), signed);
            return $"t={timestamp},v1={Convert.ToHexStringLower(hash)}";
        }

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _now;

            public FixedTimeProvider(DateTimeOffset now)
            {
                _now = now;
            }

            public override DateTimeOffset GetUtcNow()
            {
                return _now;
            }
        }
    }
}
