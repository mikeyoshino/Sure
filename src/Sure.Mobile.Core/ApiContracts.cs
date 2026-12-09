using System.Net;

namespace Sure.Mobile.Core
{
    public enum ApiFailureKind
    {
        None,
        Http,
        Network,
        Protocol
    }

    public sealed class ApiResult<T> where T : class
    {
        public bool IsSuccess { get; }
        public T? Data { get; }
        public HttpStatusCode? StatusCode { get; }
        public int? ErrorCode { get; }
        public TimeSpan? RetryAfter { get; }
        public ApiFailureKind FailureKind { get; }

        private ApiResult(T? data, HttpStatusCode? statusCode, int? errorCode,
            TimeSpan? retryAfter, ApiFailureKind failureKind)
        {
            Data = data;
            StatusCode = statusCode;
            ErrorCode = errorCode;
            RetryAfter = retryAfter;
            FailureKind = failureKind;
            IsSuccess = failureKind == ApiFailureKind.None && data != null;
        }

        internal static ApiResult<T> Succeeded(T data, HttpStatusCode status)
        {
            return new ApiResult<T>(data, status, null, null, ApiFailureKind.None);
        }

        internal static ApiResult<T> Failed(HttpStatusCode status, int code, TimeSpan? retryAfter)
        {
            return new ApiResult<T>(null, status, code, retryAfter, ApiFailureKind.Http);
        }

        internal static ApiResult<T> NetworkError()
        {
            return new ApiResult<T>(null, null, null, null, ApiFailureKind.Network);
        }

        internal static ApiResult<T> ProtocolError(HttpStatusCode? status)
        {
            return new ApiResult<T>(null, status, null, null, ApiFailureKind.Protocol);
        }

        internal static ApiResult<T> FromFailure<TSource>(ApiResult<TSource> source)
            where TSource : class
        {
            return new ApiResult<T>(
                null, source.StatusCode, source.ErrorCode, source.RetryAfter, source.FailureKind);
        }
    }

    public sealed class ApiEnvelope<T> where T : class
    {
        public bool? Success { get; set; }
        public T? Data { get; set; }
        public int? Code { get; set; }
    }

    public sealed class BootstrapResponse
    {
        public string CsrfToken { get; set; } = "";
        public BootstrapPolicies Policies { get; set; } = new BootstrapPolicies();
        public BootstrapLimits Limits { get; set; } = new BootstrapLimits();
        public BootstrapPricing Pricing { get; set; } = new BootstrapPricing();
        public BootstrapAuth Auth { get; set; } = new BootstrapAuth();
        public string[] PaymentMethods { get; set; } = [];
        public CarrierResponse[] Carriers { get; set; } = [];
        public BootstrapCapabilities Capabilities { get; set; } = new BootstrapCapabilities();
    }

    public sealed class BootstrapCapabilities
    {
        public bool DigitalTradingEnabled { get; set; }
    }

    public sealed class BootstrapPolicies
    {
        public PolicyDocument Terms { get; set; } = new PolicyDocument();
        public PolicyDocument Privacy { get; set; } = new PolicyDocument();
        public PolicyDocument DealTerms { get; set; } = new PolicyDocument();
    }

    public sealed class PolicyDocument
    {
        public string Version { get; set; } = "";
        public string Url { get; set; } = "";
    }

    public sealed class BootstrapLimits
    {
        public int MaxProductPhotos { get; set; }
        public int MaxPhotoBytes { get; set; }
        public int MaxPhotoPixels { get; set; }
        public int MaxTitleLength { get; set; }
        public int MaxDescriptionLength { get; set; }
        public int MaxDefectsLength { get; set; }
        public int MaxCaptionLength { get; set; }
        public int MaxDisplayNameLength { get; set; }
        public int MaxRecipientNameLength { get; set; }
        public int MaxRecipientAddressLength { get; set; }
        public int MaxTrackingNumberLength { get; set; }
        public int MaxIssueLength { get; set; }
        public int MaxGameNameLength { get; set; }
        public int MaxDigitalDeliveryBytes { get; set; }
    }

