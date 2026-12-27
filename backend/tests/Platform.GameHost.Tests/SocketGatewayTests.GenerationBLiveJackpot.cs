using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Identity;

namespace Platform.GameHost.Tests;

/// <summary>
/// The jackpots of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 end to end on the real gen-B host and a real database (docs/THIET-KE-HU.md §13.10;
/// docs/cong/go88/HOP-DONG-LIVE.md): the pool on the page's table and on the lobby's 10000; an admin's ask on a gate a player holds pops with
/// the Dealer's result — the gate and the pool left told to every page, the share to its winner alone, its gold in the ledger before the
/// round's own winnings; the next result pops nothing; and the history lists the pop as the client's cells read it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const long LiveJackpotSeed = 50_000_000;

    [Fact]
    public async Task Tai_Xiu_Live_gen_B_pops_its_jackpot_when_the_admin_asks_and_pays_the_player_on_the_gate()
    {
        await using var host = await LiveJackpotHostAsync(TaiXiuLiveGenB);
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>();
        var feed = await LiveRoadAsync(host, TaiXiuLiveGenB, ["123", "666"], () => narrator.Open && narrator.LastTold is { View.Results.Count: 2, Jackpot: > 0 });
        var bettor = await host.SignUpAsync("gbtxlj1", "gbtxljshow1");
        var other = await host.SignUpAsync("gbtxlj2", "gbtxljshow2");
        var (page, table) = await JoinTaiXiuLiveGenBAsync(host, bettor);
        using var bettorPage = page;
        var (watching, _) = await JoinTaiXiuLiveGenBAsync(host, other);
        using var otherPage = watching;
        Assert.Equal(LiveJackpotSeed, table["tJpV"]!.GetValue<long>());

        // The lobby's meter and the tile's road: the dice totals, oldest first, on the gid the lobby knows the game by.
        using (var lobby = await GenerationBMiniAsync(host, other))
        {
            Assert.Equal((LiveJackpotSeed, 0L, "[6,18]"), await LobbyJackpotRowAsync(lobby, 10110));
        }

        var session = await OpenLiveRoundAsync(host, feed, TaiXiuLiveGenB);
        Assert.Equal(session, await AskLiveJackpotAsync(host, TaiXiuLiveGenB, gate: 1));
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        await UntilGenerationBLiveAsync(page, 15002);
        await RevealLiveRoundAsync(host, feed, TaiXiuLiveGenB, session, "456");

        // The whole pool to the only one on Tài — 1 % of its 1 000 in it —, beside the 1 970 its bet won; the pool left is the seed.
        var popped = await UntilGenerationBLiveAsync(page, 15006);
        Assert.Equal(
            (1_970L, true, LiveJackpotSeed + 10, LiveJackpotSeed),
            (popped["wm"]!.GetValue<long>(), popped["iJp"]!.GetValue<bool>(), popped["jpV"]!.GetValue<long>(), popped["tJpV"]!.GetValue<long>()));
        var seen = await UntilGenerationBLiveAsync(watching, 15006);
        Assert.Equal(
            (0L, true, 0L, LiveJackpotSeed),
            (seen["wm"]!.GetValue<long>(), seen["iJp"]!.GetValue<bool>(), seen["jpV"]!.GetValue<long>(), seen["tJpV"]!.GetValue<long>()));
        Assert.Equal(Grant - 1_000 + 1_970 + LiveJackpotSeed + 10, await MainBalanceAsync(host, "gbtxlj1"));
        Assert.Equal(Grant, await MainBalanceAsync(host, "gbtxlj2"));
        await AssertPopPaidBeforeItsRoundSettledAsync(host);

        await SendTextAsync(watching, TaiXiuLiveGenBFrame("""{"cmd":15011}"""));
        var line = Assert.Single((await UntilGenerationBLiveAsync(watching, 15011))["jpl"]!.AsArray())!;
        Assert.Equal(
            (session, 1L, 1_000L, LiveJackpotSeed + 10, $$"""[{"u":"gbtxljshow1","jpV":{{LiveJackpotSeed + 10}},"tB":1000}]"""),
            (line["sid"]!.GetValue<long>(), line["eid"]!.GetValue<long>(), line["tB"]!.GetValue<long>(), line["tJpV"]!.GetValue<long>(), line["us"]!.ToJsonString()));
        Assert.Matches("^[0-9]{2}/[0-9]{2}/[0-9]{4} [0-9]{2}:[0-9]{2}:[0-9]{2}$", line["T"]!.GetValue<string>());

        // The next round, nothing asked: its result pops nothing, and the pool has grown by it.
        session = await OpenLiveRoundAsync(host, feed, TaiXiuLiveGenB);
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        await UntilGenerationBLiveAsync(page, 15002);
        await RevealLiveRoundAsync(host, feed, TaiXiuLiveGenB, session, "111");
        var plain = await UntilGenerationBLiveAsync(page, 15006, frame => frame["d1"]!.GetValue<long>() == 1);
        Assert.Equal((false, 0L, LiveJackpotSeed + 10), (plain["iJp"]!.GetValue<bool>(), plain["jpV"]!.GetValue<long>(), plain["tJpV"]!.GetValue<long>()));
    }

    [Fact]
    public async Task Xoc_Dia_Live_gen_B_pops_its_jackpot_on_the_gate_asked_whatever_the_result()
    {
        await using var host = await LiveJackpotHostAsync(XocDiaLiveGenB);
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>();
        var feed = await LiveRoadAsync(host, XocDiaLiveGenB, ["4", "1"], () => narrator.Open && narrator.LastTold is { View.Results.Count: 2, Jackpot: > 0 });
        var bettor = await host.SignUpAsync("gbxdlj1", "gbxdljshow1");
        var (page, table) = await JoinXocDiaLiveGenBAsync(host, bettor);
        using var bettorPage = page;
        Assert.Equal(LiveJackpotSeed, table["tJpV"]!.GetValue<long>());
        using (var lobby = await GenerationBMiniAsync(host, bettor))
        {
            // The road by WHITE coins: 4 red are 0, 1 red is 3.
            Assert.Equal((LiveJackpotSeed, 0L, "[0,3]"), await LobbyJackpotRowAsync(lobby, 10109));
        }

        // Asked on Lẻ (gate 2 of the rules, eid 6), the coins come even: the bet loses, and the pop pays it all the same.
        var session = await OpenLiveRoundAsync(host, feed, XocDiaLiveGenB);
        Assert.Equal(session, await AskLiveJackpotAsync(host, XocDiaLiveGenB, gate: 2));
        await SendTextAsync(page, XocDiaLiveGenBFrame($$"""{"cmd":14002,"b":2000,"sid":{{session}},"aid":1,"eid":6}"""));
        await UntilGenerationBLiveAsync(page, 14002);
        await RevealLiveRoundAsync(host, feed, XocDiaLiveGenB, session, "2");
        var popped = await UntilGenerationBLiveAsync(page, 14006);
        Assert.Equal(
            (0L, true, 6L, LiveJackpotSeed + 10, LiveJackpotSeed),
            (popped["wm"]!.GetValue<long>(), popped["iJp"]!.GetValue<bool>(), popped["jPEI"]!.GetValue<long>(), popped["jpV"]!.GetValue<long>(), popped["tJpV"]!.GetValue<long>()));
        Assert.Equal(Grant - 2_000 + LiveJackpotSeed + 10, await MainBalanceAsync(host, "gbxdlj1"));
        await AssertPopPaidBeforeItsRoundSettledAsync(host);

        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14011}"""));
        var history = await UntilGenerationBLiveAsync(page, 14011);
        var line = Assert.Single(history["jpl"]!.AsArray())!;
        Assert.Equal(
            (session, 6L, LiveJackpotSeed + 10, $$"""[{"u":"gbxdljshow1","jpV":{{LiveJackpotSeed + 10}}}]"""),
            (line["sid"]!.GetValue<long>(), line["eid"]!.GetValue<long>(), line["tJpV"]!.GetValue<long>(), line["us"]!.ToJsonString()));
        Assert.Equal("""[{"0":0,"1":0,"2":0,"3":0,"4":0,"5":0,"6":100}]""", history["jpPOIs"]!.ToJsonString());

        // The next result names no gate.
        session = await OpenLiveRoundAsync(host, feed, XocDiaLiveGenB);
        await RevealLiveRoundAsync(host, feed, XocDiaLiveGenB, session, "4");
        var plain = await UntilGenerationBLiveAsync(page, 14006, frame => frame["sid"]!.GetValue<long>() == session);
        Assert.Equal((false, 0L, LiveJackpotSeed), (plain["iJp"]!.GetValue<bool>(), plain["jpV"]!.GetValue<long>(), plain["tJpV"]!.GetValue<long>()));
        Assert.False(plain.ContainsKey("jPEI"));
    }

    /// <summary>The source tells its own jackpot (V812): the pages and the lobby show that one, and the history its pops, with nobody's share.</summary>
    [Fact]
    public async Task Xoc_Dia_Live_gen_B_shows_the_sources_jackpot_and_its_pops_while_the_source_tells_them()
    {
        await using var host = await LiveJackpotHostAsync(XocDiaLiveGenB);
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>();
        var source = new LiveSourceJackpotStore(host.Db.App);
        await source.RecordAsync(new LiveSourcePop(XocDiaLiveGenB, 900, 6, LiveSourceGates.GateOf(XocDiaLiveGenB, 6), 777_000_000, "13:05 27-12"), Ct);
        await source.RecordAsync(new LiveSourcePop(XocDiaLiveGenB, 901, 8, null, 5), Ct);
        var feed = await LiveRoadAsync(host, XocDiaLiveGenB, ["4", "1"], () => narrator.Open && narrator.LastTold is { View.Results.Count: 2, Jackpot: > 0 });
        var (page, table) = await JoinXocDiaLiveGenBAsync(host, await host.SignUpAsync("gbxdlj2", "gbxdljshow2"));
        using var watching = page;
        Assert.Equal(LiveJackpotSeed, table["tJpV"]!.GetValue<long>());

        var session = await OpenLiveRoundAsync(host, feed, XocDiaLiveGenB);
        await new LiveRoundStore(host.Db.App).RecordJackpotAsync(XocDiaLiveGenB, session, new LiveJackpotSighting(Amount: 654_321_000, AmountAtResult: 654_400_000), Ct);
        await RevealLiveRoundAsync(host, feed, XocDiaLiveGenB, session, "2");
        var told = await UntilGenerationBLiveAsync(page, 14006);
        Assert.Equal((false, 654_400_000L), (told["iJp"]!.GetValue<bool>(), told["tJpV"]!.GetValue<long>()));
        using (var lobby = await GenerationBMiniAsync(host, await host.SignUpAsync("gbxdlj3", "gbxdljshow3")))
        {
            Assert.Equal(654_400_000L, (await LobbyJackpotRowAsync(lobby, 10109)).Pool);
        }

        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14011}"""));
        var line = Assert.Single((await UntilGenerationBLiveAsync(page, 14011))["jpl"]!.AsArray())!;
        Assert.Equal(
            (900L, 6L, 777_000_000L, "[]", "13:05 27-12"),
            (line["sid"]!.GetValue<long>(), line["eid"]!.GetValue<long>(), line["tJpV"]!.GetValue<long>(), line["us"]!.ToJsonString(), line["T"]!.GetValue<string>()));
    }

    /// <summary>
    /// The source's jackpot pops (V813): told with the result, each player's part of it — the jackpot as the round before left it — comes in
    /// its result; told only once the round has settled, the result says nothing of it, and the room's own line does. Each paid once.
    /// </summary>
    [Fact]
    public async Task Xoc_Dia_Live_gen_B_shares_the_sources_pop_with_the_result_that_tells_it_and_by_a_line_of_the_room_when_none_did()
    {
        const long pool = 900_000_000;
        await using var host = await LiveJackpotHostAsync(XocDiaLiveGenB);
        await using (var start = host.Db.Admin.CreateCommand($"UPDATE game.live_source_pay SET since = now() - interval '1 hour' WHERE game_id = {XocDiaLiveGenB}"))
        {
            Assert.Equal(1, await start.ExecuteNonQueryAsync(Ct));
        }

        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>();
        var (mirror, source) = (new LiveRoundStore(host.Db.App), new LiveSourceJackpotStore(host.Db.App));
        var feed = await LiveRoadAsync(host, XocDiaLiveGenB, ["4", "1"], () => narrator.Open && narrator.LastTold is { View.Results.Count: 2, Jackpot: > 0 });
        var (page, _) = await JoinXocDiaLiveGenBAsync(host, await host.SignUpAsync("gbxdlj4", "gbxdljshow4"));
        using var first = page;
        var (other, _) = await JoinXocDiaLiveGenBAsync(host, await host.SignUpAsync("gbxdlj5", "gbxdljshow5"));
        using var second = other;

        var session = await OpenLiveRoundAsync(host, feed, XocDiaLiveGenB);
        await mirror.RecordJackpotAsync(XocDiaLiveGenB, session, new LiveJackpotSighting(Amount: pool - 5_000, AmountAtResult: pool), Ct);
        await RevealLiveRoundAsync(host, feed, XocDiaLiveGenB, session, "1");
        await UntilGenerationBLiveAsync(page, 14006);

        // 2,000 and 3,000 on Chẵn, the gate the source pops: two parts of five, and three.
        session = await OpenLiveRoundAsync(host, feed, XocDiaLiveGenB, session + 1);
        await SendTextAsync(page, XocDiaLiveGenBFrame($$"""{"cmd":14002,"b":2000,"sid":{{session}},"aid":1,"eid":5}"""));
        await UntilGenerationBLiveAsync(page, 14002);
        await SendTextAsync(other, XocDiaLiveGenBFrame($$"""{"cmd":14002,"b":3000,"sid":{{session}},"aid":1,"eid":5}"""));
        await UntilGenerationBLiveAsync(other, 14002);
        await source.RecordAsync(new LiveSourcePop(XocDiaLiveGenB, session, 5, LiveSourceGates.GateOf(XocDiaLiveGenB, 5), null), Ct);
        await mirror.RecordJackpotAsync(XocDiaLiveGenB, session, new LiveJackpotSighting(Amount: pool + 7_000, AmountAtResult: 10_000_000), Ct);
        await RevealLiveRoundAsync(host, feed, XocDiaLiveGenB, session, "2");
        var balances = new Dictionary<string, long>();
        foreach (var (socket, name, stake, share) in new[] { (page, "gbxdlj4", 2_000L, pool / 5 * 2), (other, "gbxdlj5", 3_000L, pool / 5 * 3) })
        {
            var popped = await UntilGenerationBLiveAsync(socket, 14006, frame => frame["sid"]!.GetValue<long>() == session);
            Assert.Equal(
                (true, 5L, share, 10_000_000L),
                (popped["iJp"]!.GetValue<bool>(), popped["jPEI"]!.GetValue<long>(), popped["jpV"]!.GetValue<long>(), popped["tJpV"]!.GetValue<long>()));
            Assert.Equal(Grant - stake + popped["wm"]!.GetValue<long>() + share, balances[name] = await MainBalanceAsync(host, name));
        }

        await AssertPopPaidBeforeItsRoundSettledAsync(host);

        // The source's history, minutes behind, says the same; the page's lists who took what of it here.
        await source.RecordAsync(new LiveSourcePop(XocDiaLiveGenB, session, 5, LiveSourceGates.GateOf(XocDiaLiveGenB, 5), pool, "13:43 27-12"), Ct);
        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14011}"""));
        var line = Assert.Single((await UntilGenerationBLiveAsync(page, 14011))["jpl"]!.AsArray())!;
        Assert.Equal(
            (session, 5L, pool, """[{"u":"gbxdljshow5","jpV":540000000},{"u":"gbxdljshow4","jpV":360000000}]"""),
            (line["sid"]!.GetValue<long>(), line["eid"]!.GetValue<long>(), line["tJpV"]!.GetValue<long>(), line["us"]!.ToJsonString()));

        // A pop the result did not tell: nothing in the frame, then the history, the money, and the room's line.
        session = await OpenLiveRoundAsync(host, feed, XocDiaLiveGenB, session + 1);
        await SendTextAsync(page, XocDiaLiveGenBFrame($$"""{"cmd":14002,"b":2000,"sid":{{session}},"aid":1,"eid":6}"""));
        await UntilGenerationBLiveAsync(page, 14002);
        await RevealLiveRoundAsync(host, feed, XocDiaLiveGenB, session, "2");
        var plain = await UntilGenerationBLiveAsync(page, 14006, frame => frame["sid"]!.GetValue<long>() == session);
        Assert.Equal((false, 0L), (plain["iJp"]!.GetValue<bool>(), plain["jpV"]!.GetValue<long>()));
        Assert.Equal(balances["gbxdlj4"] - 2_000, await MainBalanceAsync(host, "gbxdlj4"));
        await source.RecordAsync(new LiveSourcePop(XocDiaLiveGenB, session, 6, LiveSourceGates.GateOf(XocDiaLiveGenB, 6), 8_000_000, "13:45 27-12"), Ct);
        foreach (var socket in new[] { page, other })
        {
            var told = await UntilGenerationBLiveAsync(socket, 14008);
            Assert.Equal((1L, $"Nổ hũ phiên #{session} cửa Lẻ: gbxdljshow4 nhận 8.000.000"), (told["c"]!.GetValue<long>(), told["mgs"]!.GetValue<string>()));
        }

        Assert.Equal(balances["gbxdlj4"] - 2_000 + 8_000_000, await MainBalanceAsync(host, "gbxdlj4"));
        Assert.Equal(balances["gbxdlj5"], await MainBalanceAsync(host, "gbxdlj5"));
        Assert.Equal(2L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
    }

    /// <summary>A gen-B host on real time whose <paramref name="game"/> runs its jackpot — sign-up closed, as the lab has it —, no guests; the game open.</summary>
    private async Task<GameHostOverDatabase> LiveJackpotHostAsync(short game)
    {
        var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { [JackpotSwitch.EnabledKey(game)] = "true", [IdentityOptions.RegistrationOpenKey] = "false" },
            services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(game, open: true, "the tests", "open for the tests", Ct));
        return host;
    }

    /// <summary>A Dealer with a road of past rounds, once the narrator has told them.</summary>
    private static async Task<LiveFakeFeed> LiveRoadAsync(GameHostOverDatabase host, short game, string[] road, Func<bool> told)
    {
        var mirror = new LiveRoundStore(host.Db.App);
        var past = DateTimeOffset.UtcNow.AddHours(-1);
        for (var i = 0; i < road.Length; i++)
        {
            await mirror.SettleFromHistoryAsync(game, 1_000 + i, past.AddMinutes(i), road[i], null, null, null, false, past.AddMinutes(i), Ct);
        }

        await UntilLiveAsync(() => told() ? road : null);
        return new LiveFakeFeed(mirror, TimeProvider.System);
    }

    /// <summary>The Dealer's next round, ours open on it: <paramref name="next"/>, or one of the feed's own numbers.</summary>
    private static async Task<long> OpenLiveRoundAsync(GameHostOverDatabase host, LiveFakeFeed feed, short game, long? next = null)
    {
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = next ?? feed.NextSessionId();
        await feed.OpenAsync(game, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(game)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);
        return session;
    }

    /// <summary>Our round closed (moved back past its close), then the Dealer's result.</summary>
    private static async Task RevealLiveRoundAsync(GameHostOverDatabase host, LiveFakeFeed feed, short game, long session, string raw)
    {
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var round = desk.TableOf(game)!.Table.Round!;
        await ShiftLiveRoundAsync(host, round.Id, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(game)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await feed.RevealAsync(game, session, raw, Ct);
    }

    /// <summary>The admin's ask, through the game's own function: the Dealer's round it stands on.</summary>
    private static Task<long> AskLiveJackpotAsync(GameHostOverDatabase host, short game, int gate) => host.Db.ScalarAsync<long>(
        $"SELECT (game.admin_ask_live_jackpot({game}::smallint, {gate}::smallint, 'admin:tests', NULL) ->> 'gn')::bigint");

    /// <summary>One pop, paid once, its transfer posted before the settlement of the round it popped in.</summary>
    private static async Task AssertPopPaidBeforeItsRoundSettledAsync(GameHostOverDatabase host) => Assert.True(await host.Db.ScalarAsync<bool>(
        $"""
        SELECT count(*) = 1 AND bool_and(paid.id < settled.id)
          FROM game.jackpot_pop AS p
          JOIN ledger.transaction AS paid ON paid.reference_kind = {LedgerReferenceKind.JackpotPop} AND paid.reference_id = p.id
          JOIN ledger.transaction AS settled ON settled.idempotency_key = 'live:settle:' || p.round_id
        """));

    /// <summary>The lobby's 10000 after its 10001: the row of <paramref name="gid"/>, its pool, its bet and its road.</summary>
    private static async Task<(long Pool, long Bet, string Road)> LobbyJackpotRowAsync(WebSocket lobby, long gid)
    {
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        var rows = JsonNode.Parse(await ReceiveLobbyJackpotsAsync(lobby))![1]!["Js"]!.AsArray();
        var row = Assert.Single(rows, row => row!["gid"]!.GetValue<long>() == gid)!;
        return (row["J"]!.GetValue<long>(), row["b"]!.GetValue<long>(), row["lRs"]!.ToJsonString());
    }
}
