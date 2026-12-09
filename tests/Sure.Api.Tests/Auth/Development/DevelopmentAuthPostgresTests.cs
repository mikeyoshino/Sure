using System.Security.Claims;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Auth.Development;
using Sure.Api.Features.Members;
using Sure.Api.Features.Products;
using Sure.Api.Persistence;
using Sure.Api.Persistence.Development;

namespace Sure.Api.Tests.Auth.Development
{
    public sealed class DevelopmentAuthPostgresTests
    {
        [Fact]
        public async Task RequestOtpAsync_EnforcesResendAndInvalidatesPreviousChallenge()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse first = await harness.RequestAsync();
            await harness.ExpectAsync(ApiErrorCode.OtpResendTooSoon,
                async () => await harness.RequestAsync());
            harness.Clock.Advance(TimeSpan.FromSeconds(30));

            OtpChallengeResponse second = await harness.RequestAsync();

            Assert.NotEqual(first.ChallengeId, second.ChallengeId);
            await harness.ExpectAsync(ApiErrorCode.OtpInvalid,
                async () => await harness.VerifyAsync(first.ChallengeId, "654321"));
            Assert.Equal("complete_profile",
                (await harness.VerifyAsync(second.ChallengeId, "654321")).NextStep);
        }

        [Fact]
        public async Task VerifyOtpAsync_ExpiresAfterFiveMinutesAndLimitsAttempts()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse first = await harness.RequestAsync();
            for (int attempt = 0; attempt < 4; attempt++)
            {
                await harness.ExpectAsync(ApiErrorCode.OtpInvalid,
                    async () => await harness.VerifyAsync(first.ChallengeId, "000000"));
            }
            await harness.ExpectAsync(ApiErrorCode.OtpAttemptsExceeded,
                async () => await harness.VerifyAsync(first.ChallengeId, "000000"));
            await harness.ExpectAsync(ApiErrorCode.OtpAttemptsExceeded,
                async () => await harness.VerifyAsync(first.ChallengeId, "654321"));
            harness.Clock.Advance(TimeSpan.FromSeconds(30));
            OtpChallengeResponse second = await harness.RequestAsync();
            harness.Clock.Advance(TimeSpan.FromSeconds(300));
            await harness.ExpectAsync(ApiErrorCode.OtpExpired,
                async () => await harness.VerifyAsync(second.ChallengeId, "654321"));
        }

        [Fact]
        public async Task VerifyOtpAsync_IsSingleUseAndBoundToBrowser()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse challenge = await harness.RequestAsync();
            harness.Browser("different-browser");
            await harness.ExpectAsync(ApiErrorCode.OtpInvalid,
                async () => await harness.VerifyAsync(challenge.ChallengeId, "654321"));
            harness.Browser(harness.OriginalBrowser);

            AuthResultResponse result = await harness.VerifyAsync(challenge.ChallengeId, "654321");

            Assert.Equal("complete_profile", result.NextStep);
            Assert.Null(result.Member);
            await harness.ExpectAsync(ApiErrorCode.OtpInvalid,
                async () => await harness.VerifyAsync(challenge.ChallengeId, "654321"));
        }

        [Fact]
        public async Task RegisterAsync_RecordsServerPoliciesAndRejectsReplayedContinuation()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse challenge = await harness.RequestAsync();
            AuthResultResponse verified = await harness.VerifyAsync(challenge.ChallengeId, "654321");
            string token = Assert.IsType<string>(verified.RegistrationToken);
            await harness.ExpectAsync(ApiErrorCode.TermsAcceptanceRequired,
                async () => await harness.RegisterAsync(token, false));

            RegistrationResult registered = await harness.RegisterAsync(token);

            Assert.True(registered.Created);
            Assert.Equal("active", registered.Member.AccountStatus);
            await harness.ExpectAsync(ApiErrorCode.RegistrationTokenInvalid,
                async () => await harness.RegisterAsync(token));
            await using SureDbContext database = harness.BusinessDatabase();
            User saved = await database.Users.SingleAsync(user => user.Id == registered.Member.Id);
            Assert.Equal("dev-v1", saved.TermsVersion);
            Assert.Equal("dev-v1", saved.PrivacyNoticeVersion);
            Assert.Equal(harness.Clock.GetUtcNow(), saved.TermsAcceptedAt);
            Assert.Equal(harness.StartedAt, saved.PrivacyNoticeShownAt);
            Assert.Equal(harness.StartedAt, saved.PhoneVerifiedAt);
        }

        [Fact]
        public async Task VerifyOtpAsync_ExistingMemberReturnsReadyAndSuspendedMemberFails()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            Guid id = Guid.NewGuid();
            await using (SureDbContext database = harness.BusinessDatabase())
            {
                database.Users.Add(harness.CreateUser(id));
                await database.SaveChangesAsync();
            }
            OtpChallengeResponse challenge = await harness.RequestAsync();
            AuthResultResponse ready = await harness.VerifyAsync(challenge.ChallengeId, "654321");
            Assert.Equal("ready", ready.NextStep);
            Assert.Equal(id, ready.Member?.Id);
            Assert.Null(ready.RegistrationToken);
            JsonElement member = JsonSerializer.SerializeToElement(ready.Member,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(new[] { "buyer", "seller" },
                member.GetProperty("availableModes").EnumerateArray()
                    .Select(mode => mode.GetString()));
            await using (SureDbContext database = harness.BusinessDatabase())
            {
                User user = await database.Users.SingleAsync(member => member.Id == id);
                user.AccountStatus = "suspended";
                await database.SaveChangesAsync();
            }
            harness.Clock.Advance(TimeSpan.FromSeconds(30));
            OtpChallengeResponse another = await harness.RequestAsync();
            await harness.ExpectAsync(ApiErrorCode.AccountUnavailable,
                async () => await harness.VerifyAsync(another.ChallengeId, "654321"));
        }

        [Fact]
        public async Task MemberSessionAsync_RevokeAndSuspensionInvalidateSignedCookie()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            Guid id = Guid.NewGuid();
            await using (SureDbContext database = harness.BusinessDatabase())
            {
                database.Users.Add(harness.CreateUser(id));
                await database.SaveChangesAsync();
            }
            await harness.Sessions.SignInAsync(harness.Context, id, CancellationToken.None);
            string cookie = harness.Context.Response.Headers.SetCookie.ToString().Split(';')[0];
            DefaultHttpContext authenticated = harness.NewContext(cookie);
            ClaimsPrincipal principal = harness.Unprotect(cookie);
            authenticated.User = principal;
            Assert.True(await harness.Sessions.ValidateAsync(id,
                principal.FindFirstValue(ClaimTypes.Sid)!, CancellationToken.None));
            await using (SureDbContext database = harness.BusinessDatabase())
            {
                User user = await database.Users.SingleAsync(member => member.Id == id);
                user.AccountStatus = "suspended";
                await database.SaveChangesAsync();
            }
            await harness.ExpectAsync(ApiErrorCode.AccountUnavailable,
                async () => await harness.Sessions.ValidateAsync(
                    id, principal.FindFirstValue(ClaimTypes.Sid)!, CancellationToken.None));
            await using (SureDbContext database = harness.BusinessDatabase())
            {
                User user = await database.Users.SingleAsync(member => member.Id == id);
                user.AccountStatus = "active";
                await database.SaveChangesAsync();
            }

            await harness.Sessions.RevokeAsync(authenticated, CancellationToken.None);

            Assert.False(await harness.Sessions.ValidateAsync(id,
                principal.FindFirstValue(ClaimTypes.Sid)!, CancellationToken.None));
        }

        [Fact]
        public async Task MemberSessionAsync_ServerExpiryRejectsStillSignedCookie()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            Guid id = Guid.NewGuid();
            await using (SureDbContext database = harness.BusinessDatabase())
            {
                database.Users.Add(harness.CreateUser(id));
                await database.SaveChangesAsync();
            }
            await harness.Sessions.SignInAsync(harness.Context, id, CancellationToken.None);
            ClaimsPrincipal principal = harness.Unprotect(
                harness.Context.Response.Headers.SetCookie.ToString().Split(';')[0]);
            string sessionId = principal.FindFirstValue(ClaimTypes.Sid)!;
            Assert.True(await harness.Sessions.ValidateAsync(id, sessionId, CancellationToken.None));

            harness.Clock.Advance(TimeSpan.FromHours(12));

            Assert.False(await harness.Sessions.ValidateAsync(id, sessionId, CancellationToken.None));
        }

        [Fact]
        public async Task RequestOtpAsync_UnlistedNumberFailsClosed()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await harness.Flow.RequestOtpAsync(
                    new OtpRequest
                    {
                        PhoneNumber = "+66899999999",
                        PrivacyNoticeVersion = "dev-v1"
                    }, CancellationToken.None));
        }

        [Fact]
        public async Task RequestOtpAsync_Local09NumberUsesConfiguredE164Allowlist()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            string localNumber = "0" + harness.OtherPhone[3..];

            OtpChallengeResponse issued = await harness.RequestForPhoneAsync(localNumber);

            await using DevelopmentAuthDbContext database = harness.AuthDatabase();
            OtpChallenge challenge = await database.Challenges.AsNoTracking()
                .SingleAsync(row => row.Id == issued.ChallengeId);
            Assert.Equal(harness.OtherPhone, challenge.PhoneE164);
        }

        [Fact]
        public async Task RequestOtpAsync_DurablePhoneRateLimitReturnsRetryAfter()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            for (int attempt = 0; attempt < 10; attempt++)
            {
                await harness.RequestAsync();
                harness.Clock.Advance(TimeSpan.FromSeconds(30));
            }

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await harness.RequestAsync());

            Assert.Equal(ApiErrorCode.AuthRateLimitExceeded, exception.Code);
            Assert.True(exception.RetryAfter > TimeSpan.Zero);
        }

        [Fact]
        public async Task RequestOtpAsync_CooldownRetriesCountDurablyTowardPhoneLimit()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse challenge = await harness.RequestAsync();
            BusinessException first = await Assert.ThrowsAsync<BusinessException>(
                async () => await harness.RequestAsync());
            Assert.Equal(ApiErrorCode.OtpResendTooSoon, first.Code);
            Assert.True(first.RetryAfter > TimeSpan.Zero);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                await harness.ExpectAsync(ApiErrorCode.OtpResendTooSoon,
                    async () => await harness.RequestAsync());
            }
            string key = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes("request-phone:" + harness.Phone)));
            await using DevelopmentAuthDbContext database = harness.AuthDatabase();
            AuthRateState state = await database.RateStates.AsNoTracking()
                .SingleAsync(row => row.KeyHash == key);
            Assert.Equal(10, state.Count);

            BusinessException limited = await Assert.ThrowsAsync<BusinessException>(
                async () => await harness.RequestAsync());
            Assert.Equal(ApiErrorCode.AuthRateLimitExceeded, limited.Code);
            Assert.True(limited.RetryAfter > TimeSpan.Zero);
            Assert.Equal("complete_profile",
                (await harness.VerifyAsync(challenge.ChallengeId, "654321")).NextStep);
        }

        [Fact]
        public async Task RequestOtpAsync_AnotherBrowserCannotBypassPhoneResendCooldown()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse challenge = await harness.RequestAsync();
            harness.Browser("another-browser");

            await harness.ExpectAsync(ApiErrorCode.OtpResendTooSoon,
                async () => await harness.RequestAsync());

            harness.Browser(harness.OriginalBrowser);
            Assert.Equal("complete_profile",
                (await harness.VerifyAsync(challenge.ChallengeId, "654321")).NextStep);
        }

        [Fact]
        public async Task RequestOtpAsync_ChangingPhoneAndBrowserCannotBypassIpLimit()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            for (int attempt = 0; attempt < 20; attempt++)
            {
                harness.Browser("rotated-browser-" + attempt);
                string phone = attempt < 10 ? harness.Phone : harness.OtherPhone;
                await harness.RequestForPhoneAsync(phone);
                harness.Clock.Advance(TimeSpan.FromSeconds(30));
            }
            harness.Browser("rotated-browser-last");

            BusinessException exception = await Assert.ThrowsAsync<BusinessException>(
                async () => await harness.RequestForPhoneAsync(harness.ThirdPhone));

            Assert.Equal(ApiErrorCode.AuthRateLimitExceeded, exception.Code);
            Assert.True(exception.RetryAfter > TimeSpan.Zero);
        }

        [Fact]
        public async Task RegisterAsync_ExpiredContinuationCannotCreateMember()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse challenge = await harness.RequestAsync();
            AuthResultResponse verified = await harness.VerifyAsync(challenge.ChallengeId, "654321");
            harness.Clock.Advance(TimeSpan.FromMinutes(10));

            await harness.ExpectAsync(ApiErrorCode.RegistrationTokenInvalid,
                async () => await harness.RegisterAsync(verified.RegistrationToken!));

            await using SureDbContext database = harness.BusinessDatabase();
            Assert.False(await database.Users.AnyAsync(user => user.PhoneE164 == harness.Phone));
        }

        [Fact]
        public async Task RequestOtpAsync_NewChallengeInvalidatesOldRegistrationContinuation()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse first = await harness.RequestAsync();
            string continuation = (await harness.VerifyAsync(first.ChallengeId, "654321"))
                .RegistrationToken!;
            harness.Clock.Advance(TimeSpan.FromSeconds(30));

            await harness.RequestAsync();

            await harness.ExpectAsync(ApiErrorCode.RegistrationTokenInvalid,
                async () => await harness.RegisterAsync(continuation));
        }

        [Fact]
        public async Task RequestOtpAsync_PersistsOnlySaltedHash()
        {
            await using TestHarness harness = await TestHarness.CreateAsync();
            OtpChallengeResponse issued = await harness.RequestAsync();
            await using DevelopmentAuthDbContext database = harness.AuthDatabase();

            OtpChallenge challenge = await database.Challenges.AsNoTracking()
                .SingleAsync(row => row.Id == issued.ChallengeId);

            Assert.NotEqual("654321", challenge.CodeHash);
            Assert.Equal(64, challenge.CodeHash.Length);
            Assert.Equal(32, challenge.CodeSalt.Length);
        }

        private sealed class TestHarness : IAsyncDisposable
        {
            private readonly ServiceProvider _provider;
            private readonly IServiceScope _scope;
            private readonly IHttpContextAccessor _accessor;
            private readonly string _connection;
            private readonly IPAddress _ipAddress = new IPAddress(RandomNumberGenerator.GetBytes(16));
            private readonly HashSet<string> _browsers = new HashSet<string>();
            private DefaultHttpContext _context;
            public string OriginalBrowser { get; } = "browser-" + Guid.NewGuid().ToString("N");
            public string Phone { get; }
            public string OtherPhone { get; }
            public string ThirdPhone { get; }
            public TestClock Clock { get; }
            public DateTimeOffset StartedAt { get; }
            public IAuthFlowService Flow { get; }
            public IMemberSessionService Sessions { get; }
            public DefaultHttpContext Context
            {
                get { return _context; }
                set
                {
                    _context = value;
                    _accessor.HttpContext = value;
                }
            }

            private TestHarness(ServiceProvider provider, IServiceScope scope,
                string phone, string connection, TestClock clock)
            {
                _provider = provider;
                _scope = scope;
                Phone = phone;
                OtherPhone = "+669" + phone[4..];
                ThirdPhone = "+666" + phone[4..];
                _connection = connection;
                Clock = clock;
                StartedAt = clock.GetUtcNow();
                _accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
                Flow = scope.ServiceProvider.GetRequiredService<IAuthFlowService>();
                Sessions = scope.ServiceProvider.GetRequiredService<IMemberSessionService>();
                _context = NewContext();
            }

            public static async Task<TestHarness> CreateAsync()
            {
                string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Sure")
                    ?? throw new InvalidOperationException("Set ConnectionStrings__Sure for PostgreSQL integration tests.");
                string phone = "+668" + Random.Shared.Next(10000000, 99999999).ToString();
                IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Sure"] = connection,
                        ["Sure:DevelopmentAuth:Enabled"] = "true",
                        ["Sure:DevelopmentAuth:OtpCode"] = "654321",
                        ["Sure:DevelopmentAuth:TestAccounts:0"] = phone,
                        ["Sure:DevelopmentAuth:TestAccounts:1"] = "+669" + phone[4..],
                        ["Sure:DevelopmentAuth:TestAccounts:2"] = "+666" + phone[4..],
                        ["Sure:Policies:Terms:Version"] = "dev-v1",
                        ["Sure:Policies:Privacy:Version"] = "dev-v1"
                    }).Build();
                TestClock clock = new TestClock(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero));
                ServiceCollection services = new ServiceCollection();
                services.AddLogging();
                services.AddSingleton<TimeProvider>(clock);
                services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                    .AddCookie(options =>
                    {
                        options.Cookie.Name = "__Host-Sure";
                        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    });
                services.AddDbContext<SureDbContext>(options =>
                {
                    options.UseNpgsql(connection);
                });
                services.AddScoped<DashboardSnapshotReader>();
                services.AddScoped<IProductPhotoReader, UnavailableProductPhotoReader>();
                services.AddScoped<SellerReadinessEvaluator>();
                services.AddScoped<IMemberReadService, MemberReadService>();
                services.AddDevelopmentAuth(config, new TestEnvironment());
                ServiceProvider provider = services.BuildServiceProvider();
                IServiceScope scope = provider.CreateScope();
                DevelopmentAuthDbContext database = scope.ServiceProvider
                    .GetRequiredService<DevelopmentAuthDbContext>();
                await database.Database.MigrateAsync();
                return new TestHarness(provider, scope, phone, connection, clock);
            }

            public DefaultHttpContext NewContext(string? cookie = null)
            {
                DefaultHttpContext context = new DefaultHttpContext();
                context.RequestServices = _scope.ServiceProvider;
                context.Request.Scheme = "https";
                context.Connection.RemoteIpAddress = _ipAddress;
                context.Request.Headers.Cookie = cookie == null
                    ? "Sure.Antiforgery=" + OriginalBrowser
                    : cookie + "; Sure.Antiforgery=" + OriginalBrowser;
                return context;
            }

            public void Browser(string browser)
            {
                _browsers.Add(browser);
                Context.Request.Headers.Cookie = "Sure.Antiforgery=" + browser;
            }

            public SureDbContext BusinessDatabase()
            {
                return new SureDbContext(new DbContextOptionsBuilder<SureDbContext>()
                    .UseNpgsql(_connection).Options);
            }

            public DevelopmentAuthDbContext AuthDatabase()
            {
                return new DevelopmentAuthDbContext(
                    new DbContextOptionsBuilder<DevelopmentAuthDbContext>()
                        .UseNpgsql(_connection, database =>
                            database.MigrationsHistoryTable("__EFMigrationsHistory", "sure_dev"))
                        .Options);
            }

            public User CreateUser(Guid id)
            {
                return new User
                {
                    Id = id,
                    AuthSubject = "phone:" + Phone,
                    PhoneE164 = Phone,
                    PhoneVerifiedAt = StartedAt,
                    DisplayName = "Member",
                    AccountStatus = "active",
                    SellerStatus = "not_started",
                    TermsVersion = "dev-v1",
                    TermsAcceptedAt = StartedAt,
                    PrivacyNoticeVersion = "dev-v1",
                    PrivacyNoticeShownAt = StartedAt,
                    CreatedAt = StartedAt,
                    UpdatedAt = StartedAt
                };
            }

            public ClaimsPrincipal Unprotect(string cookie)
            {
                string payload = Uri.UnescapeDataString(cookie.Split('=', 2)[1]);
                CookieAuthenticationOptions options = _scope.ServiceProvider
                    .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                    .Get(CookieAuthenticationDefaults.AuthenticationScheme);
                AuthenticationTicket ticket = options.TicketDataFormat
                    .Unprotect(payload) ?? throw new InvalidOperationException("Invalid signed test cookie.");
                return ticket.Principal;
            }

            public Task<OtpChallengeResponse> RequestAsync()
            {
                return RequestForPhoneAsync(Phone);
            }

            public Task<OtpChallengeResponse> RequestForPhoneAsync(string phone)
            {
                _accessor.HttpContext = Context;
                return Flow.RequestOtpAsync(new OtpRequest
                {
                    PhoneNumber = phone,
                    PrivacyNoticeVersion = "dev-v1"
                }, CancellationToken.None);
            }

            public Task<AuthResultResponse> VerifyAsync(string id, string code)
            {
                _accessor.HttpContext = Context;
                return Flow.VerifyOtpAsync(new OtpVerificationRequest
                {
                    ChallengeId = id,
                    Otp = code
                }, CancellationToken.None);
            }

            public Task<RegistrationResult> RegisterAsync(string token, bool accept = true)
            {
                _accessor.HttpContext = Context;
                return Flow.RegisterAsync(new RegistrationRequest
                {
                    RegistrationToken = token,
                    DisplayName = "New member",
                    AcceptTerms = accept,
                    TermsVersion = "dev-v1",
                    PrivacyNoticeVersion = "dev-v1"
                }, CancellationToken.None);
            }

            public async Task ExpectAsync(ApiErrorCode code, Func<Task> action)
            {
                BusinessException exception = await Assert.ThrowsAsync<BusinessException>(action);
                Assert.Equal(code, exception.Code);
            }

            public async ValueTask DisposeAsync()
            {
                await using SureDbContext database = BusinessDatabase();
                Guid[] memberIds = await database.Users.AsNoTracking()
                    .Where(user => user.PhoneE164 == Phone)
                    .Select(user => user.Id).ToArrayAsync();
                await using DevelopmentAuthDbContext auth = AuthDatabase();
                await auth.Challenges.Where(challenge =>
                    challenge.PhoneE164 == Phone ||
                    challenge.PhoneE164 == OtherPhone ||
                    challenge.PhoneE164 == ThirdPhone)
                    .ExecuteDeleteAsync();
                await auth.Sessions.Where(session => memberIds.Contains(session.MemberId))
                    .ExecuteDeleteAsync();
                string browser = Digest("browser:" + OriginalBrowser);
                List<string> keys = new List<string>
                {
                    Digest("request-phone:" + Phone),
                    Digest("request-phone:" + OtherPhone),
                    Digest("request-phone:" + ThirdPhone),
                    Digest("request-browser:" + browser),
                    Digest("request-ip:" + Digest("ip:" + _ipAddress.MapToIPv6()))
                };
                foreach (string rotated in _browsers)
                {
                    keys.Add(Digest("request-browser:" + Digest("browser:" + rotated)));
                }
                await auth.RateStates.Where(state => keys.Contains(state.KeyHash))
                    .ExecuteDeleteAsync();
                await database.Users.Where(user => user.PhoneE164 == Phone).ExecuteDeleteAsync();
                _scope.Dispose();
                await _provider.DisposeAsync();
            }

            private static string Digest(string value)
            {
                return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
            }
        }

        private sealed class TestClock : TimeProvider
        {
            private DateTimeOffset _now;
            public TestClock(DateTimeOffset now)
            {
                _now = now;
            }
            public override DateTimeOffset GetUtcNow()
            {
                return _now;
            }
            public void Advance(TimeSpan by)
            {
                _now += by;
            }
        }

        private sealed class TestEnvironment : IHostEnvironment
        {
            public string EnvironmentName { get; set; } = "Testing";
            public string ApplicationName { get; set; } = "Sure.Api.Tests";
            public string ContentRootPath { get; set; } = "";
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }
    }
}
