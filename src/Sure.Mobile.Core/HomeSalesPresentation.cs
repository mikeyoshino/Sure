namespace Sure.Mobile.Core
{
    public enum HomeSalesState
    {
        Loading,
        Empty,
        Active,
        Unavailable
    }

    public static class HomeSalesPresentation
    {
        public static HomeSalesState ForProducts(bool success, ProductListResponse? products)
        {
            if (!success || products == null)
            {
                return HomeSalesState.Unavailable;
            }

            if (products.Items.Length == 0)
            {
                return HomeSalesState.Empty;
            }

            return HomeSalesState.Active;
        }
    }
}
