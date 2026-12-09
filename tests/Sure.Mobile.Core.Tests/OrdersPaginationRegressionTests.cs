using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class OrdersPaginationRegressionTests
    {
        [Fact]
        public void OrdersPage_CommitsCompletePageAndCursorBeforeFetchingAnotherPage()
        {
            string source = LoadOrdersPageSource();
            int begin = source.IndexOf("private async Task LoadAsync(bool more)", StringComparison.Ordinal);
            int end = source.IndexOf("private void UpdateFilterTabs()", begin, StringComparison.Ordinal);
            Assert.True(begin >= 0 && end > begin);
            string load = source[begin..end];

            int stageItem = load.IndexOf("pageItems.Add(item);", StringComparison.Ordinal);
            int appendPage = load.IndexOf("foreach (VerticalStackLayout item in pageItems)", StringComparison.Ordinal);
            int commitCursor = load.IndexOf("_loads.Finish(load, cursor, true)", StringComparison.Ordinal);
            int beginNextPage = load.IndexOf("load = _loads.Begin(filter, true, operation.Token);",
                StringComparison.Ordinal);
            int loopEnd = load.IndexOf("while (cursor != null && matchedCount < 20 && pagesRead < 4)",
                StringComparison.Ordinal);

            Assert.True(stageItem >= 0 && appendPage > stageItem &&
                commitCursor > appendPage && beginNextPage > commitCursor &&
                loopEnd > beginNextPage,
                "Each API page must be staged, appended, and its cursor committed before requesting the next page.");
        }

        [Fact]
        public void OrdersPage_RetryAfterPartialBatchResumesAtLastCommittedCursor()
        {
            string source = LoadOrdersPageSource();
            int begin = source.IndexOf("private async void OnRefreshClicked(", StringComparison.Ordinal);
            int end = source.IndexOf("private async void OnMoreClicked(", begin, StringComparison.Ordinal);
            Assert.True(begin >= 0 && end > begin);
            string retry = source[begin..end];

            Assert.Contains("await LoadAsync(sender == RetryButton && _loads.Cursor != null);", retry);
            Assert.Contains("if (!more)", source);
            Assert.Contains("Items.Children.Clear();", source);
        }

        [Fact]
        public void ProductListLoadState_PreservesCommittedCursorAfterNextPageFails()
        {
            ProductListLoadState state = new ProductListLoadState();
            state.Activate();
            ProductListLoad first = state.Begin("buyer|active|digital", false, CancellationToken.None);
            Assert.True(state.Finish(first, "after-first", true));

            ProductListLoad failed = state.Begin("buyer|active|digital", true, CancellationToken.None);
            Assert.Equal("after-first", failed.Cursor);
            Assert.True(state.Finish(failed, null, false));
            Assert.Equal("after-first", state.Cursor);

            ProductListLoad retry = state.Begin("buyer|active|digital", true, CancellationToken.None);
            Assert.Equal("after-first", retry.Cursor);
            Assert.True(state.Finish(retry, null, true));
            Assert.Null(state.Cursor);
        }

        private static string LoadOrdersPageSource()
        {
            DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null &&
                !Directory.Exists(Path.Combine(directory.FullName, "src", "Sure.Mobile")))
            {
                directory = directory.Parent;
            }

            Assert.NotNull(directory);
            return File.ReadAllText(Path.Combine(directory!.FullName,
                "src", "Sure.Mobile", "Pages", "OrdersPage.xaml.cs"));
        }
    }
}
