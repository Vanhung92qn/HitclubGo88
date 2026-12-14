using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's gen-B version (gid 2306) end to end on the real game host of a gen-B portal and a real database (Live L4c;
/// docs/cong/go88/HOP-DONG-LIVE.md §3, §7), on the Live socket in JSON: two pages join (14012, 14000) and see the road in WHITE coins
/// (<c>d1</c>) and the room's count (<c>tTU</c>, 606); a fake Dealer opens a round (14005); the page bets 1 000 on 3 đỏ 1 trắng (14002) and
/// rebets 1 000 on Chẵn and 2 000 on 4 đỏ (14010, one request, answered as a bet); a rebet the page cannot send — a gate twice, an unknown
/// <c>eid</c>, a sum past 2^53 − 1 — and one past the balance (3000, never 3006: the page leaves the game on it) write nothing; the other page
/// sees the totals (14007) and the room's players (14016, <c>uid</c> as text); the Dealer gives 3 red coins (<c>d1</c> 1 white) and the
/// bettor alone is told its 3 940 (14006 <c>wm</c>: 3-1 pays 1:4, the stake in it, 2% of the win raked; Chẵn and 4 đỏ lose). The switch
/// closed, a bet and a rebet are refused (cmd 1, 10005) with nothing written.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short XocDiaLiveGenB = 2306;
    private const string XocDiaLiveGenBPlugin = "xocdia_live_gateway_plugin";
    private const string XocDiaLiveMaintenanceWords = "Xóc đĩa livestream đang bảo trì, vui lòng quay lại sau.";

    [Fact]
    public async Task Xoc_Dia_Live_gen_B_takes_a_bet_and_a_rebet_on_the_dealers_round_and_tells_its_win_to_its_bettor_alone()
    {
        // The drivers', the tables' and the narrator's loops on real time: this test moves no clock.
        await using var host = await GenerationBHostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var mirror = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(mirror, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>();

        // A road of three past rounds by their RED coins (the rules' result), the newest 1 red: the table's newest Dealer round, its result out.
        var past = DateTimeOffset.UtcNow.AddHours(-1);
        string[] road = ["4", "2", "1"];
        for (var i = 0; i < road.Length; i++)
        {
            await mirror.SettleFromHistoryAsync(XocDiaLiveGenB, 1_000 + i, past.AddMinutes(i), road[i], null, null, null, false, past.AddMinutes(i), Ct);
        }

        await UntilLiveAsync(() => narrator.Open && narrator.LastTold is { View.Results.Count: 3 } told ? told : null);

        var bettor = await host.SignUpAsync("gbxdl01", "gbxdlshow1");
        var other = await host.SignUpAsync("gbxdl02", "gbxdlshow2");
        var (page, table) = await JoinXocDiaLiveGenBAsync(host, bettor);
        using var bettorPage = page;

        // The page draws WHITE coins: d1 = 4 − the reds, on the table and its road.
        Assert.Equal((1_002L, 3L, 3L, 0L), (table["sid"]!.GetValue<long>(), table["gS"]!.GetValue<long>(), table["d1"]!.GetValue<long>(), table["errC"]!.GetValue<long>()));
        Assert.Equal("""[{"d1":0,"sid":1000},{"d1":2,"sid":1001},{"d1":3,"sid":1002}]""", table["htr"]!.ToJsonString());
        Assert.Equal(
            """[{"eid":0,"v":0,"b":0},{"eid":1,"v":0,"b":0},{"eid":2,"v":0,"b":0},{"eid":3,"v":0,"b":0},{"eid":4,"v":0,"b":0},{"eid":5,"v":0,"b":0},{"eid":6,"v":0,"b":0}]""",
            table["bs"]!.ToJsonString());
        Assert.Equal((1L, 40L, 0L, "[]"), (table["tTU"]!.GetValue<long>(), table["mLC"]!.GetValue<long>(), table["tJpV"]!.GetValue<long>(), table["cH"]!.ToJsonString()));

        // A second page: its table counts both, and the first is told the room's count (606, at most once a second).
        var (watching, seenTable) = await JoinXocDiaLiveGenBAsync(host, other);
        using var otherPage = watching;
        Assert.Equal(2L, seenTable["tTU"]!.GetValue<long>());
        await UntilGenerationBLiveAsync(page, 606, frame => frame["tTU"]!.GetValue<long>() == 2);

        // A round: the Dealer opens it, ours is laid on it, the narrator tells it to both pages, counting down to the Dealer's close.
        var session = feed.NextSessionId();
        await feed.OpenAsync(XocDiaLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        var start = await UntilGenerationBLiveAsync(page, 14005, frame => frame["rmTSed"]!.GetValue<long>() > 0);
        Assert.Equal((session, 0L), (start["sid"]!.GetValue<long>(), start["errC"]!.GetValue<long>()));
        Assert.InRange(start["tFB"]!.GetValue<long>(), 50_000, 60_000);
        Assert.Equal(session, (await UntilGenerationBLiveAsync(watching, 14005, frame => frame["rmTSed"]!.GetValue<long>() > 0))["sid"]!.GetValue<long>());

        // A chip of 1 000 on 3 đỏ 1 trắng (eid 1), then a rebet: 1 000 on Chẵn (eid 5) and 2 000 on 4 đỏ (eid 0), answered as a bet.
        await SendTextAsync(page, XocDiaLiveGenBFrame($$"""{"cmd":14002,"b":1000,"sid":{{session}},"aid":1,"eid":1}"""));
        Assert.Equal("""[{"eid":1,"b":1000,"v":1000}]""", (await UntilGenerationBLiveAsync(page, 14002))["bs"]!.ToJsonString());
        await SendTextAsync(page, XocDiaLiveGenBRebet(session, """[{"eid":5,"v":1000},{"eid":0,"v":2000}]"""));
        Assert.Equal(
            """[{"eid":0,"b":2000,"v":2000},{"eid":1,"b":1000,"v":1000},{"eid":5,"b":1000,"v":1000}]""",
            (await UntilGenerationBLiveAsync(page, 14002))["bs"]!.ToJsonString());
        Assert.Equal(3L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {bettor.PlayerId}"));
        Assert.Equal(Grant - 4_000, await MainBalanceAsync(host, "gbxdl01"));

        // Rebets the page cannot send — a gate twice (the core would merge it), an eid of no gate, a sum past 2^53 − 1 — refused silently
        // (3001); one past the balance in the page's words, 3000; one of another round, late. Nothing written.
        await SendTextAsync(page, XocDiaLiveGenBRebet(session, """[{"eid":2,"v":1000},{"eid":2,"v":1000}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3001, "");
        await SendTextAsync(page, XocDiaLiveGenBRebet(session, """[{"eid":7,"v":1000}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3001, "");
        await SendTextAsync(page, XocDiaLiveGenBRebet(session, """[{"eid":3,"v":9007199254740991},{"eid":4,"v":1}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3001, "");
        await SendTextAsync(page, XocDiaLiveGenBRebet(session, """[{"eid":3,"v":10000000}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3000, "Bạn không đủ số dư");
        await SendTextAsync(page, XocDiaLiveGenBRebet(session - 1, """[{"eid":3,"v":1000},{"eid":4,"v":1000}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3001, "Đã hết thời gian đặt cược.");
        Assert.Equal(3L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {bettor.PlayerId}"));
        Assert.Equal(Grant - 4_000, await MainBalanceAsync(host, "gbxdl01"));

        // The totals, the same to every page, no one's own in them, with the room's count.
        var totals = await UntilGenerationBLiveAsync(
            watching, 14007, frame => frame["bs"]![0]!["v"]!.GetValue<long>() == 2_000 && frame["bs"]![1]!["v"]!.GetValue<long>() == 1_000
                && frame["bs"]![5]!["v"]!.GetValue<long>() == 1_000);
        Assert.Equal(
            """[{"eid":0,"v":2000},{"eid":1,"v":1000},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":1000},{"eid":6,"v":0}]""",
            totals["bs"]!.ToJsonString());
        Assert.Equal((2L, 0L), (totals["tTU"]!.GetValue<long>(), totals["errC"]!.GetValue<long>()));

        // The room's players: each once, its id as text, no one's money.
        await SendTextAsync(watching, XocDiaLiveGenBFrame("""{"cmd":14016}"""));
        var players = new[] { (bettor.PlayerId, "gbxdlshow1"), (other.PlayerId, "gbxdlshow2") }.OrderBy(player => player.PlayerId);
        Assert.Equal(
            "[" + string.Join(",", players.Select(player => string.Create(
                CultureInfo.InvariantCulture, $$"""{"uid":"{{player.PlayerId}}","m":0,"a":"","dn":"{{player.Item2}}"}"""))) + "]",
            (await UntilGenerationBLiveAsync(watching, 14016))["ps"]!.ToJsonString());

        // Our close (the round moved back past it), then the Dealer's 3 red coins: d1 1 white. 3-1 pays 1 000 back 3 940 (1:4, the stake in it,
        // 2% of the 3 000 won raked); Chẵn and 4 đỏ lose. The bettor alone is told it.
        var round = desk.TableOf(XocDiaLiveGenB)!.Table.Round!;
        Assert.Equal(session, round.SessionId);
        await ShiftLiveRoundAsync(host, round.Id, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(XocDiaLiveGenB)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await feed.RevealAsync(XocDiaLiveGenB, session, "3", Ct);
        var won = await UntilGenerationBLiveAsync(page, 14006);
        Assert.Equal(
            (1L, session, 3_940L, 0L),
            (won["d1"]!.GetValue<long>(), won["sid"]!.GetValue<long>(), won["wm"]!.GetValue<long>(), won["errC"]!.GetValue<long>()));
        var seen = await UntilGenerationBLiveAsync(watching, 14006);
        Assert.Equal((1L, 0L), (seen["d1"]!.GetValue<long>(), seen["wm"]!.GetValue<long>()));
        Assert.Equal(Grant - 4_000 + 3_940, await MainBalanceAsync(host, "gbxdl01"));

        // The table after shows the round, its coins the road's last, and what the bettor held.
        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14000}"""));
        var after = await UntilGenerationBLiveAsync(page, 14000);
        Assert.Equal((session, 3L, 1L), (after["sid"]!.GetValue<long>(), after["gS"]!.GetValue<long>(), after["d1"]!.GetValue<long>()));
        Assert.Equal($$"""{"d1":1,"sid":{{session}}}""", after["htr"]!.AsArray()[^1]!.ToJsonString());
        Assert.Equal((2_000L, 1_000L, 1_000L), (after["bs"]![0]!["b"]!.GetValue<long>(), after["bs"]![1]!["b"]!.GetValue<long>(), after["bs"]![5]!["b"]!.GetValue<long>()));

        // The room's chat, to both pages, the writer's too, as written.
        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14008,"mgs":"atxlb"}"""));
        foreach (var socket in new[] { page, watching })
        {
            var line = await UntilGenerationBLiveAsync(socket, 14008);
            Assert.Equal(("gbxdlshow1", "atxlb", 0L), (line["fu"]!.GetValue<string>(), line["mgs"]!.GetValue<string>(), line["c"]!.GetValue<long>()));
            Assert.True(line["tst"]!.GetValue<long>() > 0);
        }

        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14011}"""));
        Assert.Equal("""{"cmd":14011,"jpl":[]}""", (await UntilGenerationBLiveAsync(page, 14011)).ToJsonString());
    }

    [Fact]
    public async Task Xoc_Dia_Live_gen_B_with_its_switch_closed_refuses_a_bet_and_a_rebet_with_nothing_written()
    {
        await using var host = await GenerationBHostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(XocDiaLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>();
        await UntilLiveAsync(() => narrator.Open ? narrator : null);

        var session = feed.NextSessionId();
        await feed.OpenAsync(XocDiaLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(XocDiaLiveGenB)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        var player = await host.SignUpAsync("gbxdl03", "gbxdlshow3");
        var before = await LedgerBalancesAsync(host, player.PlayerId);
        var (page, table) = await JoinXocDiaLiveGenBAsync(host, player);
        using var socket = page;
        Assert.Equal((session, 2L, 0L), (table["sid"]!.GetValue<long>(), table["gS"]!.GetValue<long>(), table["errC"]!.GetValue<long>()));

        // The owner closes the game mid-round: every page is told, the page shows its maintenance (T774/XDLiveController.ts:1850-1871).
        Assert.NotNull(await switches.SetAsync(XocDiaLiveGenB, open: false, "the tests", "closed for the tests", Ct));
        await UntilGenerationBLiveAsync(page, 14007, frame => frame["errC"]!.GetValue<long>() == LiveGenerationBWire.Maintenance);

        // Ours still takes bets, the core would take these: the switch refuses them, nothing sent.
        await SendTextAsync(page, XocDiaLiveGenBFrame($$"""{"cmd":14002,"b":1000,"sid":{{session}},"aid":1,"eid":5}"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), LiveGenerationBWire.Maintenance, XocDiaLiveMaintenanceWords);
        await SendTextAsync(page, XocDiaLiveGenBRebet(session, """[{"eid":5,"v":1000},{"eid":0,"v":1000}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), LiveGenerationBWire.Maintenance, XocDiaLiveMaintenanceWords);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(before, await LedgerBalancesAsync(host, player.PlayerId));

        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14000}"""));
        Assert.Equal(XocDiaLiveUnderMaintenance, $"[5,{(await UntilGenerationBLiveAsync(page, 14000)).ToJsonString()}]");
    }

    /// <summary>The Live socket as the gen-B page opens the game on it: logged in, then 14012 and 14000 (T774/XDLiveController.ts); its table.</summary>
    private static async Task<(WebSocket Page, JsonObject Table)> JoinXocDiaLiveGenBAsync(GameHostOverDatabase host, SignedIn player)
    {
        var page = await ConnectJwtAsync(host, player.Tokens.WsToken, "/ws/live");
        await SendTextAsync(page, LiveLogIn.Replace("{0}", player.Tokens.Signature, StringComparison.Ordinal));
        Assert.Equal("[1,true]", await ReceiveTextAsync(page));
        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14012,"iM":true}"""));
        await SendTextAsync(page, XocDiaLiveGenBFrame("""{"cmd":14000}"""));
        return (page, await UntilGenerationBLiveAsync(page, 14000));
    }

    private static string XocDiaLiveGenBFrame(string body) => $"""["6","MiniGame2","{XocDiaLiveGenBPlugin}",{body}]""";

    private static string XocDiaLiveGenBRebet(long session, string lines) =>
        XocDiaLiveGenBFrame($$"""{"cmd":14010,"b":{{lines}},"sid":{{session}}}""");
}
