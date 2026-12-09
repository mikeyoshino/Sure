namespace Sure.Api.Features.Deals
{
    public static class DealTermsConfiguration
    {
        public static PolicyDocument GetRequired(IConfiguration configuration)
        {
            string? version = configuration["Sure:Policies:DealTerms:Version"];
            string? url = configuration["Sure:Policies:DealTerms:Url"];
            if (string.IsNullOrWhiteSpace(version) ||
                !Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ||
                address.Scheme != Uri.UriSchemeHttps ||
                address.UserInfo.Length != 0 ||
                configuration["Sure:DealTermsVersion"] != null ||
                configuration["Sure:DealTermsUrl"] != null)
            {
                throw new InvalidOperationException(
                    "One active deal terms version and public HTTPS URL are required.");
            }

            return new PolicyDocument
            {
                Version = version,
                Url = address.AbsoluteUri
            };
        }
    }
}
