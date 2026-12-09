using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class PaymentRedirectTests
    {
        [Fact]
        public void BackendRedirect_WhenPhoneClockPastExpiration_StillAllowsOpeningHttpsUrl()
        {
            PaymentNextActionResponse nextAction = new PaymentNextActionResponse
            {
                Type = "redirect",
                Url = "https://provider.example/pay",
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1)
            };

            bool allowed = PaymentRedirect.TryGetHttpsUri(nextAction, out Uri? address);

            Assert.True(allowed);
            Assert.Equal(nextAction.Url, address?.AbsoluteUri);
        }

        [Theory]
        [InlineData("http://provider.example/pay")]
        [InlineData("https://user:password@provider.example/pay")]
        public void UnsafeRedirect_IsRejected(string url)
        {
            PaymentNextActionResponse nextAction = new PaymentNextActionResponse
            {
                Type = "redirect",
                Url = url
            };

            Assert.False(PaymentRedirect.TryGetHttpsUri(nextAction, out _));
        }
    }
}
