using System.Security.Cryptography;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Features.Members;
using Sure.Api.Persistence;
using Sure.Api.Persistence.Development;

namespace Sure.Api.Features.Auth.Development
{
    public sealed class DevelopmentAuthFlowService : IAuthFlowService
    {
        private readonly DevelopmentAuthDbContext _database;
        private readonly SureDbContext _members;
        private readonly IMemberReadService _memberReader;
        private readonly IHttpContextAccessor _contextAccessor;
        private readonly DevelopmentAuthOptions _options;
        private readonly TimeProvider _clock;

        public DevelopmentAuthFlowService(
            DevelopmentAuthDbContext database,
            SureDbContext members,
            IMemberReadService memberReader,
            IHttpContextAccessor contextAccessor,
            DevelopmentAuthOptions options,
            TimeProvider clock)
        {
            _database = database;
            _members = members;
            _memberReader = memberReader;
            _contextAccessor = contextAccessor;
            _options = options;
            _clock = clock;
        }

        public static bool IsNormalizedPhone(string phone)
        {
            return Regex.IsMatch(phone, @"^\+66[689][0-9]{8}$",
                RegexOptions.CultureInvariant);
        }

        public async Task<OtpChallengeResponse> RequestOtpAsync(
            OtpRequest request, CancellationToken cancellationToken)
        {
            string phone = NormalizePhone(request.PhoneNumber);
            if (request.PrivacyNoticeVersion != _options.PrivacyVersion)
            {
                throw new BusinessException(ApiErrorCode.PolicyVersionChanged);
            }
            if (!_options.TestAccounts.Contains(phone))
            {
                throw new InvalidOperationException(
                    "Phone delivery integration is unavailable for this account.");
            }
            HttpContext context = RequiredContext();
            string browserHash = BrowserHash(context);
            string ipHash = IpHash(context);
            DateTimeOffset now = _clock.GetUtcNow();
            string[] rateKeys = new[]
            {
                Digest("request-phone:" + phone),
                Digest("request-browser:" + browserHash),
                Digest("request-ip:" + ipHash)
            };
            _database.ChangeTracker.Clear();
            await using var transaction = await _database.Database
                .BeginTransactionAsync(cancellationToken);
            await LockKeysAsync(rateKeys, cancellationToken);
            OtpChallenge? latest = await _database.Challenges.AsNoTracking()
                .Where(challenge => challenge.PhoneE164 == phone)
                .OrderByDescending(challenge => challenge.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
            for (int index = 0; index < rateKeys.Length; index++)
            {
                int limit = 20;
                if (index == 0)
                {
                    limit = 10;
                }
                await IncrementRateAsync(rateKeys[index], limit, now, cancellationToken);
            }
            if (latest != null && latest.ResendAvailableAt > now)
            {
                await _database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                throw new BusinessException(ApiErrorCode.OtpResendTooSoon,
                    latest.ResendAvailableAt - now);
            }

            byte[] salt = RandomNumberGenerator.GetBytes(16);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
                _options.OtpCode, salt, 120_000, HashAlgorithmName.SHA256, 32);
            await _database.Challenges.Where(challenge =>
                    challenge.PhoneE164 == phone && challenge.ConsumedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(challenge => challenge.ConsumedAt, now),
                    cancellationToken);
            await _database.Challenges.Where(challenge =>
                    challenge.PhoneE164 == phone &&
                    challenge.ContinuationHash != null &&
                    challenge.RegisteredAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(challenge => challenge.ContinuationHash, (string?)null)
                    .SetProperty(challenge => challenge.ContinuationExpiresAt,
                        (DateTimeOffset?)null), cancellationToken);
            OtpChallenge created = new OtpChallenge
            {
                Id = NewOpaqueId(),
                PhoneE164 = phone,
                BrowserHash = browserHash,
                CodeHash = Convert.ToHexString(hash),
                CodeSalt = Convert.ToHexString(salt),
                CreatedAt = now,
                ExpiresAt = now.AddSeconds(300),
                ResendAvailableAt = now.AddSeconds(30),
                PrivacyNoticeVersion = _options.PrivacyVersion,
                PrivacyNoticeShownAt = now
            };
            _database.Challenges.Add(created);
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new OtpChallengeResponse(
                created.Id, "+66*****" + phone[^4..], created.ExpiresAt,
                created.ResendAvailableAt, 5);
        }

