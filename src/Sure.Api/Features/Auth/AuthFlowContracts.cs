using System.ComponentModel.DataAnnotations;
using Sure.Api.Features.Members;

namespace Sure.Api.Features.Auth
{
    public sealed class OtpRequest
    {
        [Required]
        public required string PhoneNumber { get; set; }
        [Required]
        public required string PrivacyNoticeVersion { get; set; }
    }

    public sealed class OtpVerificationRequest
    {
        [Required]
        public required string ChallengeId { get; set; }
        [Required]
        public required string Otp { get; set; }
    }

    public sealed class RegistrationRequest
    {
        [Required]
        public required string RegistrationToken { get; set; }
        [Required]
        public required string DisplayName { get; set; }
        public required bool AcceptTerms { get; set; }
        [Required]
        public required string TermsVersion { get; set; }
        [Required]
        public required string PrivacyNoticeVersion { get; set; }
    }

    public sealed class OtpChallengeResponse
    {
        public string ChallengeId { get; }
        public string PhoneMasked { get; }
        public DateTimeOffset ExpiresAt { get; }
        public DateTimeOffset ResendAvailableAt { get; }
        public int RemainingAttempts { get; }

        public OtpChallengeResponse(
            string challengeId, string phoneMasked, DateTimeOffset expiresAt,
            DateTimeOffset resendAvailableAt, int remainingAttempts)
        {
            ChallengeId = challengeId;
            PhoneMasked = phoneMasked;
            ExpiresAt = expiresAt;
            ResendAvailableAt = resendAvailableAt;
            RemainingAttempts = remainingAttempts;
        }
    }

    public sealed class AuthResultResponse
    {
        public string NextStep { get; }
        public MemberResponse? Member { get; }
        public string? RegistrationToken { get; }
        public DateTimeOffset? RegistrationExpiresAt { get; }

        public AuthResultResponse(
            string nextStep, MemberResponse? member,
            string? registrationToken, DateTimeOffset? registrationExpiresAt)
        {
            NextStep = nextStep;
            Member = member;
            RegistrationToken = registrationToken;
            RegistrationExpiresAt = registrationExpiresAt;
        }
    }

    public sealed class RegistrationResult
    {
        public MemberResponse Member { get; }
        public bool Created { get; }

        public RegistrationResult(MemberResponse member, bool created)
        {
            Member = member;
            Created = created;
        }
    }

    public interface IAuthFlowService
    {
        Task<OtpChallengeResponse> RequestOtpAsync(
            OtpRequest request, CancellationToken cancellationToken);
        Task<AuthResultResponse> VerifyOtpAsync(
            OtpVerificationRequest request, CancellationToken cancellationToken);
        Task<RegistrationResult> RegisterAsync(
            RegistrationRequest request, CancellationToken cancellationToken);
    }

    public sealed class UnavailableAuthFlowService : IAuthFlowService
    {
        public Task<OtpChallengeResponse> RequestOtpAsync(
            OtpRequest request, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException(
                "A durable OTP challenge store, rate limit and SMS provider are required.");
        }

        public Task<AuthResultResponse> VerifyOtpAsync(
            OtpVerificationRequest request, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException(
                "A durable OTP challenge store, rate limit and SMS provider are required.");
        }

        public Task<RegistrationResult> RegisterAsync(
            RegistrationRequest request, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException(
                "A durable OTP challenge store, rate limit and SMS provider are required.");
        }
    }
}
