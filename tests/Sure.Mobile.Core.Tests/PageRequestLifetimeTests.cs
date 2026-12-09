using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class PageRequestLifetimeTests
    {
        [Fact]
        public void DeactivateAndResume_InvalidatesOldRequestEvenWhenItLaterCompletes()
        {
            PageRequestLifetime lifetime = new PageRequestLifetime();
            PageRequestLease oldRequest = lifetime.Activate();

            lifetime.Deactivate();
            PageRequestLease resumedRequest = lifetime.Activate();

            Assert.True(oldRequest.Token.IsCancellationRequested);
            Assert.False(lifetime.IsCurrent(oldRequest));
            Assert.True(lifetime.IsCurrent(resumedRequest));
            Assert.False(resumedRequest.Token.IsCancellationRequested);
        }
    }
}
