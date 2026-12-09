using System.Text.RegularExpressions;

namespace Sure.Mobile.Core
{
    public sealed class ProductShareLink
    {
        public string Url { get; }

        private ProductShareLink(string url)
        {
            Url = url;
        }

        public static bool TryCreate(string? url, out ProductShareLink? link)
        {
            link = null;
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ||
                address.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(address.UserInfo) ||
                !string.IsNullOrEmpty(address.Query) ||
                !string.IsNullOrEmpty(address.Fragment) ||
                !Regex.IsMatch(address.AbsolutePath, @"\A/deals/[A-Za-z0-9_-]{1,256}\z"))
            {
                return false;
            }

            link = new ProductShareLink(url!);
            return true;
        }
    }
}
