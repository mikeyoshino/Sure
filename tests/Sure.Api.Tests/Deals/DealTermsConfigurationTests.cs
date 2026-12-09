using Microsoft.Extensions.Configuration;
using Sure.Api.Features.Deals;

namespace Sure.Api.Tests.Deals
{
    public sealed class DealTermsConfigurationTests
    {
        [Fact]
        public void GetRequired_WhenCanonicalVersionAndUrlAreConfigured_ReturnsActiveTerms()
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:Policies:DealTerms:Version"] = "v2026",
                    ["Sure:Policies:DealTerms:Url"] = "https://example.org/deals/v2026"
                }).Build();

            PolicyDocument terms = DealTermsConfiguration.GetRequired(configuration);

            Assert.Equal("v2026", terms.Version);
            Assert.Equal("https://example.org/deals/v2026", terms.Url);
        }

        [Fact]
        public void GetRequired_WhenOnlyObsoleteSettingsExist_FailsClosed()
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:DealTermsVersion"] = "v2025",
                    ["Sure:DealTermsUrl"] = "https://example.org/deals/v2025"
                }).Build();

            Assert.Throws<InvalidOperationException>(() =>
            {
                DealTermsConfiguration.GetRequired(configuration);
            });
        }

        [Fact]
        public void GetRequired_WhenCanonicalAndObsoleteSettingsConflict_FailsClosed()
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:Policies:DealTerms:Version"] = "v2026",
                    ["Sure:Policies:DealTerms:Url"] = "https://example.org/deals/v2026",
                    ["Sure:DealTermsVersion"] = "v2025",
                    ["Sure:DealTermsUrl"] = "https://example.org/deals/v2025"
                }).Build();

            Assert.Throws<InvalidOperationException>(() =>
            {
                DealTermsConfiguration.GetRequired(configuration);
            });
        }

        [Theory]
        [InlineData("http://example.org/deals/v2026")]
        [InlineData("https://user@example.org/deals/v2026")]
        [InlineData("/deals/v2026")]
        public void GetRequired_WhenUrlIsNotAbsoluteSecurePublicUrl_FailsClosed(string url)
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Sure:Policies:DealTerms:Version"] = "v2026",
                    ["Sure:Policies:DealTerms:Url"] = url
                }).Build();

            Assert.Throws<InvalidOperationException>(() =>
            {
                DealTermsConfiguration.GetRequired(configuration);
            });
        }
    }
}
