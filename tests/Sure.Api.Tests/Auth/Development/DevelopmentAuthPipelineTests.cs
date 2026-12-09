using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sure.Api;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth.Development;
using Sure.Api.Persistence;
using Sure.Api.Persistence.Development;

namespace Sure.Api.Tests.Auth.Development
{
    public sealed class DevelopmentAuthPipelineTests
    {
        [Fact]
        public async Task BrowserFlow_RegistrationCookieMeAndLogout_UsesCsrfAndRevokes()
        {
            await using IsolatedAuthDatabase testDatabase =
                await IsolatedAuthDatabase.CreateAsync();
            string connection = testDatabase.ConnectionString;
            string phone = "+668" + Random.Shared.Next(10000000, 99999999).ToString();
            Dictionary<string, string?> values = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Sure"] = connection,
                ["Sure:DevelopmentAuth:Enabled"] = "true",
                ["Sure:DevelopmentAuth:OtpCode"] = "654321",
                ["Sure:DevelopmentAuth:TestAccounts:0"] = phone,
                ["Sure:Policies:Terms:Version"] = "dev-v1",
                ["Sure:Policies:Terms:Url"] = "https://example.org/dev/terms",
                ["Sure:Policies:Privacy:Version"] = "dev-v1",
                ["Sure:Policies:Privacy:Url"] = "https://example.org/dev/privacy",
                ["Sure:Policies:DealTerms:Version"] = "dev-v1",
                ["Sure:Policies:DealTerms:Url"] = "https://example.org/dev/deal"
            };
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(values).Build();
            await using WebApplicationFactory<Program> factory =
                new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                    builder.ConfigureAppConfiguration((_, target) =>
                    {
                        target.AddInMemoryCollection(values);
                    });
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddTransient<IStartupFilter, RemoteAddressStartupFilter>();
                        services.AddDevelopmentAuth(configuration, new TestEnvironment());
                    });
                });
            using HttpClient client = factory.CreateClient(
                new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    HandleCookies = false
                });
            using HttpResponseMessage bootstrap = await client.GetAsync("/api/v1/bootstrap");
            Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
            string anonymousCsrf = await CsrfAsync(bootstrap);
            string anonymousCookie = Cookie(bootstrap, "Sure.Antiforgery");

            using HttpResponseMessage otp = await PostAsync(client, "/api/v1/auth/otp/requests",
                new { phoneNumber = phone, privacyNoticeVersion = "dev-v1" },
                anonymousCookie, anonymousCsrf);
            Assert.Equal(HttpStatusCode.OK, otp.StatusCode);
            string challenge = (await DataAsync(otp)).GetProperty("challengeId").GetString()!;

            using HttpResponseMessage verification = await PostAsync(
                client, "/api/v1/auth/otp/verifications",
                new { challengeId = challenge, otp = "654321" },
                anonymousCookie, anonymousCsrf);
            Assert.Equal(HttpStatusCode.OK, verification.StatusCode);
            string token = (await DataAsync(verification))
                .GetProperty("registrationToken").GetString()!;

            using HttpResponseMessage registration = await PostAsync(
                client, "/api/v1/auth/registration",
                new
                {
                    registrationToken = token,
                    displayName = "Development member",
                    acceptTerms = true,
                    termsVersion = "dev-v1",
                    privacyNoticeVersion = "dev-v1"
                }, anonymousCookie, anonymousCsrf);
            Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
            string signedCookie = Cookie(registration, "__Host-Sure");
            JsonElement registeredMember = await DataAsync(registration);
            Assert.Equal(new[] { "buyer", "seller" },
                registeredMember.GetProperty("availableModes").EnumerateArray()
                    .Select(mode => mode.GetString()));

            using HttpRequestMessage meRequest =
                new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            meRequest.Headers.Add("Cookie", signedCookie);
            using HttpResponseMessage me = await client.SendAsync(meRequest);
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            Assert.Equal(phone, (await DataAsync(me))
                .GetProperty("phoneE164").GetString());
            Assert.Equal(registeredMember.ToString(), (await DataAsync(me)).ToString());

            using HttpRequestMessage buyerDashboardRequest =
                new HttpRequestMessage(HttpMethod.Get, "/api/v1/me/dashboard?role=buyer");
            buyerDashboardRequest.Headers.Add("Cookie", signedCookie);
            using HttpResponseMessage buyerDashboard =
                await client.SendAsync(buyerDashboardRequest);
            Assert.Equal(HttpStatusCode.OK, buyerDashboard.StatusCode);
            JsonElement buyerData = await DataAsync(buyerDashboard);
            Assert.Equal("buyer", buyerData.GetProperty("role").GetString());
            Assert.Equal(0, buyerData.GetProperty("digitalReadyCount").GetInt32());

            using HttpRequestMessage refresh =
                new HttpRequestMessage(HttpMethod.Get, "/api/v1/bootstrap");
            refresh.Headers.Add("Cookie", signedCookie + "; " + anonymousCookie);
            using HttpResponseMessage memberBootstrap = await client.SendAsync(refresh);
            string memberCsrf = await CsrfAsync(memberBootstrap);
            string memberAntiforgeryCookie = CookieOrExisting(
                memberBootstrap, "Sure.Antiforgery", anonymousCookie);
            using HttpResponseMessage logout = await PostAsync(client,
                "/api/v1/auth/logout", new { },
                signedCookie + "; " + memberAntiforgeryCookie, memberCsrf);
            Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
            using HttpRequestMessage replay =
                new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            replay.Headers.Add("Cookie", signedCookie);
            using HttpResponseMessage denied = await client.SendAsync(replay);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Assert.Equal((int)ApiErrorCode.AuthenticationRequired,
                (await JsonDocument.ParseAsync(await denied.Content.ReadAsStreamAsync()))
                .RootElement.GetProperty("code").GetInt32());
        }

        private static async Task<HttpResponseMessage> PostAsync(
            HttpClient client, string path, object payload, string cookie, string csrf)
        {
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path);
            request.Headers.Add("Cookie", cookie);
            request.Headers.Add("X-CSRF-Token", csrf);
            request.Content = new StringContent(
                JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            return await client.SendAsync(request);
        }

        private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
        {
            using JsonDocument document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());
            return document.RootElement.GetProperty("data").Clone();
        }

        private static async Task<string> CsrfAsync(HttpResponseMessage response)
        {
            return (await DataAsync(response)).GetProperty("csrfToken").GetString()!;
        }

        private static string Cookie(HttpResponseMessage response, string name)
        {
            return response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';')[0])
                .Single(value => value.StartsWith(name + "=", StringComparison.Ordinal));
        }

        private static string CookieOrExisting(
            HttpResponseMessage response, string name, string existing)
        {
            if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies))
            {
                string? changed = cookies.Select(value => value.Split(';')[0])
                    .FirstOrDefault(value => value.StartsWith(name + "=", StringComparison.Ordinal));
                if (changed != null)
                {
                    return changed;
                }
            }
            return existing;
        }

        private sealed class TestEnvironment : IHostEnvironment
        {
            public string EnvironmentName { get; set; } = "Development";
            public string ApplicationName { get; set; } = "Sure.Api.Tests";
            public string ContentRootPath { get; set; } = "";
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }

        private sealed class RemoteAddressStartupFilter : IStartupFilter
        {
            private readonly IPAddress _address = new IPAddress(RandomNumberGenerator.GetBytes(16));

            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            {
                return app =>
                {
                    app.Use(async (context, continuation) =>
                    {
                        context.Connection.RemoteIpAddress = _address;
                        await continuation(context);
                    });
                    next(app);
                };
            }
        }

        private sealed class IsolatedAuthDatabase : IAsyncDisposable
        {
            private readonly string _adminConnection;
            private readonly string _name;
            public string ConnectionString { get; }

            private IsolatedAuthDatabase(
                string adminConnection, string name, string connectionString)
            {
                _adminConnection = adminConnection;
                _name = name;
                ConnectionString = connectionString;
            }

            public static async Task<IsolatedAuthDatabase> CreateAsync()
            {
                string adminConnection =
                    Environment.GetEnvironmentVariable("ConnectionStrings__Sure")
                    ?? throw new InvalidOperationException(
                        "Set ConnectionStrings__Sure for PostgreSQL integration tests.");
                string name = "sure_auth_" + Guid.NewGuid().ToString("N");
                NpgsqlConnectionStringBuilder connection = new NpgsqlConnectionStringBuilder(
                    adminConnection)
                {
                    Database = name,
                    Pooling = false
                };
                IsolatedAuthDatabase isolated =
                    new IsolatedAuthDatabase(adminConnection, name, connection.ConnectionString);
                await using (NpgsqlConnection admin = new NpgsqlConnection(adminConnection))
                {
                    await admin.OpenAsync();
                    await using NpgsqlCommand create =
                        new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
                    await create.ExecuteNonQueryAsync();
                }

                try
                {
                    await using SureDbContext database = new SureDbContext(
                        new DbContextOptionsBuilder<SureDbContext>()
                            .UseNpgsql(isolated.ConnectionString).Options);
                    await database.Database.MigrateAsync();
                    await using DevelopmentAuthDbContext auth = new DevelopmentAuthDbContext(
                        new DbContextOptionsBuilder<DevelopmentAuthDbContext>()
                            .UseNpgsql(isolated.ConnectionString,
                                options => options.MigrationsHistoryTable(
                                    "__EFMigrationsHistory", "sure_dev"))
                            .Options);
                    await auth.Database.MigrateAsync();
                    return isolated;
                }
                catch
                {
                    await isolated.DisposeAsync();
                    throw;
                }
            }

            public async ValueTask DisposeAsync()
            {
                await using NpgsqlConnection admin = new NpgsqlConnection(_adminConnection);
                await admin.OpenAsync();
                await using NpgsqlCommand drop =
                    new NpgsqlCommand($"DROP DATABASE \"{_name}\" WITH (FORCE)", admin);
                await drop.ExecuteNonQueryAsync();
            }
        }
    }
}
