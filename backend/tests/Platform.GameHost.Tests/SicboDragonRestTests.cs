using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.Sicbo.Dragon;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol.Sicbo.Dragon;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Dragon 2407's five REST calls (<see cref="SicboDragonRest"/>; docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §10) answered over HTTP by
/// the host's own pipeline, from rounds on real PostgreSQL: every answer compared WHOLE with the text the 3998 bundle must read. The two
/// shapes that differ from Tài Phú's are what this covers above all — a gate by NAME in the player history, and the commitment as ONE
/// string — together with the two money shapes of this bundle: whole coins in the player list and in the top winners.
/// <para>
/// Expected values come from the bundle and the database, never from the code under test. The access tokens are a fake's; everything
/// behind them is real.
/// </para>
/// </summary>
public sealed class SicboDragonRestTests(PostgresFixture fixture)
{
    private const int Tai = 3;
    private const int Even = 1;
    private const short Dragon = SicboVariants.DragonGameId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// GL:497-516 and SP:324-361: the chart's rounds, newest first, under this bundle's own gameId. The score is the total, the faces are
    /// the numbers, and resultType is 3 for Tài, 4 for Xỉu, 11 for a triple (<see cref="SicboDragonRest.ResultTypeOf"/>).
    /// </summary>
    [Fact]
    public async Task The_chart_reads_this_versions_rounds_newest_first_with_the_total_and_the_faces()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, gameId: Dragon);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var token = identity.TokenOf(await world.Players.PlayerAsync(1_000_000, Ct));
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // Two rounds settled: 2-2-5 is nine, Xỉu; 4-4-4 is a triple.
        var first = await SettledAsync(world, lease, new Dice(2, 2, 5));
        var second = await SettledAsync(world, lease, new Dice(4, 4, 4));
        var (_, firstAt) = await RoundAsync(db, first.Id);
        var (_, secondAt) = await RoundAsync(db, second.Id);

        Assert.Equal(
            Fill(
                """
                {"data":{"resultList":[{"gameNum":"@second@","score":12,"resultType":11,"facesList":[4,4,4],"timeMilli":@secondAt@},{"gameNum":"@first@","score":9,"resultType":4,"facesList":[2,2,5],"timeMilli":@firstAt@}]}}
                """,
                ("second", Number(second.Gn)), ("secondAt", secondAt), ("first", Number(first.Gn)), ("firstAt", firstAt)),
            await GetAsync(client, token, $"{Cc30Rest.LastResultPath}?gameId={SicboDragonRest.HistoryGameId}&size=100&curPage=1"));

        // Another bundle's gameId is not this game's history: the door hands it to whoever owns it, and nobody does here.
        Assert.Equal("""{"data":{"resultList":[]}}""", await GetAsync(client, token, $"{Cc30Rest.LastResultPath}?gameId=ktrng_3932&size=100&curPage=1"));
    }

    /// <summary>
    /// 🔴 The chart's call carries NO token: serviceRest's <c>get</c> sets no Authorization header, and both of this bundle's callers go
    /// through it (GameLayer3998.js:497-508, StatisticPanel3998.js:304-319). Asking it for a login answered 401, the client's callbackErr
    /// showed "không tải được thống kê" and the panel never opened — the whole statistics popup was shut for every player. The results are
    /// the table's own, so the door serves them to anyone; a token that names no live login is still a 401.
    /// </summary>
    [Fact]
    public async Task The_chart_is_answered_without_a_token_and_a_token_that_names_no_login_is_still_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, gameId: Dragon);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var token = identity.TokenOf(await world.Players.PlayerAsync(1_000_000, Ct));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await SettledAsync(world, lease, new Dice(2, 2, 5));
        var (_, at) = await RoundAsync(db, round.Id);
        var path = $"{Cc30Rest.LastResultPath}?gameId={SicboDragonRest.HistoryGameId}&size=100&curPage=1";
        var expected = Fill(
            """
            {"data":{"resultList":[{"gameNum":"@gn@","score":9,"resultType":4,"facesList":[2,2,5],"timeMilli":@at@}]}}
            """,
            ("gn", Number(round.Gn)), ("at", at));

        // No header at all, as the bundle asks it — and the same answer as with one.
        Assert.Equal((HttpStatusCode.OK, expected), await AskAsync(client, null, path));
        Assert.Equal((HttpStatusCode.OK, expected), await AskAsync(client, token, path));

        // A stale token is told so rather than served as a stranger.
        Assert.Equal(HttpStatusCode.Unauthorized, (await AskAsync(client, "no-such-token", path)).Status);

        // The player's own rounds still need one: that call carries the token (RoomView3998.js:174-189, getWithHeader).
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await AskAsync(client, null, $"{Cc30Rest.UserHistoryPath}?gameId={SicboDragonRest.HistoryGameId}&size=1&curPage=1")).Status);
    }

    /// <summary>
    /// HP:290-342, 536-596: a player's own settled rounds, one a page — each gate by NAME, the dice by NAME, and the commitment as ONE
    /// string the popup splits itself at seven characters (<see cref="SicboDragonFrames.HistoryKey"/>).
    /// </summary>
    [Fact]
    public async Task The_player_history_names_every_gate_and_hands_the_commitment_over_as_one_string()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, gameId: Dragon);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var token = identity.TokenOf(player);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // 2-2-5 is nine: Xỉu, so Tài (3) loses its 10,000 and Chẵn (1) — nine is odd — loses its 2,000 as well.
        var round = await SettledAsync(world, lease, new Dice(2, 2, 5), bet => world.BetAsync(bet, Ct, SicboWorld.Request(player, 1, (Tai, 10_000), (Even, 2_000))));
        var (md5, at) = await RoundAsync(db, round.Id);

        Assert.Equal(
            Fill(
                """
                {"data":{"resultList":[{"gameNum":"@gn@","timeMilli":@at@,"result":[{"facesList":["NHI","NHI","NGU"],"score":9,"resultType":4,"key":"[2-2-5]|@key@","md5":"@md5@"}],"items":[{"code":"EVEN","value":2000,"gain":-2000},{"code":"BIG","value":10000,"gain":-10000}],"gain":-12000}],"totalPage":1,"curPage":1}}
                """,
                ("gn", Number(round.Gn)), ("at", at), ("key", new string('a', Commitment.KeyLength)), ("md5", md5)),
            await GetAsync(client, token, $"{Cc30Rest.UserHistoryPath}?gameId={SicboDragonRest.HistoryGameId}&size=1&curPage=1"));
    }

    /// <summary>
    /// TOP:144-215: the day's net winners, best first, their amounts in WHOLE coins. With this version's virtual top off, the real ones
    /// alone; with it on, its racers stand among them — and they are 2407's names, never 407's.
    /// </summary>
    [Fact]
    public async Task The_top_winners_are_the_days_real_ones_alone_without_the_virtual_top_and_its_racers_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, gameId: Dragon);
        var identity = new TokenIdentity();
        var crowd = new List<TestPlayer>();
        for (var i = 0; i < 30; i++)
        {
            crowd.Add(await world.Players.PlayerAsync(0, Ct));
        }

        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', crowd.Select(p => p.Id))})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var winner = await world.Players.PlayerAsync(1_000_000, Ct);
        var token = identity.TokenOf(winner);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        // 2-2-5 is nine, Xỉu: the gate pays once its stake, so 10,000 on Xỉu nets 10,000.
        await SettledAsync(world, lease, new Dice(2, 2, 5), bet => world.BetAsync(bet, Ct, SicboWorld.Request(winner, 1, (4, 10_000))));

        var real = Fill(
            """{"data":{"winners":[{"rank":1,"displayName":"name@id@","winAmount":10000,"avt":"@avt@"}]}}""",
            ("id", winner.Id), ("avt", $"avatar_{winner.Id % 20 + 1:00}"));
        await using (var off = await StartAsync(db, identity, virtualTable: true, virtualTop: false))
        {
            Assert.Equal(real, await GetAsync(off.GetTestClient(), token, $"{SicboDragonRest.TopWinnersPath}?size=100&c=VND"));
        }

        // The board is read at 21:00 of today's business day, most of the day's audience gone by: every racer of the day has won something.
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var now = calendar.StartOf(calendar.BusinessDayOf(DateTimeOffset.UtcNow)).AddHours(21);
        var reserve = 2 * crowd.Count;
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(CrowdRacers(reserve)).Build());
        var racers = crowd.Where(p => CrowdNames.Shows(p.Id, Dragon, CrowdUseKind.Racers, now, uses, calendar)).Select(p => $"name{p.Id}").ToHashSet();
        Assert.InRange(racers.Count, 1, SicboVirtualTop.Racers);

        await using var on = await StartAsync(db, identity, virtualTable: true, crowdReserve: reserve, clock: new FakeTimeProvider(now));
        var shown = JsonNode.Parse(await GetAsync(on.GetTestClient(), token, $"{SicboDragonRest.TopWinnersPath}?size=100&c=VND"))!["data"]!["winners"]!.AsArray()
            .Select(row => row!["displayName"]!.GetValue<string>())
            .ToList();

        // 🔴 2407's own names: a name 407's top races is not this board's unless 2407's top races it too (CrowdNames goes by game id).
        Assert.All(shown.Where(name => name != $"name{winner.Id}"), name => Assert.Contains(name, racers));
        Assert.Contains($"name{winner.Id}", shown);
    }

    /// <summary>
    /// LIST:56-105: a page of everybody at the table, the richest first, each row "name:avatar:coins:eui" — the money in WHOLE coins, which
    /// is what the popup prints (UserInRoomController3998.js:36-45). Fifteen a page.
    /// </summary>
    [Fact]
    public async Task The_player_list_answers_a_page_of_the_table_the_richest_first_with_the_money_in_whole_coins()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, gameId: Dragon);
        var identity = new TokenIdentity();
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), Dragon, SicboDragonWire.ServiceId, SicboDragonWire.TableId(1), null, null);
        await using var app = await StartAsync(db, identity, room);
        using var client = app.GetTestClient();
        var token = identity.TokenOf(await world.Players.PlayerAsync(1_000_000, Ct));

        room.Seat([.. Enumerable.Range(1, 20).Select(id => new SicboGuest(id, $"bot{id}", id * 1_000_000L))]);
        string Row(int id) => string.Create(CultureInfo.InvariantCulture, $"bot{id}:{SicboRoom.AvatarOf(id)}:{id * 1_000_000L}:{id}");

        Assert.Equal(
            Fill("""{"data":{"currPage":1,"totalPage":2,"players":"@rows@"}}""", ("rows", string.Join(',', Enumerable.Range(6, 15).Reverse().Select(Row)))),
            await PostAsync(client, token, SicboDragonRest.TablePlayersPath, """{"currPage":1,"pageSize":15}"""));
        Assert.Equal(
            Fill("""{"data":{"currPage":2,"totalPage":2,"players":"@rows@"}}""", ("rows", string.Join(',', Enumerable.Range(1, 5).Reverse().Select(Row)))),
            await PostAsync(client, token, SicboDragonRest.TablePlayersPath, """{"currPage":2,"pageSize":15}"""));
        Assert.Equal("""{"data":{"currPage":3,"totalPage":2,"players":""}}""", await PostAsync(client, token, SicboDragonRest.TablePlayersPath, """{"currPage":3,"pageSize":15}"""));

        using var refused = new HttpRequestMessage(HttpMethod.Post, SicboDragonRest.TablePlayersPath) { Content = new StringContent("{}") };
        refused.Headers.TryAddWithoutValidation("Authorization", "tk_nobody");
        using var answer = await client.SendAsync(refused, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        Assert.Empty(await answer.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>
    /// HistorySetting3998.js:98-124: the window the player picks, posted to the cc30 door because the bundle sends the cc30 token. The row
    /// it writes is the one the api reads (V843), and the answer is both windows as they then stand.
    /// </summary>
    [Fact]
    public async Task The_history_window_a_player_picks_is_written_once_and_answered_as_it_then_stands()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct, gameId: Dragon);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var token = identity.TokenOf(player);

        var unchosen = Fill("""{"data":{"bet_retention_time":@none@,"inv_retention_time":@none@}}""", ("none", HistoryWindowStore.UnchosenSeconds));

        // Never opened: the popup sends NaN, and neither window is chosen.
        Assert.Equal(unchosen, await PostAsync(client, token, Cc30Rest.HistorySettingsPath, """{"bet_retention_time":"NaN"}"""));
        Assert.Equal(0, await db.ScalarAsync<int>($"SELECT count(*)::int FROM lobby.history_setting WHERE player_id = {player.Id}"));

        // One hour, one of the ten the popup offers: written, and read back by the player's id alone.
        Assert.Equal(
            Fill("""{"data":{"bet_retention_time":3600,"inv_retention_time":@none@}}""", ("none", HistoryWindowStore.UnchosenSeconds)),
            await PostAsync(client, token, Cc30Rest.HistorySettingsPath, """{"bet_retention_time":3600}"""));
        Assert.Equal(
            3600,
            await db.ScalarAsync<int>($"SELECT bet_retention_seconds FROM lobby.history_setting WHERE player_id = {player.Id}"));

        // 🔴 A window the client cannot show writes nothing and leaves the one that stands (rule 16).
        Assert.Equal(
            Fill("""{"data":{"bet_retention_time":3600,"inv_retention_time":@none@}}""", ("none", HistoryWindowStore.UnchosenSeconds)),
            await PostAsync(client, token, Cc30Rest.HistorySettingsPath, """{"bet_retention_time":2592000}"""));
    }

    /// <summary>The round number as the frames write it: "#" and seven digits (Center.prefab's matchingInfo placeholder).</summary>
    private static string Number(long gn) => SicboDragonFrames.GameNumber(gn);

    /// <summary>A round opened, bet on, closed and settled, with this version's keyR (in brackets).</summary>
    private static async Task<SicboRoundRecord> SettledAsync(
        SicboWorld world, SicboLease lease, Dice dice, Func<long, Task>? bet = null)
    {
        var round = await world.BettingAsync(lease, world.DrawOf(dice), Ct);
        if (bet is not null)
        {
            await bet(round.Id);
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(30), Ct);
        return round;
    }

    /// <summary>The round's MD5 as the database checked it, and the instant it opened in epoch milliseconds, by the database.</summary>
    private static async Task<(string Md5, long OpensAt)> RoundAsync(TestDatabase db, long roundId) =>
        (await db.ScalarAsync<string>($"SELECT md5 FROM game.sicbo_round WHERE id = {roundId}"),
         await db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM opens_at) * 1000)::bigint FROM game.sicbo_round WHERE id = {roundId}"));

    /// <summary>The golden text with each <c>@name@</c> replaced by its value.</summary>
    private static string Fill(string template, params (string Name, object Value)[] values)
    {
        var text = values.Aggregate(
            template,
            (filled, value) => filled.Replace($"@{value.Name}@", Convert.ToString(value.Value, CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.DoesNotContain("@", text, StringComparison.Ordinal);
        return text;
    }

    /// <summary>A POST as the bundle's postWithHeader sends it: JSON, the raw cc30 token in Authorization; the body of a 200.</summary>
    private static async Task<string> PostAsync(HttpClient client, string token, string path, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>A GET as the bundle's getWithHeader sends it: the raw cc30 token in Authorization; the body of a 200.</summary>
    private static async Task<string> GetAsync(HttpClient client, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>One GET as it stands, with the Authorization header only when <paramref name="token"/> is one: its status and its body.</summary>
    private static async Task<(HttpStatusCode Status, string Body)> AskAsync(HttpClient client, string? token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", token);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>
    /// The calls on a host of their own: what Program.cs gives them, this version's room and bot options keyed by 2407 as
    /// <see cref="SicboDragonHosting"/> keys them, an identity that knows the tokens it handed out, and nothing else.
    /// </summary>
    private static async Task<WebApplication> StartAsync(
        TestDatabase db, IIdentityService identity, SicboRoom? room = null, bool virtualTable = false, bool virtualTop = true, int crowdReserve = 0, TimeProvider? clock = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{SicboBotOptions.DragonSection}:Enabled"] = virtualTable ? "true" : "false",
                [$"{SicboBotOptions.DragonSection}:VirtualTopEnabled"] = virtualTop ? "true" : "false",
            })
            .AddInMemoryCollection(CrowdRacers(crowdReserve))
            .Build();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services
            .AddMetrics()
            .AddSingleton(db.App)
            .AddSingleton<ILedgerAccounts>(db.Ledger)
            .AddSingleton(identity)
            .AddSingleton<ICc30Dialect, SunwinCc30Dialect>()
            .AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId))
            .AddSingleton(clock ?? TimeProvider.System)
            .AddSingleton<RealtimeMetrics>()
            .AddSingleton<DatabaseGate>()
            .AddSingleton<DatabaseWork>()
            .AddSingleton<CrowdTimeline>(CrowdUses.From(configuration))
            .AddKeyedSingleton(Dragon, SicboBotOptions.FromConfiguration(configuration, SicboBotOptions.DragonSection))
            .AddKeyedSingleton(Dragon, room ?? new SicboRoom(new Cc30Clock(TimeProvider.System), Dragon, SicboDragonWire.ServiceId, SicboDragonWire.TableId(1), null, null))
            .AddSicboDragonRest()
            .AddCc30Rest();

        var app = builder.Build();
        app.MapCc30Rest();
        app.MapSicboDragonRest();
        await app.StartAsync(Ct);
        return app;
    }

    /// <summary>The crowd names' split for <paramref name="reserve"/> names with Dragon's top racing twenty a day; none when 0.</summary>
    private static Dictionary<string, string?> CrowdRacers(int reserve) => reserve <= 0
        ? []
        : new()
        {
            [CrowdUses.ReserveKey] = reserve.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{Dragon}:Racers:Size"] = SicboVirtualTop.Racers.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Racers:Size"] = SicboVirtualTop.Racers.ToString(CultureInfo.InvariantCulture),
        };

    /// <summary>Access tokens "tk_&lt;player&gt;", each a session of the player as TaiXiuWorld names it.</summary>
    private sealed class TokenIdentity : IIdentityService
    {
        private readonly ConcurrentDictionary<string, Session> _sessions = new();

        public string TokenOf(TestPlayer player)
        {
            var token = $"tk_{player.Id}";
            _sessions[token] = new Session(player.Id, player.LoginId, $"user{player.Id}", $"name{player.Id}");
            return token;
        }

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) =>
            Task.FromResult(_sessions.TryGetValue(accessToken, out var session) ? session : null);

        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
