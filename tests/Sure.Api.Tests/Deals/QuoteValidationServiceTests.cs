using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sure.Api.Contracts;
using Sure.Api.Features.Deals;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Deals
{
    public sealed class QuoteValidationServiceTests
    {
        private static readonly string SigningKey =
            Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('q', 32)));

        [Fact]
        public void Validate_WhenSignedQuoteIsCurrent_ReturnsSignedTermsAndAmounts()
        {
            DateTimeOffset now = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
            QuoteTokenPayload expected = Sample(now.AddMinutes(5));
            IQuoteValidationService validator = CreateValidator(SigningKey, now);

            QuoteTokenPayload actual = validator.Validate(
                new QuoteTokenSigner(SigningKey).Sign(expected));

            Assert.Equal(expected.ProductId, actual.ProductId);
            Assert.Equal(expected.Revision, actual.Revision);
            Assert.Equal(expected.BuyerTotalMinor, actual.BuyerTotalMinor);
            Assert.Equal(expected.SellerTotalMinor, actual.SellerTotalMinor);
            Assert.Equal(expected.TermsVersion, actual.TermsVersion);
            Assert.Equal(expected.ExpiresAt, actual.ExpiresAt);
        }

        [Fact]
        public void Validate_WhenExpired_RejectsButAllowsSignatureVerificationForExistingOrderRetry()
        {
            DateTimeOffset now = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
            QuoteTokenPayload expired = Sample(now.AddSeconds(-1));
            IQuoteValidationService validator = CreateValidator(SigningKey, now);
            string token = new QuoteTokenSigner(SigningKey).Sign(expired);

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                validator.Validate(token);
            });
            QuoteTokenPayload verified = validator.VerifyForCheckout(token);

            Assert.Equal(ApiErrorCode.QuoteExpired, exception.Code);
            Assert.Equal(expired.ExpiresAt, verified.ExpiresAt);
        }

        [Fact]
        public void Validate_WhenSignedTotalsAreInconsistent_RejectsQuote()
        {
            DateTimeOffset now = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
            QuoteTokenPayload invalid = new QuoteTokenPayload(
                Guid.NewGuid(), 3, 10000, 0, 200, 0, 1, 10000,
                "THB", 24, "deal-v1", now.AddMinutes(5));
            IQuoteValidationService validator = CreateValidator(SigningKey, now);

            BusinessException exception = Assert.Throws<BusinessException>(() =>
            {
                validator.VerifyForCheckout(new QuoteTokenSigner(SigningKey).Sign(invalid));
            });

            Assert.Equal(ApiErrorCode.QuoteInvalid, exception.Code);
        }

        [Fact]
        public void AddProductDealFeatures_WhenSigningKeyMissing_FailsClosed()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(DateTimeOffset.UtcNow));
            services.AddProductDealFeatures();
            using ServiceProvider provider = services.BuildServiceProvider();

            IQuoteValidationService validator =
                provider.GetRequiredService<IQuoteValidationService>();
            Assert.Throws<InvalidOperationException>(() =>
            {
                validator.Validate("unsigned");
            });
        }

        private static IQuoteValidationService CreateValidator(string key, DateTimeOffset now)
        {
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Sure:QuoteSigningKey"] = key }).Build();
            return new QuoteValidationService(configuration, new FixedTimeProvider(now));
        }

        private static QuoteTokenPayload Sample(DateTimeOffset expiry)
        {
            return new QuoteTokenPayload(
                Guid.NewGuid(), 3, 10000, 0, 200, 0, 10200, 10000,
                "THB", 24, "deal-v1", expiry);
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