        public async Task<AuthResultResponse> VerifyOtpAsync(
            OtpVerificationRequest request, CancellationToken cancellationToken)
        {
            HttpContext context = RequiredContext();
            string browserHash = BrowserHash(context);
            if (request.ChallengeId == null || request.ChallengeId.Length > 64 ||
                request.Otp == null || request.Otp.Length != 6 ||
                !request.Otp.All(char.IsAsciiDigit))
            {
                throw new BusinessException(ApiErrorCode.OtpInvalid);
            }
            DateTimeOffset now = _clock.GetUtcNow();
            _database.ChangeTracker.Clear();
            await using var transaction = await _database.Database
                .BeginTransactionAsync(cancellationToken);
            OtpChallenge? challenge = await _database.Challenges
                .FromSqlInterpolated(
                    $"SELECT * FROM sure_dev.otp_challenges WHERE id = {request.ChallengeId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (challenge == null || challenge.BrowserHash != browserHash ||
                challenge.ConsumedAt != null)
            {
                throw new BusinessException(ApiErrorCode.OtpInvalid);
            }
            if (challenge.ExpiresAt <= now)
            {
                throw new BusinessException(ApiErrorCode.OtpExpired);
            }
            if (challenge.WrongAttempts >= 5)
            {
                throw new BusinessException(ApiErrorCode.OtpAttemptsExceeded,
                    RetryDelay(challenge.ExpiresAt, now));
            }
            byte[] submitted = Rfc2898DeriveBytes.Pbkdf2(
                request.Otp, Convert.FromHexString(challenge.CodeSalt),
                120_000, HashAlgorithmName.SHA256, 32);
            if (!CryptographicOperations.FixedTimeEquals(
                submitted, Convert.FromHexString(challenge.CodeHash)))
            {
                challenge.WrongAttempts++;
                await _database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                if (challenge.WrongAttempts >= 5)
                {
                    throw new BusinessException(ApiErrorCode.OtpAttemptsExceeded,
                        RetryDelay(challenge.ExpiresAt, now));
                }
                throw new BusinessException(ApiErrorCode.OtpInvalid);
            }

            User? member = await _members.Users.AsNoTracking()
                .SingleOrDefaultAsync(user => user.PhoneE164 == challenge.PhoneE164,
                    cancellationToken);
            if (member != null && member.AccountStatus != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }
            challenge.ConsumedAt = now;
            if (member != null)
            {
                await _database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                MemberResponse profile = await _memberReader.GetMemberAsync(
                    member.Id, cancellationToken);
                return new AuthResultResponse("ready", profile, null, null);
            }
            string token = NewOpaqueId();
            DateTimeOffset expiresAt = now.AddMinutes(10);
            challenge.ContinuationHash = Digest(token);
            challenge.ContinuationExpiresAt = expiresAt;
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new AuthResultResponse("complete_profile", null, token, expiresAt);
        }

        public async Task<RegistrationResult> RegisterAsync(
            RegistrationRequest request, CancellationToken cancellationToken)
        {
            if (request.RegistrationToken == null ||
                request.RegistrationToken.Length != 43)
            {
                throw new BusinessException(ApiErrorCode.RegistrationTokenInvalid);
            }
            HttpContext context = RequiredContext();
            string browserHash = BrowserHash(context);
            string tokenHash = Digest(request.RegistrationToken);
            DateTimeOffset now = _clock.GetUtcNow();
            _database.ChangeTracker.Clear();
            await using var transaction = await _database.Database
                .BeginTransactionAsync(cancellationToken);
            OtpChallenge? challenge = await _database.Challenges
                .FromSqlInterpolated(
                    $"SELECT * FROM sure_dev.otp_challenges WHERE continuation_hash = {tokenHash} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (challenge == null || challenge.BrowserHash != browserHash ||
                challenge.ContinuationExpiresAt <= now ||
                challenge.RegisteredAt != null || challenge.ConsumedAt == null)
            {
                throw new BusinessException(ApiErrorCode.RegistrationTokenInvalid);
            }
            if (!request.AcceptTerms)
            {
                throw new BusinessException(ApiErrorCode.TermsAcceptanceRequired);
            }
            if (request.TermsVersion != _options.TermsVersion ||
                request.PrivacyNoticeVersion != _options.PrivacyVersion ||
                challenge.PrivacyNoticeVersion != request.PrivacyNoticeVersion)
            {
                throw new BusinessException(ApiErrorCode.PolicyVersionChanged);
            }
            string displayName = request.DisplayName?.Trim() ?? "";
            if (displayName.Length < 1 || displayName.Length > 40)
            {
                throw new BusinessException(ApiErrorCode.DisplayNameInvalid);
            }
            await LockKeysAsync(new[] { Digest("register-phone:" + challenge.PhoneE164) },
                cancellationToken);
            User? existing = await _members.Users.AsNoTracking()
                .SingleOrDefaultAsync(user => user.PhoneE164 == challenge.PhoneE164,
                    cancellationToken);
            if (existing != null && existing.AccountStatus != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }
            Guid memberId = Guid.NewGuid();
            if (existing != null)
            {
                memberId = existing.Id;
            }
            bool created = false;
            if (existing == null)
            {
                string subject = "dev-phone:" + Digest(challenge.PhoneE164);
                int inserted = await _database.Database.ExecuteSqlInterpolatedAsync(
                    $@"INSERT INTO public.users (id, auth_subject, phone_e164, phone_verified_at,
                        display_name, account_status, seller_status, terms_version,
                        terms_accepted_at, privacy_notice_version, privacy_notice_shown_at,
                        created_at, updated_at)
                    VALUES ({memberId}, {subject}, {challenge.PhoneE164},
                        {challenge.ConsumedAt.Value}, {displayName}, {"active"},
                        {"not_started"}, {request.TermsVersion}, {now},
                        {challenge.PrivacyNoticeVersion}, {challenge.PrivacyNoticeShownAt},
                        {now}, {now})
                    ON CONFLICT (phone_e164) DO NOTHING", cancellationToken);
                created = inserted == 1;
            }
            challenge.RegisteredAt = now;
            challenge.ContinuationHash = null;
            await _database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            if (!created && existing == null)
            {
                existing = await _members.Users.AsNoTracking()
                    .SingleAsync(user => user.PhoneE164 == challenge.PhoneE164,
                        cancellationToken);
                memberId = existing.Id;
                if (existing.AccountStatus != "active")
                {
                    throw new BusinessException(ApiErrorCode.AccountUnavailable);
                }
            }
            MemberResponse profile = await _memberReader.GetMemberAsync(
                memberId, cancellationToken);
            return new RegistrationResult(profile, created);
        }

