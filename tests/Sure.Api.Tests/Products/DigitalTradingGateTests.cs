using Microsoft.Extensions.Configuration;
using Sure.Api.Contracts;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Products
{
    public sealed class DigitalTradingGateTests
    {
        [Fact]
        public void IsEnabled_WithoutExternalKeyWrapper_StaysClosedDespiteFlags()
        {
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sure:Capabilities:DigitalTradingEnabled"] = "true",
                    ["Sure:Digital:PolicyApproved"] = "true",
                    ["Sure:Digital:PaymentApproved"] = "true"
                }).Build();
            DigitalTradingGate gate = new DigitalTradingGate(
                configuration, new UnavailableDigitalKeyWrapper());
            Assert.False(gate.IsEnabled);
            Assert.Equal(ApiErrorCode.DigitalTradingNotEnabled,
                Assert.Throws<BusinessException>(() => gate.EnsureEnabled()).Code);
        }
    }
}
