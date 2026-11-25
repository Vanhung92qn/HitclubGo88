using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// getOTPCode, activePhone and deactivePhone on the real API (docs/THIET-KE-XAC-MINH-SDT.md §2, §3; HOP-DONG-TAI-KHOAN-SANH.md §4), over
/// real PostgreSQL and <see cref="FakeTelegram"/>: the JSON byte for byte as KichHoatSDTPopup.ts / ProfilesPopup.ts read it; closed unless
/// the bot is on, checked and openable here; the unlink code sent by the API and "sent" said only when Telegram took it; and no token in
/// any log line of the API.
/// </summary>
public sealed partial class PhoneEndpointContractTests(PostgresFixture fixture)
{
    private const string Token = "123456789:AAEtokentokentokentokentokentoken-_x";
    private const string Secret = "AAEtokentokentokentokentokentoken-_x";
    private const long BotId = 123456789;
    private const string BotName = "lienhe_test_bot";
    private const long Owner = 5_550_001;
    private const string Number = "84912345678";

    private static readonly string Key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_no_bot_every_command_is_closed_and_other_otp_types_are_not_served()
    {
        await using var w = await World.CreateAsync(fixture, open: false);
        var access = await w.SignUpAsync("phoneapi01");

        Assert.Equal(Refused(PhoneMessages.Closed), await w.GetAsync("getOTPCode&type=1&phone=0912345678", access));
        Assert.Equal(Refused(PhoneMessages.Closed), await w.GetAsync("getOTPCode&type=2", access));
        Assert.Equal(Refused(PhoneMessages.Closed), await w.GetAsync("activePhone&otp=123456", access));
        Assert.Equal(Refused(PhoneMessages.Closed), await w.GetAsync("deactivePhone&otp=123456", access));
        Assert.Equal(Refused(IdentityMessages.Unsupported), await w.GetAsync("getOTPCode&type=6&username=phoneapi01", access));
        Assert.Equal(Refused(IdentityMessages.Unsupported), await w.GetAsync("getOTPCode&type=3", access));
    }

