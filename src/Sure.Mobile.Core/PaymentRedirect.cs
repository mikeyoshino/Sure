namespace Sure.Mobile.Core
{
    public static class PaymentRedirect
    {
        public static bool TryGetHttpsUri(PaymentNextActionResponse? nextAction, out Uri? address)
        {
            address = null;
            if (nextAction?.Type != "redirect" ||
                !Uri.TryCreate(nextAction.Url, UriKind.Absolute, out Uri? candidate) ||
                candidate.Scheme != Uri.UriSchemeHttps ||
                candidate.UserInfo.Length != 0)
            {
                return false;
            }

            address = candidate;
            return true;
        }
    }
}
