using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class VisualTransitionTests
    {
        [Fact]
        public void Begin_WhenMotionIsEnabled_UsesHtmlPageEntryTiming()
        {
            VisualTransition transition = new VisualTransition();

            PageEntryMotion entry = transition.Begin(reduceMotion: false);

            Assert.Equal(0.6, entry.StartOpacity);
            Assert.Equal(5, entry.StartOffset);
            Assert.Equal(180u, entry.DurationMilliseconds);
            Assert.True(transition.IsCurrent(entry));
        }

        [Fact]
        public void Begin_WhenMotionIsReduced_DoesNotFadeOrMove()
        {
            VisualTransition transition = new VisualTransition();

            PageEntryMotion entry = transition.Begin(reduceMotion: true);

            Assert.Equal(1, entry.StartOpacity);
            Assert.Equal(0, entry.StartOffset);
            Assert.Equal(0u, entry.DurationMilliseconds);
        }

        [Fact]
        public void Begin_WhenNavigationChanges_InvalidatesPreviousEntry()
        {
            VisualTransition transition = new VisualTransition();
            PageEntryMotion previous = transition.Begin(reduceMotion: false);

            PageEntryMotion current = transition.Begin(reduceMotion: false);

            Assert.False(transition.IsCurrent(previous));
            Assert.True(transition.IsCurrent(current));
        }

        [Theory]
        [InlineData(true, false, 0.986, 140u)]
        [InlineData(false, false, 1, 140u)]
        [InlineData(true, true, 1, 0u)]
        public void Press_WhenMotionPreferenceChanges_UsesHtmlFeedback(
            bool pressed, bool reduceMotion, double expectedScale, uint expectedDuration)
        {
            PressMotion motion = VisualTransition.Press(pressed, reduceMotion);

            Assert.Equal(expectedScale, motion.Scale);
            Assert.Equal(expectedDuration, motion.DurationMilliseconds);
        }

        [Theory]
        [InlineData(0, true, 88)]
        [InlineData(1, true, 88)]
        [InlineData(2, true, 80)]
        [InlineData(3, true, 74)]
        [InlineData(3, false, 44)]
        public void TabWidth_WhenSelected_MatchesCompactHtmlPill(
            int tab, bool selected, double expectedWidth)
        {
            Assert.Equal(expectedWidth, VisualTabLayout.Width(tab, selected));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(0.5, 0.685)]
        [InlineData(1, 1)]
        public void PageEaseOut_FollowsCssEaseOutCurve(double elapsed, double expectedProgress)
        {
            double progress = VisualTransition.PageEaseOut(elapsed);

            Assert.InRange(progress, expectedProgress - 0.003, expectedProgress + 0.003);
        }

        [Theory]
        [InlineData(0, false, 1)]
        [InlineData(0.5, false, 0.986)]
        [InlineData(1, false, 1)]
        [InlineData(0.5, true, 1)]
        public void TapScale_WhenGestureCompletes_RestoresOriginalScale(
            double elapsed, bool reduceMotion, double expectedScale)
        {
            Assert.Equal(expectedScale, VisualTransition.TapScale(elapsed, reduceMotion));
        }

        [Fact]
        public void NativeNavigation_WhenPageEntryIsAnimated_DoesNotAddPlatformSlide()
        {
            Assert.False(VisualTransition.UsePlatformSlide);
        }
    }
}
