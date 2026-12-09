namespace Sure.Api.Features.Auth
{
    public sealed class PolicyDocument
    {
        public string Version { get; }
        public string Url { get; }

        public PolicyDocument(string version, string url)
        {
            Version = version;
            Url = url;
        }
    }

    public sealed class BootstrapPolicies
    {
        public PolicyDocument Terms { get; }
        public PolicyDocument Privacy { get; }
        public PolicyDocument DealTerms { get; }

        public BootstrapPolicies(PolicyDocument terms, PolicyDocument privacy, PolicyDocument dealTerms)
        {
            Terms = terms;
            Privacy = privacy;
            DealTerms = dealTerms;
        }
    }

    public sealed class BootstrapLimits
    {
        public int MaxProductPhotos { get; } = 6;
        public int MaxPhotoBytes { get; } = 10485760;
        public int MaxPhotoPixels { get; } = 30000000;
        public int MaxTitleLength { get; } = 100;
        public int MaxDescriptionLength { get; } = 1500;
        public int MaxDefectsLength { get; } = 1000;
        public int MaxCaptionLength { get; } = 100;
        public int MaxDisplayNameLength { get; } = 40;
        public int MaxRecipientNameLength { get; } = 120;
        public int MaxRecipientAddressLength { get; } = 700;
        public int MaxTrackingNumberLength { get; } = 60;
        public int MaxIssueLength { get; } = 1500;
        public int MaxGameNameLength { get; } = Features.Games.GameName.MaxLength;
        public int MaxDigitalDeliveryBytes { get; } = 8000;
    }

    public sealed class BootstrapCapabilities
    {
        public bool DigitalTradingEnabled { get; }

        public BootstrapCapabilities(bool digitalTradingEnabled)
        {
            DigitalTradingEnabled = digitalTradingEnabled;
        }
    }

    public sealed class BootstrapPricing
    {
        public string Currency { get; } = "THB";
        public int BuyerFeeBasisPoints { get; }
        public int SellerFeeBasisPoints { get; }
        public string Rounding { get; } = "half_up_minor";
        public int InspectionHours { get; }

        public BootstrapPricing(
            int buyerFeeBasisPoints,
            int sellerFeeBasisPoints,
            int inspectionHours)
        {
            if (buyerFeeBasisPoints < 0 || buyerFeeBasisPoints > 10000 ||
                sellerFeeBasisPoints < 0 || sellerFeeBasisPoints > 10000 ||
                inspectionHours <= 0)
            {
                throw new InvalidOperationException("Sure pricing configuration is invalid.");
            }

            BuyerFeeBasisPoints = buyerFeeBasisPoints;
            SellerFeeBasisPoints = sellerFeeBasisPoints;
            InspectionHours = inspectionHours;
        }
    }

    public sealed class BootstrapAuth
    {
        public int OtpLength { get; } = 6;
        public int OtpExpiresInSeconds { get; } = 300;
        public int OtpResendAfterSeconds { get; } = 30;
        public int OtpMaxAttempts { get; } = 5;
    }

    public sealed class BootstrapResponse
    {
        public string CsrfToken { get; }
        public BootstrapPolicies Policies { get; }
        public BootstrapLimits Limits { get; }
        public BootstrapPricing Pricing { get; }
        public BootstrapAuth Auth { get; }
        public BootstrapCapabilities Capabilities { get; }
        public string[] PaymentMethods { get; } = Array.Empty<string>();
        public CarrierResponse[] Carriers { get; }

        public BootstrapResponse(
            string csrfToken,
            BootstrapPolicies policies,
            BootstrapPricing pricing,
            CarrierResponse[] carriers,
            BootstrapCapabilities capabilities)
        {
            CsrfToken = csrfToken;
            Policies = policies;
            Limits = new BootstrapLimits();
            Pricing = pricing;
            Auth = new BootstrapAuth();
            Carriers = carriers;
            Capabilities = capabilities;
        }
    }

    public sealed class CarrierResponse
    {
        public string Code { get; }
        public string Label { get; }
        public bool DeliveryTrackingSupported { get; }

        public CarrierResponse(string code, string label, bool deliveryTrackingSupported)
        {
            Code = code;
            Label = label;
            DeliveryTrackingSupported = deliveryTrackingSupported;
        }
    }
}
