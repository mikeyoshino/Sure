using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class ProductListLoadStateTests
    {
        [Fact]
        public async Task Deactivate_DuringDelayedCoverLoad_DoesNotLeaveBusyOnReturn()
        {
            ProductListLoadState state = new ProductListLoadState();
            state.Activate();
            ProductListLoad old = state.Begin("active", false, CancellationToken.None);
            TaskCompletionSource<bool> cover = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Task<bool> render = RenderAfterPhotoAsync(state, old, cover.Task);

            state.Deactivate();
            Assert.False(state.IsBusy);
            Assert.True(old.Token.IsCancellationRequested);
            state.Activate();
            ProductListLoad resumed = state.Begin("active", false, CancellationToken.None);
            cover.SetResult(true);

            Assert.False(await render);
            Assert.False(state.Finish(old, "stale-cursor", true));
            Assert.True(state.Finish(resumed, null, true));
            Assert.False(state.IsBusy);
        }

        [Fact]
        public void FilterChanged_DuringLoad_CancelsOldRequestAndRejectsItsItemsAndCursor()
        {
            ProductListLoadState state = new ProductListLoadState();
            state.Activate();
            ProductListLoad active = state.Begin("active", false, CancellationToken.None);

            ProductListLoad draft = state.Begin("draft", false, CancellationToken.None);

            Assert.True(active.Token.IsCancellationRequested);
            Assert.False(state.IsCurrent(active));
            Assert.False(state.Finish(active, "active-next", true));
            Assert.Null(draft.Cursor);
            Assert.True(state.Finish(draft, "draft-next", true));
            Assert.Equal("draft-next", state.Cursor);
            ProductListLoad more = state.Begin("draft", true, CancellationToken.None);
            Assert.Equal("draft-next", more.Cursor);
            Assert.Equal("draft", more.Filter);
        }

        private static async Task<bool> RenderAfterPhotoAsync(
            ProductListLoadState state, ProductListLoad load, Task photo)
        {
            await photo;
            return state.IsCurrent(load);
        }
    }
}