    [Theory]
    [InlineData(false, true)] // on, a token, but the worker has not checked it yet: "đang kiểm"
    [InlineData(true, false)] // on and checked, but the token does not open with this host's key
    public async Task A_bot_not_checked_or_a_token_the_key_cannot_open_is_closed(bool checkedToken, bool sameKey)
    {
        await using var w = await World.CreateAsync(fixture, open: false);
        await w.SetBotAsync(checkedToken, sameKey ? Key : Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        var access = await w.SignUpAsync("phoneapi02");

        Assert.Equal(Refused(PhoneMessages.Closed), await w.GetAsync("getOTPCode&type=1&phone=0912345678", access));
    }

    [Fact]
    public async Task An_account_links_and_unlinks_its_number_with_the_answers_the_popups_read()
    {
        await using var w = await World.CreateAsync(fixture);
        var access = await w.SignUpAsync("phoneapi03");

        // KichHoatSDTPopup.ts:75-81: status 0 opens the OTP popup with data.message; data.telegramStart is the request's start code
        // (client patch #64), kept only as its hash.
        var start = StartIn(await w.GetAsync("getOTPCode&type=1&phone=0912345678", access));
        Assert.Equal(
            Convert.ToHexString(PhoneStarts.HashOf(start)!),
            await w.Db.ScalarAsync<string>("SELECT upper(encode(start_hash, 'hex')) FROM identity.phone_request"));

        // The bot gives the number's owner a code (the worker's part); the player types it.
        var code = await w.IssueLinkCodeAsync(Number);
        Assert.Equal(Refused(PhoneMessages.WrongCode), await w.GetAsync($"activePhone&otp={(code == "000000" ? "000001" : "000000")}", access));
        Assert.Equal(
            "{\"status\":0,\"data\":{\"message\":" + JsonSerializer.Serialize(PhoneMessages.Linked) + ",\"phone\":\"*****45678\"}}",
            await w.GetAsync($"activePhone&otp={code}", access));

        // Owner's Q1 = A.
        Assert.Equal(Refused(PhoneMessages.AlreadyLinked), await w.GetAsync("getOTPCode&type=1&phone=0387654321", access));

        // ProfilesPopup.ts:409-418: the unlink code goes to the linked chat, and status 0 only once Telegram took it.
        Assert.Equal(Answer(PhoneMessages.UnlinkSent), await w.GetAsync("getOTPCode&type=2", access));
        var sent = Assert.Single(w.Fake.Messages);
        Assert.Equal((Owner, false), (sent.ChatId, sent.ShareButton));
        var unlink = UnlinkCodeIn(sent.Text);
        Assert.Equal(Refused(PhoneMessages.UnlinkWrongCode), await w.GetAsync($"deactivePhone&otp={(unlink == "000000" ? "000001" : "000000")}", access));
        Assert.Equal(Answer(PhoneMessages.Unlinked), await w.GetAsync($"deactivePhone&otp={unlink}", access));
        Assert.Equal(Refused(PhoneMessages.NotLinked), await w.GetAsync("getOTPCode&type=2", access));
    }

    [Theory]
    [InlineData("+84912345678")] // the client does not encode the query: the '+' arrives as a space
    [InlineData("84912345678")]
    [InlineData("091.234.5678")]
    public async Task The_number_is_read_as_the_client_sends_it(string typed)
    {
        await using var w = await World.CreateAsync(fixture);
        var access = await w.SignUpAsync("phoneapi04");

        StartIn(await w.GetAsync($"getOTPCode&type=1&phone={typed}", access));
        Assert.Equal(Number, await w.Db.ScalarAsync<string>("SELECT phone FROM identity.phone_request"));
    }

    [Theory]
    [InlineData("getOTPCode&type=1&phone=0212345678")]
    [InlineData("getOTPCode&type=1&phone=")]
    [InlineData("getOTPCode&type=1")]
    [InlineData("getOTPCode&type=1&phone=0912345678&phone=0912345679")]
    public async Task A_number_that_is_not_a_vietnamese_mobile_is_refused(string query)
    {
        await using var w = await World.CreateAsync(fixture);
        var access = await w.SignUpAsync("phoneapi05");

        Assert.Equal(Refused(PhoneMessages.InvalidPhone), await w.GetAsync(query, access));
    }

    [Fact]
    public async Task An_unlink_code_telegram_did_not_take_is_never_said_to_be_sent()
    {
        await using var w = await World.CreateAsync(fixture);
        var access = await w.SignUpAsync("phoneapi06");
        await w.GetAsync("getOTPCode&type=1&phone=0912345678", access);
        await w.GetAsync($"activePhone&otp={await w.IssueLinkCodeAsync(Number)}", access);

        w.Fake.Fail("sendMessage", 403, "Forbidden: bot was blocked by the user");
        Assert.Equal(Refused(PhoneMessages.UnlinkBlocked(BotName)), await w.GetAsync("getOTPCode&type=2", access));
        w.Fake.Fail("sendMessage", 500, "Internal Server Error");
        Assert.Equal(Refused(PhoneMessages.UnlinkUnknown), await w.GetAsync("getOTPCode&type=2", access));
        w.Fake.Fail("sendMessage", 429, "Too Many Requests: retry after 3");
        Assert.Equal(Refused(PhoneMessages.UnlinkNotSent), await w.GetAsync("getOTPCode&type=2", access));

        // None of them is live: a code the player may never have seen does not unlink.
        Assert.Equal(3L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_code WHERE purpose = 2 AND state = 4"));
        Assert.Equal(Refused(PhoneMessages.TooManyCodes), await w.GetAsync("getOTPCode&type=2", access));
    }

    [Fact]
    public async Task A_sixth_code_request_within_ten_minutes_is_refused_before_anything_else()
    {
        await using var w = await World.CreateAsync(fixture);
        var access = await w.SignUpAsync("phoneapi07");

        for (var i = 0; i < 5; i++)
        {
            StartIn(await w.GetAsync("getOTPCode&type=1&phone=0912345678", access));
        }

        Assert.Equal(Refused(IdentityMessages.TooManyRequests), await w.GetAsync("getOTPCode&type=1&phone=0912345678", access));
    }

    [Fact]
    public async Task A_bad_access_token_is_500_before_anything_runs()
    {
        await using var w = await World.CreateAsync(fixture);

        var answer = await w.GetAsync("getOTPCode&type=1&phone=0912345678", "at_not-a-real-token");

        Assert.Equal(500, JsonDocument.Parse(answer).RootElement.GetProperty("status").GetInt32());
        Assert.Equal(0L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM identity.phone_request"));
    }

    [Fact]
    public async Task No_line_the_api_logs_holds_the_bot_token_nor_a_code()
    {
        var logs = new CapturedLogs();
        await using var w = await World.CreateAsync(fixture, logs: logs);
        var access = await w.SignUpAsync("phoneapi08");
        var start = StartIn(await w.GetAsync("getOTPCode&type=1&phone=0912345678", access));
        var code = await w.IssueLinkCodeAsync(Number);
        await w.GetAsync($"activePhone&otp={code}", access);
        await w.GetAsync("getOTPCode&type=2", access);
        var unlink = UnlinkCodeIn(w.Fake.Messages[^1].Text);
        w.Fake.Fail("sendMessage", 403, "Forbidden: bot was blocked by the user");
        await w.GetAsync("getOTPCode&type=2", access);
        w.Fake.Fail("sendMessage", 502, "<html>Bad Gateway</html>");
        await w.GetAsync("getOTPCode&type=2", access);

        Assert.Contains(logs.Messages, m => m.Contains("sendMessage", StringComparison.Ordinal)); // the logs were seen
        Assert.DoesNotContain(logs.Messages, m => m.Contains(Secret, StringComparison.Ordinal) || m.Contains("bot123456789", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(code, StringComparison.Ordinal) || m.Contains(unlink, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(start, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains("0912345678", StringComparison.Ordinal) || m.Contains(Number, StringComparison.Ordinal));
    }

    /// <summary>
    /// get-bid's <c>telegramBot</c> (client patch #63, BEConfigLoaderView.ts:406-410): the bot's username while phone verification is open,
    /// "" while it is closed (here: on, but not checked yet) — and every other byte of get-bid the same either way.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Get_bid_names_the_bot_only_while_phone_verification_is_open(bool open)
    {
        await using var w = await World.CreateAsync(fixture, open);
        if (!open)
        {
            await w.SetBotAsync(checkedToken: false, Key);
        }

        var closed = System.Text.Encoding.UTF8.GetString(
            new Platform.Api.ClientConfig.BootReplies(Platform.Infrastructure.Hosting.PublicOrigin.Parse("https://lab.example")).GetBid.Body.Span);
        Assert.EndsWith(",\"telegramBot\":\"\"}}}", closed, StringComparison.Ordinal);

        Assert.Equal(open ? closed.Replace(",\"telegramBot\":\"\"}", ",\"telegramBot\":\"" + BotName + "\"}", StringComparison.Ordinal) : closed, await w.GetBidAsync());
        Assert.Empty(w.Fake.Calls); // get-bid never asks Telegram: the name is the one the worker's getMe recorded
    }

    /// <summary>
    /// A gate that throws an error no retry heals (here 42501: a migration dropped the API's privilege on identity.telegram_bot) closes the
    /// FEATURE, not the boot: get-bid is still 200 and byte for byte the closed one, every time; one warning line a minute, with the error's
    /// type and SQLSTATE and nothing it carries.
    /// </summary>
    [Fact]
    public async Task A_gate_that_cannot_read_leaves_get_bid_whole_and_closed_with_one_warning()
    {
        var logs = new CapturedLogs();
        await using var w = await World.CreateAsync(fixture, logs: logs);
        await w.Db.ScalarAsync<object?>("REVOKE ALL ON identity.telegram_bot FROM " + await w.AppRoleAsync());

        var closed = System.Text.Encoding.UTF8.GetString(
            new Platform.Api.ClientConfig.BootReplies(Platform.Infrastructure.Hosting.PublicOrigin.Parse("https://lab.example")).GetBid.Body.Span);
        Assert.Equal(closed, await w.GetBidAsync());
        Assert.Equal(closed, await w.GetBidAsync());

        var warned = logs.Messages.Where(m => m.Contains("could not read the players' Telegram bot", StringComparison.Ordinal)).ToList();
        var line = Assert.Single(warned);
        Assert.Contains("(PostgresException, SQLSTATE 42501)", line, StringComparison.Ordinal);
        Assert.DoesNotContain("permission", line, StringComparison.OrdinalIgnoreCase); // not the error's own words
        Assert.DoesNotContain("telegram_bot", line, StringComparison.Ordinal);
    }

    private static string Answer(string message) => "{\"status\":0,\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    private static string Refused(string message) => "{\"status\":1,\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    /// <summary>getOTPCode type 1's status 0, byte for byte: data.message, then data.telegramStart (32 base64url characters); the start code.</summary>
    private static string StartIn(string answer)
    {
        var prefix = "{\"status\":0,\"data\":{\"message\":" + JsonSerializer.Serialize(PhoneMessages.Requested(BotName)) + ",\"telegramStart\":\"";
        Assert.StartsWith(prefix, answer, StringComparison.Ordinal);
        Assert.EndsWith("\"}}", answer, StringComparison.Ordinal);
        var start = answer[prefix.Length..^3];
        Assert.Matches("^[A-Za-z0-9_-]{32}$", start);
        Assert.NotNull(PhoneStarts.HashOf(start));
        return start;
    }

    private static string UnlinkCodeIn(string text) =>
        UnlinkPattern().Match(text) is { Success: true } m ? m.Groups[1].Value : throw new InvalidOperationException(text);

    [GeneratedRegex(@"MÃ HỦY SỐ ĐIỆN THOẠI[\s\S]*<code>([0-9]{6})</code>")]
    private static partial Regex UnlinkPattern();

    /// <summary>A database, a fake Bot API, and the real API pointed at both, with the bot key.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly ApiOverDatabase _api;
        private readonly HttpClient _client;
        private long _update = 1;

        private World(TestDatabase db, FakeTelegram fake, CapturedLogs? logs)
        {
            Db = db;
            Fake = fake;
            _api = new ApiOverDatabase(db, logs, new Dictionary<string, string?>
            {
                [TelegramOptions.ApiBaseConfigKey] = fake.Base.ToString(),
                [TelegramOptions.BotKeyConfigKey] = Key,
            });
            _client = _api.CreateClient();
            fake.Bot(Token, BotId, BotName);
        }

        public TestDatabase Db { get; }

        public FakeTelegram Fake { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture, bool open = true, CapturedLogs? logs = null)
        {
            var world = new World(await fixture.CreateDatabaseAsync(), await FakeTelegram.StartAsync(), logs);
            if (open)
            {
                await world.SetBotAsync(checkedToken: true, Key);
            }

            return world;
        }

        /// <summary>The bot as the admin's page and the worker leave it: the token sealed under <paramref name="key"/>, on, and maybe checked.</summary>
        public async Task SetBotAsync(bool checkedToken, string key)
        {
            var sealer = new TelegramTokenSealer(TelegramOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [TelegramOptions.BotKeyConfigKey] = key })
                .Build()));
            await using var admin = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(Db.AppConnectionString));
            await using (var set = admin.CreateCommand("SELECT identity.admin_set_telegram_bot_token(7, $1)"))
            {
                set.Parameters.Add(new NpgsqlParameter { Value = sealer.Seal(Token) });
                await set.ExecuteScalarAsync(Ct);
            }

            await using (var on = admin.CreateCommand("SELECT identity.admin_set_telegram_bot_enabled(7, true)"))
            {
                await on.ExecuteNonQueryAsync(Ct);
            }

            if (checkedToken)
            {
                var version = await Db.ScalarAsync<int>("SELECT version FROM identity.telegram_bot");
                Assert.True(await new TelegramBotStore(Db.App, TimeProvider.System).RecordCheckAsync(version, BotId, BotName, null, Ct));
            }
        }

        public async Task<string> SignUpAsync(string username)
        {
            using var response = await _client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
            using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
        }

        /// <summary>The bot's part: the number's owner shared it; the code it would send.</summary>
        public async Task<string> IssueLinkCodeAsync(string phone)
        {
            var issue = await new PhoneStore(Db.App, TimeProvider.System).IssueLinkCodeAsync(new PhoneShare(BotId, _update++, phone, Owner, Owner), Ct);
            Assert.Equal(LinkCodeFate.Issued, issue.Fate);
            return issue.Code!;
        }

        /// <summary>GET /gw/paygate/?command=… with the raw access token (GameHTTPNetwork.ts:154), the query not encoded (GHN:28).</summary>
        public async Task<string> GetAsync(string command, string accessToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/gw/paygate/?command=" + command, UriKind.Relative));
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
            using var response = await _client.SendAsync(request, Ct);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync(Ct);
        }

        /// <summary>The runtime role the API connects as.</summary>
        public async Task<string> AppRoleAsync()
        {
            await using var command = Db.App.CreateCommand("SELECT current_user");
            return (string)(await command.ExecuteScalarAsync(Ct))!;
        }

        /// <summary>get-bid as the client asks it before login (BEConfigLoaderView.ts:295).</summary>
        public async Task<string> GetBidAsync()
        {
            using var response = await _client.GetAsync(
                new Uri("/gw/acs?command=get-bid&distId=default&versionId=20&platformId=4&appId=web", UriKind.Relative), Ct);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync(Ct);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _api.DisposeAsync(); // disposes the database too
            await Fake.DisposeAsync();
        }
    }
}
