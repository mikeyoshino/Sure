using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class DashboardValueLoadStateTests
    {
        [Fact]
        public void Begin_WithoutConfirmedData_ShowsOnlySpinner()
        {
            DashboardValueLoadState state = new DashboardValueLoadState();

            state.Begin();

            Assert.False(state.HasConfirmed);
            Assert.True(state.IsLoading);
        }

        [Fact]
        public void Begin_AfterSuccess_RetainsValueWhileRefreshing()
        {
            DashboardValueLoadState state = new DashboardValueLoadState();
            state.Begin();
            state.Complete(true);

            state.Begin();

            Assert.True(state.HasConfirmed);
            Assert.True(state.IsLoading);
        }

        [Fact]
        public void FailedRefresh_PreservesConfirmedDataButStopsSpinner()
        {
            DashboardValueLoadState state = new DashboardValueLoadState();
            state.Begin();
            state.Complete(true);
            state.Begin();

            state.Complete(false);

            Assert.True(state.HasConfirmed);
            Assert.False(state.IsLoading);
        }

        [Fact]
        public void Reset_AfterMemberChanges_ClearsPreviousMembersData()
        {
            DashboardValueLoadState state = new DashboardValueLoadState();
            state.Begin();
            state.Complete(true);

            state.Reset();

            Assert.False(state.HasConfirmed);
            Assert.False(state.IsLoading);
        }
    }
}
