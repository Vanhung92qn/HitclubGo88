using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.LoDe;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// Siêu Tốc MD5's REST (LoDeMd5Rest; docs/cong/go88/HOP-DONG-LO-DE.md §5, §8) and its sockets' narrator (§6.2) answered by the host's own
/// pipeline from draws on real PostgreSQL. The "không lộ" check (§7, CLAUDE.md §4): nothing a client can read tells the sheet or the
/// key of a draw before it is SETTLED — its md5 alone — and once it is settled every call tells it whole, the md5 the md5 of the origin.
/// Mutations: let the results, the search or the statistics read an open draw, or the board carry the open draw's sheet ⇒ red.
/// </summary>
public sealed class LoDeMd5RestTests(PostgresFixture fixture)
{
    private const short Game = 2303;

    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_streams_and_the_catalog_are_what_the_clients_pickers_read()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity());
        using var client = app.GetTestClient();

        Assert.Equal("""[{"id":1,"name":"1 phút"},{"id":3,"name":"3 phút"},{"id":5,"name":"5 phút"}]""", Readable(await GetAsync(client, "/lodestmd5/games")));

        var groups = JsonNode.Parse(await GetAsync(client, "/lodestmd5/categories"))!.AsArray();
        Assert.Equal(
            "1:1,2 2:3,4,5 3:6,7 4:8,9 5:10 6:11,12,13",
            string.Join(' ', groups.Select(group => $"{group!["id"]}:{string.Join(',', group["betTypes"]!.AsArray().Select(bet => bet!["id"]))}")));
        var lo2 = groups[0]!["betTypes"]![0]!;
        lo2["guide"] = "…";
        Assert.Equal(
            """{"id":1,"name":"Lô 2 Số","rate":98,"guide":"…","payNumber":27,"maxSelection":0,"minAmount":1000,"maxAmount":900000000}""",
            lo2.ToJsonString(Unescaped));
        var xien2 = groups[1]!["betTypes"]![0]!;
        var truot10 = groups[5]!["betTypes"]![2]!;
        Assert.Equal(("Xiên 2", 2, 17m), (xien2["name"]!.GetValue<string>(), xien2["maxSelection"]!.GetValue<int>(), xien2["rate"]!.GetValue<decimal>()));
        Assert.Equal(("Trượt Xiên 10", 10, 16m), (truot10["name"]!.GetValue<string>(), truot10["maxSelection"]!.GetValue<int>(), truot10["rate"]!.GetValue<decimal>()));
    }

    /// <summary>
    /// §8 Nuôi số: each draw ahead SCHEDULED and sold its own ticket — its own ledger transaction —, the answer an array in the order
    /// asked, each its draw's code; a buyer whose balance runs out is told so for that draw; a closed switch answers MAINTENANCE for
    /// every draw and sells nothing.
    /// </summary>
    [Fact]
    public async Task Nuoi_so_schedules_each_draw_ahead_and_sells_a_ticket_into_each()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(70_000, Ct);
        const string Ticket = """{"gameId":5,"betTypeId":1,"categoryId":1,"selectedNumbers":[{"number":"75","amount":1000}],"sessionsAheadList":[1,2,3]}""";

        var (status, body) = await PostAsync(client, identity.TokenOf(player), "/lodestmd5/user/pre-bets", Ticket);

        Assert.Equal(HttpStatusCode.OK, status);
        var answers = JsonNode.Parse(body)!.AsArray();
        Assert.Equal(3, answers.Count);
        Assert.Null(answers[0]!["error"]);
        Assert.Null(answers[1]!["error"]);
        Assert.Equal("INSUFFICIENT_BALANCE", answers[2]!["error"]!.GetValue<string>());
        var codes = answers.Select(answer => answer!["roundCode"]!.GetValue<string>()).ToList();
        Assert.Equal(3, codes.Distinct().Count());
        Assert.Equal(16_000, await world.BalanceAsync(player.Main, Ct));
        foreach (var code in codes)
        {
            var draw = await world.Store.ReadDrawAsync(Game, "5", code, Ct);
            Assert.Equal(LoDeDrawStatus.Scheduled, draw!.Status);
            Assert.Null(draw.Sheet);
            Assert.Equal(code == codes[2] ? 0 : 27_000, await world.EscrowAsync(draw.Id, Ct) ?? 0);
        }

        Assert.NotNull(await switches.SetAsync(Game, open: false, "the tests", "closed for the tests", Ct));
        (status, body) = await PostAsync(client, identity.TokenOf(player), "/lodestmd5/user/pre-bets", Ticket);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""[{"error":"MAINTENANCE"},{"error":"MAINTENANCE"},{"error":"MAINTENANCE"}]""", body);
        Assert.Equal(16_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// §8: a draw ahead that cannot be scheduled — the database fails — stops the order, answered HTTP 200: that draw and the ones after
    /// it TRANSACTION_FAILED, nothing tried for them; the ticket sold before it stands, with its draw's code. A 500 would have the client
    /// send the whole order again and buy the first ticket twice, under a new id. Mutation: let the scheduling's failure out of the
    /// loop ⇒ 500, red.
    /// </summary>
    [Fact]
    public async Task A_draw_ahead_that_cannot_be_scheduled_stops_nuoi_so_and_the_ticket_sold_before_it_stands()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        // The database fails the second scheduling: a trigger of this test's database alone refuses a second scheduled draw.
        await using (var refuse = db.Admin.CreateCommand(
            """
            CREATE FUNCTION game.test_refuse_second_schedule() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.status = 0 AND EXISTS (SELECT 1 FROM game.lode_draw AS d WHERE d.game_id = NEW.game_id AND d.status = 0) THEN
                    RAISE EXCEPTION 'the test refuses a second scheduled draw';
                END IF;
                RETURN NEW;
            END
            $$;
            CREATE TRIGGER test_refuse_second_schedule BEFORE INSERT ON game.lode_draw
                FOR EACH ROW EXECUTE FUNCTION game.test_refuse_second_schedule();
            """))
        {
            await refuse.ExecuteNonQueryAsync(Ct);
        }

        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(100_000, Ct);

        var (status, body) = await PostAsync(client, identity.TokenOf(player), "/lodestmd5/user/pre-bets",
            """{"gameId":5,"betTypeId":1,"categoryId":1,"selectedNumbers":[{"number":"75","amount":1000}],"sessionsAheadList":[1,2,3]}""");

        Assert.Equal(HttpStatusCode.OK, status);
        var answers = JsonNode.Parse(body)!.AsArray();
        Assert.Equal(3, answers.Count);
        Assert.Null(answers[0]!["error"]);
        var sold = answers[0]!["roundCode"]!.GetValue<string>();
        Assert.Equal("TRANSACTION_FAILED", answers[1]!["error"]!.GetValue<string>());
        Assert.Equal("TRANSACTION_FAILED", answers[2]!["error"]!.GetValue<string>());
        Assert.Equal(73_000, await world.BalanceAsync(player.Main, Ct));
        var draw = await world.Store.ReadDrawAsync(Game, "5", sold, Ct);
        Assert.Equal(27_000, await world.EscrowAsync(draw!.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lode_draw WHERE game_id = {Game}"));
    }

    /// <summary>
    /// §8: Nuôi số counts its draws ahead from the draw open on the DATABASE's clock — the one the drivers open and close by — not from
    /// the host's: a host whose clock runs half an hour ahead still schedules the draw right after the one open now. Mutation: count from
    /// the host's clock ⇒ six draws later, red.
    /// </summary>
    [Fact]
    public async Task Nuoi_so_counts_its_draws_ahead_from_the_draw_open_on_the_databases_clock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, time: new ShiftedTime(TimeSpan.FromMinutes(30)));
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var stream = LoDeMd5Options.Production.StreamOf(5)!;

        var before = await NextAheadAsync(db, stream);
        var (status, body) = await PostAsync(client, identity.TokenOf(player), "/lodestmd5/user/pre-bets",
            """{"gameId":5,"betTypeId":1,"categoryId":1,"selectedNumbers":[{"number":"75","amount":1000}],"sessionsAheadList":[1]}""");
        var after = await NextAheadAsync(db, stream);

        Assert.Equal(HttpStatusCode.OK, status);
        var answer = Assert.Single(JsonNode.Parse(body)!.AsArray())!;
        Assert.Null(answer["error"]);
        // The call may straddle a draw's turn: the draw after the open one, as the database's clock had it before or after the call.
        Assert.Contains(answer["roundCode"]!.GetValue<string>(), new[] { before, after });
    }

    /// <summary>The key of the draw after the one open now on the database's clock.</summary>
    private static async Task<string> NextAheadAsync(TestDatabase db, LoDeMd5Stream stream)
    {
        var now = new DateTimeOffset(DateTime.SpecifyKind(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), DateTimeKind.Utc));
        return stream.Schedule.Next(Calendar, stream.Schedule.OpenAt(Calendar, now)).Key;
    }

    /// <summary>The system's clock, <paramref name="shift"/> ahead: a host whose clock is not the database's.</summary>
    private sealed class ShiftedTime(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + shift;
    }

    [Fact]
    public async Task Nothing_of_a_draw_is_told_before_it_is_settled_but_its_md5_and_once_settled_it_is_told_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        var md5 = new LoDeMd5Store(db.App);
        var lease = await world.LeaseAsync(Game, cancellationToken: Ct);
        var today = Calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        var opens = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(1);
        var plan = new LoDeDrawPlan("1", DrawStreamSchedule.KeyOf(today, 1), today, Region.North, opens, opens + TimeSpan.FromMinutes(5), opens + TimeSpan.FromMinutes(5));
        var open = (await md5.OpenAsync(lease, plan, new CryptoRandomSource(), leversOn: false, Ct))!;
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, narrate: true);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var token = identity.TokenOf(player);
        var (status, sold) = await PostAsync(client, token, "/lodestmd5/user/bet", """{"gameId":1,"betTypeId":9,"categoryId":4,"selectedNumbers":[{"number":"75","amount":1000}]}""");
        Assert.Equal((HttpStatusCode.OK, "{}"), (status, sold));
        var narrator = app.Services.GetRequiredService<LoDeMd5Narrator>();
        var stream = LoDeMd5Options.Production.StreamOf(1)!;

        // Open: every call a client can make, and the socket's welcome.
        var told = new List<string>
        {
            await GetAsync(client, "/lodestmd5/games/1/results?type=1"),
            await GetAsync(client, "/lodestmd5/games/1/results?type=3"),
            await GetAsync(client, $"/lodestmd5/games/1/search?code=%23{open.Draw.DrawKey}"),
            await GetAsync(client, "/lodestmd5/games/1/stats?size=10"),
            await GetAsync(client, $"/lodestmd5/user/history?id=1&page=1&limit=10&token={token}"),
            await WelcomeAsync(narrator, stream, open.Md5!),
        };
        Assert.Equal("""{"records":[],"page":{"last":1,"size":0}}""", told[0]);
        Assert.Equal("[]", told[2]);
        // The statistics count no draw yet: the same as a stream that has none. They count numbers, so a leak shows no key or special.
        Assert.Equal(await GetAsync(client, "/lodestmd5/games/3/stats?size=10"), told[3]);
        Assert.Equal("RUNNING", JsonNode.Parse(told[4])!["records"]![0]!["status"]!.GetValue<string>());
        var welcome = JsonNode.Parse(told[5])!;
        Assert.Equal((open.Draw.DrawKey, open.Md5), (welcome["cr"]!["no"]!.GetValue<string>(), welcome["cr"]!["md5"]!.GetValue<string>()));
        Assert.All(told, body =>
        {
            Assert.DoesNotContain(open.CommitKey!, body, StringComparison.Ordinal);
            Assert.DoesNotContain(open.Draw.Sheet!.Special, body, StringComparison.Ordinal);
            Assert.DoesNotContain("origin", body, StringComparison.Ordinal);
        });
        // The board the narrator reads: the open draw's md5, never its sheet or key.
        var board = await md5.ReadBoardAsync(Game, ["1"], 5, Ct);
        var shown = Assert.Single(board.Streams).Open!;
        Assert.Equal((open.Md5, (string?)null, (PrizeSheet?)null), (shown.Md5, shown.CommitKey, shown.Draw.Sheet));

        await world.MakeDueAsync(open.Draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, open.Draw.Id, chooser: null, Ct));
        // Closed is not settled: still nothing.
        Assert.Equal("""{"records":[],"page":{"last":1,"size":0}}""", await GetAsync(client, "/lodestmd5/games/1/results?type=1"));
        Assert.True(await world.Store.SettleAsync(lease, open.Draw.Id, Ct));

        var origin = $"#{open.Draw.DrawKey}{{{string.Join('-', open.Draw.Sheet!.Numbers)}}}{open.CommitKey}";
        var results = JsonNode.Parse(await GetAsync(client, "/lodestmd5/games/1/results?type=1"))!;
        var record = Assert.Single(results["records"]!.AsArray())!;
        Assert.Equal((open.Draw.DrawKey, open.Md5, origin), (record["code"]!.GetValue<string>(), record["md5"]!.GetValue<string>(), record["origin"]!.GetValue<string>()));
        Assert.Equal(open.Draw.Sheet.Special, record["result"]!["special"]!.GetValue<string>());
        Assert.Equal(string.Join('-', open.Draw.Sheet.NumbersOf(Prize.Seventh)), record["result"]!["prize7"]!.GetValue<string>());
        Assert.Equal(record.ToJsonString(), Assert.Single(JsonNode.Parse(await GetAsync(client, $"/lodestmd5/games/1/search?code={open.Draw.DrawKey}"))!.AsArray())!.ToJsonString());
        var settled = JsonNode.Parse(await GetAsync(client, $"/lodestmd5/user/history?id=1&page=1&limit=10&token={token}"))!["records"]![0]!;
        Assert.True(settled["status"]!.GetValue<string>() is "WIN" or "LOSE", settled.ToJsonString());
        // The socket's welcome now has it in lr, with its origin.
        var lr = JsonNode.Parse(await WelcomeAsync(narrator, stream, origin))!["lr"]!.AsArray();
        Assert.Equal((open.Draw.DrawKey, origin), (lr[0]!["no"]!.GetValue<string>(), lr[0]!["origin"]!.GetValue<string>()));
    }

    /// <summary>The narrator's welcome for the stream once its board shows <paramref name="seen"/>.</summary>
    private static async Task<string> WelcomeAsync(LoDeMd5Narrator narrator, LoDeMd5Stream stream, string seen)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(15);
        while (true)
        {
            if (narrator.WelcomeOf(stream) is { } welcome && JsonNode.Parse(welcome)!.ToJsonString(Unescaped).Contains(seen, StringComparison.Ordinal))
            {
                return welcome;
            }

            Assert.True(DateTimeOffset.UtcNow < deadline, "the narrator never read the board");
            await Task.Delay(100, Ct);
        }
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(HttpClient client, string token, string path, string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri($"{path}?token={token}", UriKind.Relative), content, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static string Readable(string json) => JsonNode.Parse(json)!.ToJsonString(Unescaped);

    private static async Task<WebApplication> StartAsync(TestDatabase db, IIdentityService identity, bool narrate = false, TimeProvider? time = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services
            .AddMetrics()
            .AddSingleton<NpgsqlDataSource>(db.App)
            .AddSingleton(db.Ledger)
            .AddSingleton<ILedgerAccounts>(db.Ledger)
            .AddSingleton(identity)
            .AddSingleton(Calendar)
            .AddSingleton(time ?? TimeProvider.System)
            .AddSingleton<RealtimeMetrics>()
            .AddSingleton<DatabaseGate>()
            .AddSingleton<DatabaseWork>()
            .AddSingleton<LoDeDrawStore>()
            .AddSingleton<LoDeHistoryStore>()
            .AddSingleton<LoDeMd5Store>()
            .AddSingleton<IGameSwitches>(new GameSwitchStore(db.App))
            .AddSingleton(LoDeMd5Options.Production);
        if (narrate)
        {
            builder.Services.AddSingleton<LoDeMd5Narrator>().AddHostedService(provider => provider.GetRequiredService<LoDeMd5Narrator>());
        }

        var app = builder.Build();
        app.MapLoDeMd5Rest();
        await app.StartAsync(Ct);
        return app;
    }

    /// <summary>Tokens "tk_&lt;player&gt;" in the URL (§2.3), each a session of the player as TaiXiuWorld names it.</summary>
    private sealed class TokenIdentity : IIdentityService
    {
        private readonly ConcurrentDictionary<string, Session> _sessions = new();

        public string TokenOf(TestPlayer player)
        {
            var token = $"tk_{player.Id.ToString(CultureInfo.InvariantCulture)}";
            _sessions[token] = new Session(player.Id, player.LoginId, $"user{player.Id}", $"name{player.Id}");
            return token;
        }

        public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken) =>
            Task.FromResult(_sessions.TryGetValue(signature, out var session) ? session : null);

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