        private static string NormalizePhone(string? raw)
        {
            string phone = raw?.Trim() ?? "";
            if (Regex.IsMatch(phone, @"^0[689][0-9]{8}$",
                RegexOptions.CultureInvariant))
            {
                phone = "+66" + phone[1..];
            }
            if (!IsNormalizedPhone(phone))
            {
                throw new BusinessException(ApiErrorCode.PhoneNumberInvalid);
            }
            return phone;
        }

        private HttpContext RequiredContext()
        {
            return _contextAccessor.HttpContext
                ?? throw new InvalidOperationException("The browser auth context is required.");
        }

        private static string BrowserHash(HttpContext context)
        {
            if (!context.Request.Cookies.TryGetValue(
                "Sure.Antiforgery", out string? cookie) ||
                string.IsNullOrWhiteSpace(cookie) || cookie.Length > 4096)
            {
                throw new InvalidOperationException("A bootstrap browser cookie is required.");
            }
            return Digest("browser:" + cookie);
        }

        private static string IpHash(HttpContext context)
        {
            IPAddress address = context.Connection.RemoteIpAddress
                ?? throw new InvalidOperationException("The remote address is required.");
            return Digest("ip:" + address.MapToIPv6());
        }

        private async Task LockKeysAsync(
            IEnumerable<string> keys, CancellationToken cancellationToken)
        {
            foreach (string key in keys.OrderBy(value => value, StringComparer.Ordinal))
            {
                long lockId = BitConverter.ToInt64(Convert.FromHexString(key), 0);
                await _database.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock({lockId})", cancellationToken);
            }
        }

        private async Task IncrementRateAsync(
            string key, int limit, DateTimeOffset now, CancellationToken cancellationToken)
        {
            AuthRateState? state = await _database.RateStates
                .SingleOrDefaultAsync(row => row.KeyHash == key, cancellationToken);
            if (state == null)
            {
                _database.RateStates.Add(new AuthRateState
                {
                    KeyHash = key,
                    WindowStartedAt = now,
                    Count = 1
                });
                return;
            }
            if (state.WindowStartedAt.AddHours(1) <= now)
            {
                state.WindowStartedAt = now;
                state.Count = 0;
            }
            if (state.Count >= limit)
            {
                throw new BusinessException(ApiErrorCode.AuthRateLimitExceeded,
                    state.WindowStartedAt.AddHours(1) - now);
            }
            state.Count++;
        }

        private static TimeSpan RetryDelay(DateTimeOffset expiresAt, DateTimeOffset now)
        {
            TimeSpan remaining = expiresAt - now;
            if (remaining <= TimeSpan.Zero)
            {
                return TimeSpan.FromSeconds(1);
            }
            return remaining;
        }

        internal static string Digest(string value)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        }

        internal static string NewOpaqueId()
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