    public sealed class BootstrapPricing
    {
        public string Currency { get; set; } = "";
        public int BuyerFeeBasisPoints { get; set; }
        public int SellerFeeBasisPoints { get; set; }
        public string Rounding { get; set; } = "";
        public int InspectionHours { get; set; }
    }

    public sealed class BootstrapAuth
    {
        public int OtpLength { get; set; }
        public int OtpExpiresInSeconds { get; set; }
        public int OtpResendAfterSeconds { get; set; }
        public int OtpMaxAttempts { get; set; }
    }

    public sealed class CarrierResponse
    {
        public string Code { get; set; } = "";
        public string Label { get; set; } = "";
        public bool DeliveryTrackingSupported { get; set; }
    }

    public sealed class OtpChallengeResponse
    {
        public string ChallengeId { get; set; } = "";
        public string PhoneMasked { get; set; } = "";
        public DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset ResendAvailableAt { get; set; }
        public int RemainingAttempts { get; set; }
    }

    public sealed class AuthResultResponse
    {
        public string NextStep { get; set; } = "";
        public MemberResponse? Member { get; set; }
        public string? RegistrationToken { get; set; }
        public DateTimeOffset? RegistrationExpiresAt { get; set; }
    }

    public sealed class MemberResponse
    {
        public required Guid Id { get; set; }
        public required string DisplayName { get; set; }
        public required string PhoneE164 { get; set; }
        public required DateTimeOffset PhoneVerifiedAt { get; set; }
        public required string AccountStatus { get; set; }
        public required string SellerStatus { get; set; }
        public string[] AvailableModes { get; set; } = [];
        public required SellerReadinessResponse SellerReadiness { get; set; }
        public required MaskedBankAccountResponse? ActiveBankAccount { get; set; }
    }

    public sealed class SellerReadinessResponse
    {
        public bool CanAcceptPayment { get; set; }
        public int[] BlockingCodes { get; set; } = [];
    }

    public sealed class MaskedBankAccountResponse
    {
        public Guid Id { get; set; }
        public string BankCode { get; set; } = "";
        public string AccountLast4 { get; set; } = "";
        public string VerificationStatus { get; set; } = "";
        public bool IsActive { get; set; }
    }

    public sealed class DashboardResponse
    {
        public string Role { get; set; } = "seller";
        public required string Currency { get; set; }
        public required long PendingAmountMinor { get; set; }
        public required long HeldForIssueMinor { get; set; }
        public required long PayoutProcessingMinor { get; set; }
        public required int PendingOrderCount { get; set; }
        public required OrderListItemResponse[] LatestOrders { get; set; }
    }

    public sealed class BuyerDashboardResponse
    {
        public required string Role { get; set; }
        public required int AwaitingPaymentCount { get; set; }
        public required int AwaitingShipmentCount { get; set; }
        public required int ShippedCount { get; set; }
        public required int InspectionCount { get; set; }
        public required int OpenIssueCount { get; set; }
        public required int DigitalReadyCount { get; set; }
        public required OrderListItemResponse[] LatestOrders { get; set; }
    }

    public sealed class OrderListItemResponse
    {
        public Guid Id { get; set; }
        public string OrderNumber { get; set; } = "";
        public string ProductType { get; set; } = "physical";
        public string ViewerRole { get; set; } = "";
        public string Status { get; set; } = "";
        public string Title { get; set; } = "";
        public string? CoverPhotoUrl { get; set; }
        public DigitalDeliveryResponse? DigitalDelivery { get; set; }
        public long ItemPriceMinor { get; set; }
        public long BuyerTotalMinor { get; set; }
        public long SellerTotalMinor { get; set; }
        public string Currency { get; set; } = "";
        public string? PayoutStatus { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }
}
