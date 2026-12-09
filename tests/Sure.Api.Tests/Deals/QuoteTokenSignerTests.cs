using System.Text;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;

namespace Sure.Api.Tests.Deals
{
    public sealed class QuoteTokenSignerTests
    {
        [Fact]
        public void Sign_WhenPayloadTampered_Rejects()
        {
            QuoteTokenSigner signer = new QuoteTokenSigner(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('k', 32))));
            QuoteTokenPayload payload = Sample();
            string token = signer.Sign(payload);
            string[] parts = token.Split('.');
            byte[] json = Base64UrlDecode(parts[0]);
            string modified = Encoding.UTF8.GetString(json).Replace("10000", "90000");
            string forged = Base64UrlEncode(Encoding.UTF8.GetBytes(modified)) + "." + parts[1];

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                signer.Verify(forged, payload.ExpiresAt.AddMinutes(-1));
            });

            Assert.Equal(ApiErrorCode.QuoteInvalid, exception.Code);
        }

        [Fact]
        public void Verify_WhenExpired_Rejects()
        {
            QuoteTokenSigner signer = new QuoteTokenSigner(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('k', 32))));
            QuoteTokenPayload payload = Sample();

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                signer.Verify(signer.Sign(payload), payload.ExpiresAt);
            });

            Assert.Equal(ApiErrorCode.QuoteExpired, exception.Code);
        }

        [Fact]
        public void VerifySignature_WhenQuoteExpired_ReturnsAuthenticatedPayloadForRetryComparison()
        {
            QuoteTokenSigner signer = new QuoteTokenSigner(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('k', 32))));
            QuoteTokenPayload expired = Sample();
            string token = signer.Sign(expired);

            QuoteTokenPayload verified = signer.VerifySignature(token);

            Assert.Equal(expired.ProductId, verified.ProductId);
            Assert.Equal(expired.ExpiresAt, verified.ExpiresAt);
        }

        [Fact]
        public void VerifySignature_WhenPayloadTampered_Rejects()
        {
            QuoteTokenSigner signer = new QuoteTokenSigner(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('k', 32))));
            string token = signer.Sign(Sample());
            string[] parts = token.Split('.');
            byte[] json = Base64UrlDecode(parts[0]);
            string altered = Encoding.UTF8.GetString(json).Replace("10000", "90000");

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                signer.VerifySignature(Base64UrlEncode(Encoding.UTF8.GetBytes(altered)) + "." + parts[1]);
            });

            Assert.Equal(ApiErrorCode.QuoteInvalid, exception.Code);
        }

        [Fact]
        public void VerifySignature_WhenSignatureUsesNonCanonicalBase64Url_Rejects()
        {
            QuoteTokenSigner signer = new QuoteTokenSigner(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('k', 32))));
            string[] parts = signer.Sign(Sample()).Split('.');
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
            int finalIndex = alphabet.IndexOf(parts[1][^1]);
            string changedSignature = parts[1][..^1] + alphabet[finalIndex + 1];
            Assert.NotEqual(parts[1], changedSignature);
            Assert.Equal(Base64UrlDecode(parts[1]), Base64UrlDecode(changedSignature));

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                signer.VerifySignature(parts[0] + "." + changedSignature);
            });

            Assert.Equal(ApiErrorCode.QuoteInvalid, exception.Code);
        }

        [Fact]
        public void Verify_WhenSignedPayloadIsValid_PreservesAgreedAmountsAndContainsNoSellerIdentity()
        {
            QuoteTokenSigner signer = new QuoteTokenSigner(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('k', 32))));
            QuoteTokenPayload payload = Sample();
            string signed = signer.Sign(payload);

            QuoteTokenPayload verified = signer.Verify(signed, payload.ExpiresAt.AddMinutes(-1));

            Assert.Equal(payload.ProductId, verified.ProductId);
            Assert.Equal(payload.Revision, verified.Revision);
            Assert.Equal(payload.BuyerTotalMinor, verified.BuyerTotalMinor);
            Assert.Equal(payload.TermsVersion, verified.TermsVersion);
            string tokenJson = Encoding.UTF8.GetString(Base64UrlDecode(signed.Split('.')[0]));
            Assert.DoesNotContain("sellerId", tokenJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("phone", tokenJson, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Verify_WhenSignedPayloadExceedsMaximumTokenSize_Rejects()
        {
            QuoteTokenSigner signer = new QuoteTokenSigner(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('k', 32))));
            QuoteTokenPayload original = Sample();
            QuoteTokenPayload oversized = new QuoteTokenPayload(
                original.ProductId, original.Revision,
                original.ItemPriceMinor, original.ShippingFeeMinor,
                original.BuyerFeeMinor, original.SellerFeeMinor,
                original.BuyerTotalMinor, original.SellerTotalMinor,
                original.Currency, original.InspectionHours,
                new string('a', 8192), original.ExpiresAt);

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                signer.Verify(signer.Sign(oversized), DateTimeOffset.UtcNow);
            });

            Assert.Equal(ApiErrorCode.QuoteInvalid, exception.Code);
        }

        private static QuoteTokenPayload Sample()
        {
            return new QuoteTokenPayload(
                Guid.NewGuid(), 2, 10000, 0, 200, 0, 10200, 10000,
                "THB", 24, "deal-v1", DateTimeOffset.UtcNow.AddMinutes(5));
        }

        private static byte[] Base64UrlDecode(string text)
        {
            return Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/') +
                new string('=', (4 - text.Length % 4) % 4));
        }

        private static string Base64UrlEncode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
