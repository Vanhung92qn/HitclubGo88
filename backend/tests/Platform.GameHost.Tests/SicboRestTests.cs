using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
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
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The cc30 REST calls (SicboRest; docs/HOP-DONG-SICBO.md §2) answered over HTTP by the host's own pipeline, from rounds on
/// real PostgreSQL: every answer compared WHOLE with the text the client must read — each name as its code reads it, the
/// amounts in coins. Expected values come from the rules image and the database, never from the code under test. The
/// access tokens are a fake's (the platform's own check of a token has its tests); everything behind them is real.
/// </summary>
public sealed class SicboRestTests(PostgresFixture fixture)
{
    private const int Tai = 3;
    private const int Xiu = 4;
    private const int TotalNine = 44;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_remote_configuration_points_the_api_and_the_socket_at_the_host_that_was_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity());
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/cc30/config.json");
        request.Headers.Host = "game.example.vn";

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            """{"API_URL":"https://game.example.vn/cc30/","SOCKET_URL":"wss://game.example.vn","USER_TOKEN":"user_token","IS_PRODUCTION":true,"IPMaster88":"wss://game.example.vn/ws/banca"}""",
            await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task The_login_answers_the_live_shape_with_the_main_wallet_in_coins_and_a_refused_token_gets_401_without_a_body()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(123_000, Ct);
        var token = identity.TokenOf(player);
        var version = await db.ScalarAsync<long>($"SELECT entry_seq FROM ledger.account WHERE kind = 1 AND owner_id = {player.Id}");

        using var response = await client.PostAsync(LoginPath, Form(("token", token), ("device", """{"os":"Windows","ssid":"x"}""")), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            Fill(
                """{"data":{"walletType":["main"],"languages":["en"],"token":"@token@","displayName":"name@id@","wallet":"123000","userId":"@id@","walletVersion":"@version@","avatar":"@avatar@","type":"USER","pWallet":"0","currency":"VND","market":"vn"}}""",
                ("token", token),
                ("id", player.Id),
                ("version", version),
                ("avatar", Avatar(player))),
            await response.Content.ReadAsStringAsync(Ct));
        Assert.True(version > 0);

        foreach (var refused in new HttpContent[] { Form(("token", "tk_nobody")), Form(("device", "{}")), new StringContent(token) })
        {
            using var answer = await client.PostAsync(LoginPath, refused, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
            Assert.Equal(string.Empty, await answer.Content.ReadAsStringAsync(Ct));
            Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
        }
    }

    [Fact]
    public async Task The_history_popups_are_answered_what_they_read_and_nothing_without_a_live_token()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var b = await world.Players.PlayerAsync(1_000_000, Ct);
        var token = identity.TokenOf(a);

        // Round 1: 2-2-5 with Tổng 9 ×10. A: Tài 10,000 (lost) and Tổng 9 2,000 (2,000 × 7 × 10 = 140,000). B: Xỉu 5,000 (10,000).
        var first = await world.BettingAsync(lease, new RoundDraw(new Dice(2, 2, 5), new RoundBonus(TotalNine, 10), Commitment.KeyROf(new Dice(2, 2, 5)), Key('a')), Ct);
        await world.BetAsync(first.Id, Ct, SicboWorld.Request(a, 1, (Tai, 10_000), (TotalNine, 2_000)), SicboWorld.Request(b, 1, (Xiu, 5_000)));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(30), Ct);

        // Round 2: 6-6-5, closed, its result phase just begun; nobody bet. Round 3 would be its follower: none yet.
        var second = await world.BettingAsync(lease, new RoundDraw(new Dice(6, 6, 5), null, Commitment.KeyROf(new Dice(6, 6, 5)), Key('k')), Ct);
        await world.ShiftAsync(second.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, second.Id, Ct));
        await world.ShiftAsync(second.Id, TimeSpan.FromSeconds(4), Ct);

        var (md5First, timeFirst) = await RoundAsync(db, first.Id);
        var (md5Second, timeSecond) = await RoundAsync(db, second.Id);

        // The results popup (size 100, as PopupAnalytic3979 asks): newest first, each with the last bonus at or before it.
        Assert.Equal(
            Fill(
                """
                {"data":{"resultList":[{"gameNum":"#2","score":17,"resultType":3,"facesList":[6,6,5],"key":"@keyK@","keyR":"6-6-5","keyS":"|","md5":"@md5Second@","prevBonusResults":[{"gate":44,"multiple":10}],"lastBonusCount":2,"timeMilli":@timeSecond@},{"gameNum":"#1","score":9,"resultType":4,"facesList":[2,2,5],"key":"@keyA@","keyR":"2-2-5","keyS":"|","md5":"@md5First@","prevBonusResults":[{"gate":44,"multiple":10}],"lastBonusCount":1,"timeMilli":@timeFirst@}]}}
                """,
                ("keyK", Key('k')),
                ("keyA", Key('a')),
                ("md5Second", md5Second),
                ("md5First", md5First),
                ("timeSecond", timeSecond),
                ("timeFirst", timeFirst)),
            await GetAsync(client, token, "/cc30/history/getLastResult?gameId=ktrng_3979&size=100&tableId=39791&curPage=1"));

        // The player's own history (size 1, as PopupHistory3979 asks): one round a page; the faces by name; each gate's net.
        Assert.Equal(
            Fill(
                """
                {"data":{"resultList":[{"gameNum":"#1","timeMilli":@timeFirst@,"result":[{"facesList":["NHI","NHI","NGU"],"score":9,"resultType":4,"key":"@keyA@","keyR":"2-2-5","keyS":"|","md5":"@md5First@","bonusResults":[{"gate":44,"multiple":10}]}],"items":[{"code":3,"value":10000,"gain":-10000},{"code":44,"value":2000,"gain":138000}],"gain":128000}],"totalPage":1,"curPage":1}}
                """,
                ("timeFirst", timeFirst),
                ("keyA", Key('a')),
                ("md5First", md5First)),
            await GetAsync(client, token, "/cc30/history/getUserHistory?gameId=ktrng_3979&size=1&curPage=1"));
        Assert.Equal(
            """{"data":{"resultList":[],"totalPage":1,"curPage":2}}""",
            await GetAsync(client, token, "/cc30/history/getUserHistory?gameId=ktrng_3979&size=1&curPage=2"));

        // Today's top winners (size 100, c VND, as BTPopupTopWinner asks): A +128,000, B +5,000.
        Assert.Equal(
            Fill(
                """
                {"data":{"winners":[{"rank":1,"displayName":"name@a@","winAmount":128000,"avt":"@avatarA@"},{"rank":2,"displayName":"name@b@","winAmount":5000,"avt":"@avatarB@"}]}}
                """,
                ("a", a.Id),
                ("b", b.Id),
                ("avatarA", Avatar(a)),
                ("avatarB", Avatar(b))),
            await GetAsync(client, token, "/cc30/action/3979/getTopWinnersInfo?size=100&c=VND"));

        // Another cc30 game's history is not Sicbo's.
        Assert.Equal("""{"data":{"resultList":[]}}""", await GetAsync(client, token, "/cc30/history/getLastResult?gameId=ktrng_3971&size=100&curPage=1"));
        Assert.Equal(
            """{"data":{"resultList":[],"totalPage":0,"curPage":1}}""",
            await GetAsync(client, token, "/cc30/history/getUserHistory?gameId=ktrng_3971&size=1&curPage=1"));

        // No token, a "Bearer" one, an unknown one: 401 and nothing more. The last results alone are the table's own and answered
        // without one, as the Ktek bundles ask for them (Cc30Rest.PublicAsync); a token that names no login is refused there too.
        const string LastResults = "/cc30/history/getLastResult?gameId=ktrng_3979&size=100";
        foreach (var path in new[] { LastResults, "/cc30/history/getUserHistory?gameId=ktrng_3979&size=1&curPage=1", "/cc30/action/3979/getTopWinnersInfo?size=100" })
        {
            foreach (var authorization in new string?[] { null, "Bearer " + token, "tk_nobody" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                if (authorization is not null)
                {
                    request.Headers.TryAddWithoutValidation("Authorization", authorization);
                }

                using var response = await client.SendAsync(request, Ct);
                if (path == LastResults && authorization is null)
                {
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Equal(await GetAsync(client, token, path), await response.Content.ReadAsStringAsync(Ct));
                    continue;
                }

                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync(Ct));
            }
        }
    }

    /// <summary>
    /// With the virtual table on (owner, 2026-10-14: "top lấy từ bot như tài xỉu"), today's top winners are the virtual top's
    /// racers — bots of the crowd, by their names — and the real winners ranked among them by amount; with it off (above), the
    /// real winners alone.
    /// </summary>
    [Fact]
    public async Task With_the_virtual_table_on_the_top_winners_rank_the_real_winners_among_the_crowds_racers()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        var crowd = new List<TestPlayer>();
        for (var i = 0; i < 30; i++)
        {
            crowd.Add(await world.Players.PlayerAsync(0, Ct));
        }

        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', crowd.Select(player => player.Id))})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        // The crowd's names split for a reserve no bigger than Sicbo's racers: every crowd name races today, twenty of them at most.
        await using var app = await StartAsync(db, identity, virtualTable: true, crowdReserve: SicboVirtualTop.Racers);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var token = identity.TokenOf(a);

        // A: Tài 10,000 (lost) and Tổng 9 2,000 ×10 (140,000): +128,000.
        var first = await world.BettingAsync(lease, new RoundDraw(new Dice(2, 2, 5), new RoundBonus(TotalNine, 10), Commitment.KeyROf(new Dice(2, 2, 5)), Key('a')), Ct);
        await world.BetAsync(first.Id, Ct, SicboWorld.Request(a, 1, (Tai, 10_000), (TotalNine, 2_000)));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(30), Ct);

        var winners = System.Text.Json.Nodes.JsonNode.Parse(await GetAsync(client, token, "/cc30/action/3979/getTopWinnersInfo?size=100&c=VND"))!["data"]!["winners"]!.AsArray()
            .Select(winner => (Rank: winner!["rank"]!.GetValue<int>(), Name: winner["displayName"]!.GetValue<string>(), Amount: winner["winAmount"]!.GetValue<long>()))
            .ToList();

        // The real winner among the racers by its amount; everybody else a crowd bot, in whole thousands; ranked best first.
        Assert.Contains(($"name{a.Id}", 128_000L), winners.Select(winner => (winner.Name, winner.Amount)));
        var crowdNames = crowd.Select(player => $"name{player.Id}").ToHashSet();
        Assert.All(winners.Where(winner => winner.Name != $"name{a.Id}"), winner =>
        {
            Assert.Contains(winner.Name, crowdNames);
            Assert.Equal(0, winner.Amount % 1_000);
        });
        Assert.Equal(Enumerable.Range(1, winners.Count), winners.Select(winner => winner.Rank));
        Assert.Equal(winners.Select(winner => winner.Amount).OrderByDescending(amount => amount), winners.Select(winner => winner.Amount));
        // Twenty racers a day, all with something past the first quarter hour of the business day.
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var day = calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        if (SicboVirtualTop.DayShare(SicboVariants.TaiPhuGameId, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), DateTimeOffset.UtcNow, calendar.TimeZone) > 0.01)
        {
            Assert.Equal(1 + SicboVirtualTop.Racers, winners.Count);
        }
    }

    /// <summary>
    /// The virtual top has a switch of its own (server-b6, 2026-10-14): off, with the virtual table on and the crowd there, the
    /// top winners are the real ones alone — the invented amounts off the board, the virtual table left on.
    /// </summary>
    [Fact]
    public async Task With_the_virtual_top_switched_off_the_top_winners_are_the_real_ones_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        var crowd = await world.Players.PlayerAsync(0, Ct);
        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {crowd.Id}"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        await using var app = await StartAsync(db, identity, virtualTable: true, virtualTop: false);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var token = identity.TokenOf(a);
        var first = await world.BettingAsync(lease, new RoundDraw(new Dice(2, 2, 5), new RoundBonus(TotalNine, 10), Commitment.KeyROf(new Dice(2, 2, 5)), Key('a')), Ct);
        await world.BetAsync(first.Id, Ct, SicboWorld.Request(a, 1, (Tai, 10_000), (TotalNine, 2_000)));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(30), Ct);

        Assert.Equal(
            Fill(
                """{"data":{"winners":[{"rank":1,"displayName":"name@a@","winAmount":128000,"avt":"@avatarA@"}]}}""",
                ("a", a.Id),
                ("avatarA", Avatar(a))),
            await GetAsync(client, token, "/cc30/action/3979/getTopWinnersInfo?size=100&c=VND"));
    }

    /// <summary>
    /// With the crowd's names split (Crowd:Uses naming Sicbo's racers; owner, 2026-10-16: a name shows in ONE place at a time),
    /// the virtual top races only the names CrowdNames gives Sicbo's top today — and never a game's pool: Tài Xỉu's two pools are
    /// players of kind 3 with names like people's (server-17, 2026-10-16: read as the crowd, they could top Sicbo's board).
    /// </summary>
    [Fact]
    public async Task With_the_crowd_split_the_virtual_top_races_only_sicbos_racers_of_the_day_and_never_a_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        var crowd = new List<TestPlayer>();
        for (var i = 0; i < 30; i++)
        {
            crowd.Add(await world.Players.PlayerAsync(0, Ct));
        }

        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', crowd.Select(player => player.Id))})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        // The split as the host reads it: thirty names of a reserve of sixty, twenty racing in Sicbo's top a day — each name with a
        // chance of one in three, about ten a day: fewer than twenty, so every racer of the day shows, and so would a pool.
        // The board is read at 21:00 of today's business day, most of the day's audience gone by: every racer has won something.
        const long sicbo = SicboVariants.TaiPhuGameId;
        var reserve = 2 * crowd.Count;
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(CrowdRacers(reserve)).Build());
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var now = calendar.StartOf(calendar.BusinessDayOf(DateTimeOffset.UtcNow)).AddHours(21);
        bool Races(TestPlayer player) => CrowdNames.Shows(player.Id, sicbo, CrowdUseKind.Racers, now, uses, calendar);

        // One of today's racers is made a Tài Xỉu pool: read as a crowd name, it would race.
        var pool = crowd.First(Races);
        await using (var insert = db.Admin.CreateCommand($"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {pool.Id})"))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await using var app = await StartAsync(db, identity, virtualTable: true, crowdReserve: reserve, clock: new FakeTimeProvider(now));
        using var client = app.GetTestClient();
        var token = identity.TokenOf(await world.Players.PlayerAsync(1_000_000, Ct));
        var winners = System.Text.Json.Nodes.JsonNode.Parse(await GetAsync(client, token, "/cc30/action/3979/getTopWinnersInfo?size=100&c=VND"))!["data"]!["winners"]!.AsArray()
            .Select(winner => winner!["displayName"]!.GetValue<string>())
            .ToList();

        // Today's racers that are no pool, each with something won (twenty at most); the pool on none of the board.
        var racers = crowd.Where(player => player.Id != pool.Id && Races(player)).Select(player => $"name{player.Id}").ToHashSet();
        Assert.InRange(racers.Count, 1, SicboVirtualTop.Racers - 1);
        Assert.DoesNotContain($"name{pool.Id}", winners);
        Assert.All(winners, winner => Assert.Contains(winner, racers));
        Assert.Equal(Math.Min(SicboVirtualTop.Racers, racers.Count), winners.Count);
    }

    [Fact]
    public async Task The_players_list_answers_a_page_of_everybody_at_the_table_the_richest_first_as_the_seats_are_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        var room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
        await using var app = await StartAsync(db, identity, room);
        using var client = app.GetTestClient();
        var token = identity.TokenOf(await world.Players.PlayerAsync(1_000_000, Ct));

        // Twenty at the table, bot k with k × 1,000,000 coins: the richest first, fifteen a page, money in hundredths.
        room.Seat([.. Enumerable.Range(1, 20).Select(id => new Cc30Guest(id, $"bot{id}", id * 1_000_000L))]);
        string Row(int id) => string.Create(CultureInfo.InvariantCulture, $"{id}:bot{id}:{SicboRoom.AvatarOf(id)}:{id * 10_000}:");

        Assert.Equal(
            Fill("""{"data":{"currPage":1,"totalPage":2,"players":"@rows@"}}""", ("rows", string.Join(',', Enumerable.Range(6, 15).Reverse().Select(Row)))),
            await PostAsync(client, token, TablePlayersPath, """{"currPage":1,"pageSize":15}"""));
        Assert.Equal(
            Fill("""{"data":{"currPage":2,"totalPage":2,"players":"@rows@"}}""", ("rows", string.Join(',', Enumerable.Range(1, 5).Reverse().Select(Row)))),
            await PostAsync(client, token, TablePlayersPath, """{"currPage":2,"pageSize":15}"""));
        // Past the last page: none; a body the client never sends: the first page of fifteen.
        Assert.Equal("""{"data":{"currPage":3,"totalPage":2,"players":""}}""", await PostAsync(client, token, TablePlayersPath, """{"currPage":3,"pageSize":15}"""));
        Assert.StartsWith("""{"data":{"currPage":1,"totalPage":2,"players":"20:""", await PostAsync(client, token, TablePlayersPath, "not json"), StringComparison.Ordinal);

        using var refused = new HttpRequestMessage(HttpMethod.Post, TablePlayersPath) { Content = new StringContent("{}") };
        refused.Headers.TryAddWithoutValidation("Authorization", "tk_nobody");
        using var answer = await client.SendAsync(refused, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        Assert.Empty(await answer.Content.ReadAsStringAsync(Ct));
    }

    private const string TablePlayersPath = "/cc30/action/3979/getTablePlayers";

    private const string LoginPath = "/cc30/auth/token/login";

    private static string Key(char c) => new(c, Commitment.KeyLength);

    /// <summary>The crowd names' split for <paramref name="reserve"/> names with Sicbo's top racing twenty a day; none when 0.</summary>
    private static Dictionary<string, string?> CrowdRacers(int reserve) => reserve <= 0
        ? []
        : new()
        {
            [CrowdUses.ReserveKey] = reserve.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Racers:Size"] =
                SicboVirtualTop.Racers.ToString(CultureInfo.InvariantCulture),
        };

    /// <summary>The avatar a player who picked none is shown with: Avatar0 … Avatar19 by its id, frames of the clients' atlas.</summary>
    private static string Avatar(TestPlayer player) => $"Avatar{player.Id % 20}";

    /// <summary>The golden text with each <c>@name@</c> replaced by its value.</summary>
    private static string Fill(string template, params (string Name, object Value)[] values)
    {
        var text = values.Aggregate(
            template,
            (filled, value) => filled.Replace($"@{value.Name}@", Convert.ToString(value.Value, CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.DoesNotContain("@", text, StringComparison.Ordinal);
        return text;
    }

    private static FormUrlEncodedContent Form(params (string Name, string Value)[] fields) =>
        new(fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)));

    /// <summary>A POST as the client's postWithHeader sends it: JSON, the raw token in Authorization (SR:150-180); the body of a 200.</summary>
    private static async Task<string> PostAsync(HttpClient client, string token, string path, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>A GET as the client's getWithHeader sends it: the raw token in Authorization (SR:96-103); the body of a 200.</summary>
    private static async Task<string> GetAsync(HttpClient client, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>The round's MD5 as the database checked it, and the instant it opened in epoch milliseconds, by the database.</summary>
    private static async Task<(string Md5, long OpensAt)> RoundAsync(TestDatabase db, long roundId) =>
        (await db.ScalarAsync<string>($"SELECT md5 FROM game.sicbo_round WHERE id = {roundId}"),
         await db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM opens_at) * 1000)::bigint FROM game.sicbo_round WHERE id = {roundId}"));

    /// <summary>
    /// The calls on a host of their own: what Program.cs gives them (the database, the ledger, the calendar, the clock, the
    /// database door), an identity that knows the tokens it handed out, and nothing else.
    /// </summary>
    /// <param name="crowdReserve">When above 0, the crowd's names are split (Crowd:Uses) for that many names, with Sicbo's top racing <see cref="SicboVirtualTop.Racers"/> of them a day.</param>
    /// <param name="clock">The calls' clock; the system's when none.</param>
    private static async Task<WebApplication> StartAsync(
        TestDatabase db, IIdentityService identity, SicboRoom? room = null, bool virtualTable = false, bool virtualTop = true, int crowdReserve = 0, TimeProvider? clock = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services
            .AddMetrics()
            .AddSingleton(db.App)
            .AddSingleton<ILedgerAccounts>(db.Ledger)
            .AddSingleton(identity)
            // The cc30 REST reads its tokens as Sunwin's door does (the access token): the host's socket dialect registers it.
            .AddSingleton<ICc30Dialect, SunwinCc30Dialect>()
            .AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId))
            .AddSingleton(clock ?? TimeProvider.System)
            .AddSingleton<RealtimeMetrics>()
            .AddSingleton<DatabaseGate>()
            .AddSingleton<DatabaseWork>()
            .AddSingleton(room ?? new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId))
            .AddSicboRest()
            .AddCc30Rest();
        if (virtualTable)
        {
            // As Sicbo's bots register them (SicboBotHosting): the options, and the crowd names' split.
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [SicboBotOptions.EnabledKey] = "true",
                    [SicboBotOptions.VirtualTopEnabledKey] = virtualTop ? "true" : "false",
                })
                .AddInMemoryCollection(CrowdRacers(crowdReserve))
                .Build();
            builder.Services.AddSingleton(SicboBotOptions.FromConfiguration(configuration)).AddSingleton<CrowdTimeline>(CrowdUses.From(configuration));
        }

        var app = builder.Build();
        app.MapCc30Rest();
        app.MapSicboRest();
        await app.StartAsync(Ct);
        return app;
    }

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
