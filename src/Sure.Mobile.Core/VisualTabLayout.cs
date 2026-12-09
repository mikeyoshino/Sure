namespace Sure.Mobile.Core
{
    public static class VisualTabLayout
    {
        public static double Width(int tab, bool selected)
        {
            if (!selected)
            {
                return 44;
            }

            switch (tab)
            {
                case 0:
                case 1:
                    return 88;
                case 2:
                    return 80;
                case 3:
                    return 74;
                default:
                    throw new ArgumentOutOfRangeException(nameof(tab));
            }
        }
    }
}
