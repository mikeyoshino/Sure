namespace Sure.Mobile.Core
{
    public readonly record struct PageEntryMotion(
        long Sequence,
        double StartOpacity,
        double StartOffset,
        uint DurationMilliseconds);

    public readonly record struct PressMotion(double Scale, uint DurationMilliseconds);

    public sealed class VisualTransition
    {
        public const bool UsePlatformSlide = false;

        private long _sequence;

        public PageEntryMotion Begin(bool reduceMotion)
        {
            long sequence = ++_sequence;
            if (reduceMotion)
            {
                return new PageEntryMotion(sequence, 1, 0, 0);
            }

            return new PageEntryMotion(sequence, 0.6, 5, 180);
        }

        public bool IsCurrent(PageEntryMotion entry)
        {
            return entry.Sequence == _sequence;
        }

        public static PressMotion Press(bool pressed, bool reduceMotion)
        {
            if (reduceMotion)
            {
                return new PressMotion(1, 0);
            }

            if (pressed)
            {
                return new PressMotion(0.986, 140);
            }

            return new PressMotion(1, 140);
        }

        public static double PageEaseOut(double elapsed)
        {
            if (elapsed <= 0)
            {
                return 0;
            }

            if (elapsed >= 1)
            {
                return 1;
            }

            double lower = 0;
            double upper = 1;
            for (int iteration = 0; iteration < 16; iteration++)
            {
                double candidate = (lower + upper) / 2;
                double x = candidate * candidate * (1.74 - 0.74 * candidate);
                if (x < elapsed)
                {
                    lower = candidate;
                }
                else
                {
                    upper = candidate;
                }
            }

            double time = (lower + upper) / 2;
            return time * time * (3 - 2 * time);
        }

        public static double TapScale(double elapsed, bool reduceMotion)
        {
            if (reduceMotion || elapsed <= 0 || elapsed >= 1)
            {
                return 1;
            }

            return 1 - 0.056 * elapsed * (1 - elapsed);
        }
    }
}
