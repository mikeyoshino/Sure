using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Sure.Api.Tests.Integration
{
    public sealed class GameCatalogTests
    {
        private const string Route = "/api/v1/games";

        [Fact]
        public async Task Catalog_RequiresMemberAndCsrf()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = CreateClient(factory);
            using HttpResponseMessage list = await client.GetAsync(Route);
            await AssertFailureAsync(list, HttpStatusCode.Unauthorized, 1010);
            using HttpResponseMessage add = await client.PostAsJsonAsync(Route, new { name = "game" });
            await AssertFailureAsync(add, HttpStatusCode.Forbidden, 9008);
        }

        [PostgreSqlFact]
        public async Task Catalog_ConcurrentUnicodeVariantsReturnOneIdAndAreVisibleAcrossSessions()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            string prefix = $"T{Guid.NewGuid():N}";
            using HttpClient first = await CreateMemberClientAsync(factory);
            using HttpClient second = await CreateMemberClientAsync(factory);
            await using NpgsqlConnection connection = await OpenConnectionAsync();
            await using NpgsqlTransaction barrier = await connection.BeginTransactionAsync();
            await using NpgsqlCommand gate = new NpgsqlCommand("LOCK TABLE games IN SHARE MODE", connection, barrier);
            await gate.ExecuteNonQueryAsync();

            Task<HttpResponseMessage> firstPost = first.PostAsJsonAsync(Route,
                new { name = $" {prefix}\u3000Ｓtraße\u2003Ος  \u0130 e\u0301 \U00010400 " });
            Task<HttpResponseMessage> secondPost = second.PostAsJsonAsync(Route,
                new { name = $"{prefix} STRASSE ΟΣ i\u0307 É \U00010428" });
            await using NpgsqlCommand waiting = new NpgsqlCommand(
                """
                SELECT count(*) FROM pg_locks
                WHERE relation = 'games'::regclass AND mode = 'RowExclusiveLock' AND NOT granted
                """, connection, barrier);
            using CancellationTokenSource deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while ((long)(await waiting.ExecuteScalarAsync(deadline.Token))! < 2)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), deadline.Token);
            }

            await barrier.CommitAsync();
            await Task.WhenAll(firstPost, secondPost);
            using HttpResponseMessage one = await firstPost;
            using HttpResponseMessage two = await secondPost;
            Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Created },
                new[] { one.StatusCode, two.StatusCode }.Order().ToArray());
            JsonElement game = await ReadDataAsync(one);
            Assert.Equal(game.GetRawText(), (await ReadDataAsync(two)).GetRawText());
            Assert.Equal(new[] { "id", "name" }, game.EnumerateObject().Select(property => property.Name));
            Assert.DoesNotContain('\u3000', game.GetProperty("name").GetString()!);
            Assert.DoesNotContain('\u2003', game.GetProperty("name").GetString()!);

            using HttpResponseMessage listed = await second.GetAsync(Route + "?q=" +
                Uri.EscapeDataString(prefix + " STRASSE ΟΣ i\u0307 é \U00010428"));
            AssertNoStore(listed);
            JsonElement found = Assert.Single((await ReadDataAsync(listed)).GetProperty("items").EnumerateArray());
            Assert.Equal(game.GetProperty("id").GetGuid(), found.GetProperty("id").GetGuid());
        }

        [PostgreSqlFact]
        public async Task Catalog_RejectsInvalidInputAndBlockedNamesAndBindsCursor()
        {
            await using WebApplicationFactory<Program> factory = CreateFactory();
            using HttpClient client = await CreateMemberClientAsync(factory);
            foreach (string name in new[] { " \u0001 ", "\u200D", "＜b＞game＜/b＞", "https://example.test", "some www.example.test", new string('a', 101) })
            {
                using HttpResponseMessage invalid = await client.PostAsJsonAsync(Route, new { name });
                await AssertFailureAsync(invalid, HttpStatusCode.UnprocessableEntity, 3101);
            }

            foreach (string json in new[] { "{}", """{"name": null}""", """{"name":12}""", """{"name":"game","normalizedName":"game"}""" })
            {
                using StringContent body = new StringContent(json, Encoding.UTF8, "application/json");
                using HttpResponseMessage invalid = await client.PostAsync(Route, body);
                await AssertFailureAsync(invalid, HttpStatusCode.BadRequest, 9001);
            }

            foreach (string query in new[] { "?limit=0", "?limit=31", "?limit=bad", "?cursor=", "?cursor=bogus", "?q=" + new string('a', 101) })
            {
                using HttpResponseMessage invalid = await client.GetAsync(Route + query);
                await AssertFailureAsync(invalid, HttpStatusCode.BadRequest, 9001);
            }

            string prefix = $"T{Guid.NewGuid():N}";
            string maxLengthName = prefix + string.Concat(Enumerable.Repeat("\U0001F3AE", 100 - prefix.Length));
            using HttpResponseMessage maxLength = await client.PostAsJsonAsync(Route, new { name = maxLengthName });
            Assert.Equal(HttpStatusCode.Created, maxLength.StatusCode);
            using HttpResponseMessage overLength = await client.PostAsJsonAsync(Route, new { name = maxLengthName + "\U0001F3AE" });
            await AssertFailureAsync(overLength, HttpStatusCode.UnprocessableEntity, 3101);

            prefix += " query";
            using HttpResponseMessage zulu = await client.PostAsJsonAsync(Route, new { name = prefix + " Zulu" });
            using HttpResponseMessage alpha = await client.PostAsJsonAsync(Route, new { name = prefix + " A%_ & \"B\"" });
            using HttpResponseMessage blocked = await client.PostAsJsonAsync(Route, new { name = prefix + " Blocked" });
            Assert.Equal(HttpStatusCode.Created, alpha.StatusCode);
            Assert.Equal(HttpStatusCode.Created, zulu.StatusCode);
            Guid blockedId = (await ReadDataAsync(blocked)).GetProperty("id").GetGuid();
            await using NpgsqlConnection connection = await OpenConnectionAsync();
            await using NpgsqlCommand block = new NpgsqlCommand("UPDATE games SET status='blocked' WHERE id=$1", connection);
            block.Parameters.AddWithValue(blockedId);
            Assert.Equal(1, await block.ExecuteNonQueryAsync());
            using HttpResponseMessage repost = await client.PostAsJsonAsync(Route, new { name = prefix + " BLOCKED" });
            await AssertFailureAsync(repost, HttpStatusCode.Conflict, 3102);

            string encodedQuery = Uri.EscapeDataString(prefix);
            using HttpResponseMessage page = await client.GetAsync(Route + $"?q={encodedQuery}&limit=1");
            JsonElement data = await ReadDataAsync(page);
            JsonElement item = Assert.Single(data.GetProperty("items").EnumerateArray());
            Assert.Equal(prefix + " A%_ & \"B\"", item.GetProperty("name").GetString());
            string cursor = Uri.EscapeDataString(data.GetProperty("nextCursor").GetString()!);
            using HttpResponseMessage page2 = await client.GetAsync(Route + $"?q={Uri.EscapeDataString(prefix.ToUpperInvariant())}&cursor={cursor}");
            JsonElement next = await ReadDataAsync(page2);
            Assert.Equal(prefix + " Zulu", Assert.Single(next.GetProperty("items").EnumerateArray())
                .GetProperty("name").GetString());
            Assert.Equal(JsonValueKind.Null, next.GetProperty("nextCursor").ValueKind);
            using HttpResponseMessage mismatch = await client.GetAsync(Route + "?q=other&cursor=" + cursor);
            await AssertFailureAsync(mismatch, HttpStatusCode.BadRequest, 9001);
            using HttpResponseMessage literal = await client.GetAsync(Route + $"?q={encodedQuery}%20a%25_");
            Assert.Single((await ReadDataAsync(literal)).GetProperty("items").EnumerateArray());
            using HttpResponseMessage empty = await client.GetAsync(Route + $"?q={encodedQuery}%20%25_");
            Assert.Empty((await ReadDataAsync(empty)).GetProperty("items").EnumerateArray());
        }

        [PostgreSqlFact]
        public async Task Catalog_OnlyCommittedCreationsConsumeMemberQuotaAcrossInstances()
        {
            Dictionary<string, string?> settings = new() { ["Sure:Games:CreationsPerMemberPerHour"] = "1" };
            await using WebApplicationFactory<Program> factory = CreateFactory(settings);
            await using WebApplicationFactory<Program> other = CreateFactory(settings);
            Guid member = await SeedMemberAsync();
            using HttpClient first = await CreateMemberClientAsync(factory, member);
            using HttpClient second = await CreateMemberClientAsync(other, member);
            string name = Guid.NewGuid().ToString();
            Task<HttpResponseMessage> firstPost = first.PostAsJsonAsync(Route, new { name });
            Task<HttpResponseMessage> secondPost = second.PostAsJsonAsync(Route, new { name = name + " other" });
            await Task.WhenAll(firstPost, secondPost);
            using HttpResponseMessage one = await firstPost;
            using HttpResponseMessage two = await secondPost;
            HttpResponseMessage denied = Assert.Single(new[] { one, two }, response => response.StatusCode == HttpStatusCode.TooManyRequests);
            await AssertFailureAsync(denied, HttpStatusCode.TooManyRequests, 9007);
            Assert.NotNull(denied.Headers.RetryAfter?.Delta);
            HttpResponseMessage winner = Assert.Single(new[] { one, two }, response => response.StatusCode == HttpStatusCode.Created);
            string existingName = (await ReadDataAsync(winner)).GetProperty("name").GetString()!;
            using HttpResponseMessage duplicate = await second.PostAsJsonAsync(Route, new { name = existingName });
            Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        }

        [PostgreSqlFact]
        public async Task Catalog_InfrastructureLimitsBothMemberAndIpRequests()
        {
            await using WebApplicationFactory<Program> memberFactory = CreateFactory(new()
            {
                ["Sure:Games:RequestsPerMinutePerMember"] = "1"
            });
            using HttpClient member = await CreateMemberClientAsync(memberFactory);
            using HttpResponseMessage first = await member.GetAsync(Route);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            using HttpResponseMessage memberLimited = await member.GetAsync(Route);
            await AssertFailureAsync(memberLimited, HttpStatusCode.TooManyRequests, 9007);
            Assert.NotNull(memberLimited.Headers.RetryAfter?.Delta);

            await using WebApplicationFactory<Program> ipFactory = CreateFactory(new()
            {
                ["Sure:Games:RequestsPerMinutePerIp"] = "1"
            });
            using HttpClient one = await CreateMemberClientAsync(ipFactory);
            using HttpClient two = await CreateMemberClientAsync(ipFactory);
            using HttpResponseMessage allowed = await one.GetAsync(Route);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            using HttpResponseMessage ipLimited = await two.GetAsync(Route);
            await AssertFailureAsync(ipLimited, HttpStatusCode.TooManyRequests, 9007);
            Assert.NotNull(ipLimited.Headers.RetryAfter?.Delta);
        }

        private static WebApplicationFactory<Program> CreateFactory(Dictionary<string, string?>? overrides = null)
        {
            return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Test");
                builder.ConfigureAppConfiguration((context, configuration) =>
                {
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Sure:Policies:Terms:Version"] = "v1",
                        ["Sure:Policies:Terms:Url"] = "https://example.test/terms",
                        ["Sure:Policies:Privacy:Version"] = "v1",
                        ["Sure:Policies:Privacy:Url"] = "https://example.test/privacy",
                        ["Sure:Policies:DealTerms:Version"] = "v1",
                        ["Sure:Policies:DealTerms:Url"] = "https://example.test/deals"
                    });
                    if (overrides != null)
                    {
                        configuration.AddInMemoryCollection(overrides);
                    }
                });
                builder.ConfigureTestServices(services =>
                {
                    services.AddAuthentication("TestMember")
                        .AddScheme<AuthenticationSchemeOptions, CatalogTestAuthentication>("TestMember", options => { });
                });
            });
        }

        private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
        {
            return factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
        }

        private static async Task<HttpClient> CreateMemberClientAsync(WebApplicationFactory<Program> factory, Guid? id = null)
        {
            HttpClient client = CreateClient(factory);
            client.DefaultRequestHeaders.Add("X-Test-Member", (id ?? await SeedMemberAsync()).ToString());
            using HttpResponseMessage response = await client.GetAsync("/api/v1/bootstrap");
            JsonElement data = await ReadDataAsync(response);
            client.DefaultRequestHeaders.Add("X-CSRF-Token", data.GetProperty("csrfToken").GetString());
            return client;
        }

        private static async Task<Guid> SeedMemberAsync()
        {
            await using NpgsqlConnection connection = await OpenConnectionAsync();
            Guid id = Guid.NewGuid();
            await using NpgsqlCommand command = new NpgsqlCommand(
                """
                INSERT INTO users (id, auth_subject, phone_e164, phone_verified_at, display_name,
                    account_status, seller_status, terms_version, terms_accepted_at, privacy_notice_version,
                    privacy_notice_shown_at, created_at, updated_at)
                VALUES ($1, $2, $3, now(), 'Catalog test', 'active', 'not_started', 'v1', now(), 'v1', now(), now(), now())
                """, connection);
            command.Parameters.AddWithValue(id);
            command.Parameters.AddWithValue(id.ToString());
            command.Parameters.AddWithValue($"+66{Random.Shared.NextInt64(1000000000, 10000000000)}");
            await command.ExecuteNonQueryAsync();
            return id;
        }

        private static async Task<NpgsqlConnection> OpenConnectionAsync()
        {
            NpgsqlConnection connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("ConnectionStrings__Sure"));
            await connection.OpenAsync();
            return connection;
        }

        private static async Task<JsonElement> ReadDataAsync(HttpResponseMessage response)
        {
            response.EnsureSuccessStatusCode();
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(document.RootElement.GetProperty("success").GetBoolean());
            return document.RootElement.GetProperty("data").Clone();
        }

        private static async Task AssertFailureAsync(HttpResponseMessage response, HttpStatusCode status, int code)
        {
            Assert.Equal(status, response.StatusCode);
            AssertNoStore(response);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(code, document.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(2, document.RootElement.EnumerateObject().Count());
        }

        private static void AssertNoStore(HttpResponseMessage response)
        {
            Assert.True(response.Headers.CacheControl?.NoStore);
        }

        private sealed class CatalogTestAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
        {
            public CatalogTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
                ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder)
            {
            }

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                if (!Guid.TryParse(Request.Headers["X-Test-Member"], out Guid memberId))
                {
                    return Task.FromResult(AuthenticateResult.NoResult());
                }

                ClaimsIdentity identity = new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, memberId.ToString())], Scheme.Name);
                return Task.FromResult(AuthenticateResult.Success(
                    new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
            }
        }
    }
}
