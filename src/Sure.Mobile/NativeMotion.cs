using Sure.Mobile.Core;

namespace Sure.Mobile
{
    internal static class NativeMotion
    {
        private static readonly BindableProperty PressFeedbackAttachedProperty =
            BindableProperty.CreateAttached(
                "PressFeedbackAttached",
                typeof(bool),
                typeof(NativeMotion),
                false);

        public static void Attach(Button button)
        {
            if ((bool)button.GetValue(PressFeedbackAttachedProperty))
            {
                return;
            }

            button.SetValue(PressFeedbackAttachedProperty, true);
            button.Pressed += OnPressed;
            button.Released += OnReleased;
        }

        public static void Attach(ImageButton button)
        {
            if ((bool)button.GetValue(PressFeedbackAttachedProperty))
            {
                return;
            }

            button.SetValue(PressFeedbackAttachedProperty, true);
            button.Pressed += OnPressed;
            button.Released += OnReleased;
        }

        private static void OnPressed(object? sender, EventArgs e)
        {
            if (sender is VisualElement element)
            {
                Press(element, true);
            }
        }

        private static void OnReleased(object? sender, EventArgs e)
        {
            if (sender is VisualElement element)
            {
                Press(element, false);
            }
        }

        private static bool ReduceMotion()
        {
#if ANDROID
            return Android.Provider.Settings.Global.GetFloat(
                Android.App.Application.Context.ContentResolver,
                "animator_duration_scale",
                1f) == 0f;
#else
            return false;
#endif
        }

        public static void Enter(VisualElement element, VisualTransition transition)
        {
            PageEntryMotion entry = transition.Begin(ReduceMotion());
            element.CancelAnimations();
            element.Opacity = entry.StartOpacity;
            element.TranslationY = entry.StartOffset;

            if (entry.DurationMilliseconds == 0)
            {
                return;
            }

            Animation animation = new Animation(progress =>
            {
                element.Opacity = entry.StartOpacity + (1 - entry.StartOpacity) * progress;
                element.TranslationY = entry.StartOffset * (1 - progress);
            });
            animation.Commit(
                element,
                "sure-page-entry",
                length: entry.DurationMilliseconds,
                easing: new Easing(VisualTransition.PageEaseOut),
                finished: (value, cancelled) =>
                {
                    if (transition.IsCurrent(entry) && !cancelled)
                    {
                        element.Opacity = 1;
                        element.TranslationY = 0;
                    }
                });
        }

        public static void Press(VisualElement element, bool pressed)
        {
            PressMotion motion = VisualTransition.Press(pressed, ReduceMotion());
            element.CancelAnimations();
            if (motion.DurationMilliseconds == 0)
            {
                element.Scale = motion.Scale;
                return;
            }

            new Animation(value =>
            {
                element.Scale = value;
            }, element.Scale, motion.Scale).Commit(
                element,
                "sure-press",
                length: motion.DurationMilliseconds,
                easing: Easing.CubicOut);
        }

        public static void Tap(VisualElement element)
        {
            bool reduceMotion = ReduceMotion();
            if (reduceMotion)
            {
                return;
            }

            element.CancelAnimations();
            element.Scale = 1;
            new Animation(elapsed =>
            {
                element.Scale = VisualTransition.TapScale(elapsed, false);
            }).Commit(
                element,
                "sure-tap",
                length: 140,
                easing: Easing.Linear,
                finished: (value, cancelled) =>
                {
                    if (!cancelled)
                    {
                        element.Scale = 1;
                    }
                });
        }
    }
}
