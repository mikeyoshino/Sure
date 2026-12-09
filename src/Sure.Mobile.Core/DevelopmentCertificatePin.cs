using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Sure.Mobile.Core
{
    public static class DevelopmentCertificatePin
    {
        public static bool Matches(X509Certificate2? certificate, string? expectedSha256, Uri? endpoint)
        {
            if (certificate == null || endpoint == null ||
                endpoint.Scheme != Uri.UriSchemeHttps ||
                endpoint.Host != "localhost" || endpoint.Port != 7285 ||
                expectedSha256 == null)
            {
                return false;
            }

            string expected = expectedSha256.Trim();
            if (expected.Length != 64)
            {
                return false;
            }

            byte[] pinned;
            try
            {
                pinned = Convert.FromHexString(expected);
            }
            catch (FormatException)
            {
                return false;
            }

            byte[] fingerprint = SHA256.HashData(certificate.RawData);
            return CryptographicOperations.FixedTimeEquals(fingerprint, pinned);
        }
    }
}
