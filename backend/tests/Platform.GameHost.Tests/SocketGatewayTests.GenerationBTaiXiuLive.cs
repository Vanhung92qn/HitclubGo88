using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Dual;
using Platform.Protocol.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live's gen-B version (gid 2305) end to end on the real game host of a gen-B portal and a real database (Live L4b;
/// docs/cong/go88/HOP-DONG-LIVE.md §2, §7), on the Live socket in JSON: a page joins (15012, 15000) and sees the road; a fake Dealer opens a
/// round (15005); the page bets 1 000 on Tài (15002 <c>b</c> 1 000), is refused Xỉu beside it and a chip of the last round, and sees the
/// totals (15007) as another page does; after our close a bet is refused with nothing written; the Dealer gives 4-5-6 and the bettor
/// alone is told its 1 970 (15006 <c>wm</c>), the other page 0; the table after shows the same. The switch closed, a bet is refused
/// (cmd 1, 10005) with nothing written and every frame says <c>errC</c> 10005; a switch the host cannot read is closed, and one it
/// cannot read any more closes past its bound and opens once read; and a Sunwin host serves none of it, a tip neither.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short TaiXiuLiveGenB = 2305;
    private const string TaiXiuLiveGenBPlugin = "taixiu_live_gateway_plugin";
    private const string TaiXiuLiveMaintenanceWords = "Tài xỉu livestream đang bảo trì, vui lòng quay lại sau.";

    [Fact]
    public async Task Tai_Xiu_Live_gen_B_takes_a_bet_on_the_dealers_round_and_tells_its_win_to_its_bettor_alone()
    {
        // The drivers', the tables' and the narrator's loops on real time: this test moves no clock.
        await using var host = await GenerationBHostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var mirror = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(mirror, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>();

        // A road of three past rounds, the newest 6-6-6: the table's newest Dealer round, its result out.
        var past = DateTimeOffset.UtcNow.AddHours(-1);
        string[] road = ["123", "456", "666"];
        for (var i = 0; i < road.Length; i++)
        {
            await mirror.SettleFromHistoryAsync(TaiXiuLiveGenB, 1_000 + i, past.AddMinutes(i), road[i], null, null, null, false, past.AddMinutes(i), Ct);
        }

        await UntilLiveAsync(() => narrator.Open && narrator.LastTold is { View.Results.Count: 3 } told ? told : null);

        var bettor = await host.SignUpAsync("gbtxl01", "gbtxlshow1");
        var other = await host.SignUpAsync("gbtxl02", "gbtxlshow2");
        var (page, table) = await JoinTaiXiuLiveGenBAsync(host, bettor);
        using var bettorPage = page;
        var (watching, _) = await JoinTaiXiuLiveGenBAsync(host, other);
        using var otherPage = watching;

        Assert.Equal((1_002L, 3L, 0L), (table["sid"]!.GetValue<long>(), table["gS"]!.GetValue<long>(), table["errC"]!.GetValue<long>()));
        Assert.Equal((6L, 6L, 6L, 0L), (table["d1"]!.GetValue<long>(), table["d2"]!.GetValue<long>(), table["d3"]!.GetValue<long>(), table["wm"]!.GetValue<long>()));
        Assert.Equal(
            """[{"d1":1,"d2":2,"d3":3,"sid":1000},{"d1":4,"d2":5,"d3":6,"sid":1001},{"d1":6,"d2":6,"d3":6,"sid":1002}]""",
            table["htr"]!.ToJsonString());
        Assert.Equal("""[{"eid":1,"b":0,"bc":0,"v":0},{"eid":2,"b":0,"bc":0,"v":0}]""", table["bs"]!.ToJsonString());
        Assert.Equal((40L, 0L, "[]"), (table["mLC"]!.GetValue<long>(), table["tJpV"]!.GetValue<long>(), table["cH"]!.ToJsonString()));

        // A round: the Dealer opens it, ours is laid on it, the narrator tells it to both pages, counting down to the Dealer's close.
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        var start = await UntilGenerationBLiveAsync(page, 15005, frame => frame["rmTSed"]!.GetValue<long>() > 0);
        Assert.Equal((session, 0L), (start["sid"]!.GetValue<long>(), start["errC"]!.GetValue<long>()));
        Assert.InRange(start["tFB"]!.GetValue<long>(), 50_000, 60_000);
        Assert.InRange(start["rmTSed"]!.GetValue<long>(), 45_000, 60_000);
        Assert.Equal(session, (await UntilGenerationBLiveAsync(watching, 15005, frame => frame["rmTSed"]!.GetValue<long>() > 0))["sid"]!.GetValue<long>());

        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        Assert.Equal("""[{"eid":1,"b":1000,"v":1000,"bc":1}]""", (await UntilGenerationBLiveAsync(page, 15002))["bs"]!.ToJsonString());

        // Xỉu beside Tài: refused in words. A chip of the last round, sent as it closed: refused, silently (3001).
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 2));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3000, "Mỗi phiên chỉ được đặt Tài hoặc Xỉu.");
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session - 1, eid: 1));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3001, "Đã hết thời gian đặt cược.");
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {bettor.PlayerId}"));
        Assert.Equal(Grant - 1_000, await MainBalanceAsync(host, "gbtxl01"));

        // The totals, the same to every page, no one's own in them.
        var totals = await UntilGenerationBLiveAsync(watching, 15007, frame => frame["bs"]![0]!["v"]!.GetValue<long>() == 1_000);
        Assert.Equal("""[{"eid":1,"bc":1,"v":1000},{"eid":2,"bc":0,"v":0}]""", totals["bs"]!.ToJsonString());
        Assert.Equal(0L, totals["errC"]!.GetValue<long>());

        // Our close (the round moved back past it): a bet after it, by the server's clock, is refused with nothing written.
        var round = desk.TableOf(TaiXiuLiveGenB)!.Table.Round!;
        Assert.Equal(session, round.SessionId);
        await ShiftLiveRoundAsync(host, round.Id, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(TaiXiuLiveGenB)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), 3001, "Đã hết thời gian đặt cược.");
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {bettor.PlayerId}"));

        // 4-5-6 = 15, Tài: 1 000 comes back 1 970 (1.97, the stake in it). The bettor alone is told it.
        await feed.RevealAsync(TaiXiuLiveGenB, session, "456", Ct);
        var won = await UntilGenerationBLiveAsync(page, 15006);
        Assert.Equal(
            (4L, 5L, 6L, 1_970L, 0L),
            (won["d1"]!.GetValue<long>(), won["d2"]!.GetValue<long>(), won["d3"]!.GetValue<long>(), won["wm"]!.GetValue<long>(), won["errC"]!.GetValue<long>()));
        var seen = await UntilGenerationBLiveAsync(watching, 15006);
        Assert.Equal((4L, 0L), (seen["d1"]!.GetValue<long>(), seen["wm"]!.GetValue<long>()));
        Assert.Equal(Grant - 1_000 + 1_970, await MainBalanceAsync(host, "gbtxl01"));

        // The table after shows the round, its dice the road's last, and the same wm to the bettor alone.
        await SendTextAsync(page, TaiXiuLiveGenBFrame("""{"cmd":15000}"""));
        var after = await UntilGenerationBLiveAsync(page, 15000);
        Assert.Equal((session, 3L, 1_970L), (after["sid"]!.GetValue<long>(), after["gS"]!.GetValue<long>(), after["wm"]!.GetValue<long>()));
        Assert.Equal($$"""{"d1":4,"d2":5,"d3":6,"sid":{{session}}}""", after["htr"]!.AsArray()[^1]!.ToJsonString());
        Assert.Equal(1_000L, after["bs"]![0]!["b"]!.GetValue<long>());
        await SendTextAsync(watching, TaiXiuLiveGenBFrame("""{"cmd":15000}"""));
        Assert.Equal(0L, (await UntilGenerationBLiveAsync(watching, 15000))["wm"]!.GetValue<long>());

        // The room's chat, to both pages, the writer's too; "txl" is never told as the page's dice (TXLiveChatController.ts:111-115).
        await SendTextAsync(page, TaiXiuLiveGenBFrame("""{"cmd":15008,"mgs":"atxlb"}"""));
        foreach (var socket in new[] { page, watching })
        {
            var line = await UntilGenerationBLiveAsync(socket, 15008);
            Assert.Equal(("gbtxlshow1", "aTXLb", 0L), (line["fu"]!.GetValue<string>(), line["mgs"]!.GetValue<string>(), line["c"]!.GetValue<long>()));
            Assert.True(line["tst"]!.GetValue<long>() > 0);
        }

        await SendTextAsync(page, TaiXiuLiveGenBFrame("""{"cmd":15011}"""));
        Assert.Equal("""{"cmd":15011,"jpl":[]}""", (await UntilGenerationBLiveAsync(page, 15011)).ToJsonString());
    }

    [Fact]
    public async Task Tai_Xiu_Live_gen_B_with_its_switch_closed_refuses_a_bet_with_nothing_written_and_says_maintenance_in_every_frame()
    {
        await using var host = await GenerationBHostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>();
        await UntilLiveAsync(() => narrator.Open ? narrator : null);

        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(TaiXiuLiveGenB)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        var player = await host.SignUpAsync("gbtxl03", "gbtxlshow3");
        var before = await LedgerBalancesAsync(host, player.PlayerId);
        var (page, table) = await JoinTaiXiuLiveGenBAsync(host, player);
        using var socket = page;
        Assert.Equal((session, 2L, 0L), (table["sid"]!.GetValue<long>(), table["gS"]!.GetValue<long>(), table["errC"]!.GetValue<long>()));

        // The owner closes the game mid-round: every page is told, the page shows its maintenance (G T099/TXLiveController.ts:1388-1400).
        Assert.NotNull(await switches.SetAsync(TaiXiuLiveGenB, open: false, "the tests", "closed for the tests", Ct));
        await UntilGenerationBLiveAsync(page, 15007, frame => frame["errC"]!.GetValue<long>() == LiveGenerationBWire.Maintenance);

        // Ours still takes bets, the core would take this one: the switch refuses it, nothing sent.
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), LiveGenerationBWire.Maintenance, TaiXiuLiveMaintenanceWords);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(before, await LedgerBalancesAsync(host, player.PlayerId));

        await SendTextAsync(page, TaiXiuLiveGenBFrame("""{"cmd":15000}"""));
        Assert.Equal(TaiXiuLiveUnderMaintenance, $"[5,{(await UntilGenerationBLiveAsync(page, 15000)).ToJsonString()}]");

        // The Dealer's dice before our close (ours is refunded): told, under maintenance.
        await feed.RevealAsync(TaiXiuLiveGenB, session, "123", Ct);
        var finish = await UntilGenerationBLiveAsync(page, 15006);
        Assert.Equal((1L, LiveGenerationBWire.Maintenance), (finish["d1"]!.GetValue<long>(), finish["errC"]!.GetValue<long>()));

        // Open again: the next frame ends the maintenance, and the page asks for its table again.
        Assert.NotNull(await switches.SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        await UntilGenerationBLiveAsync(page, 15007, frame => frame["errC"]!.GetValue<long>() == 0);
    }

    [Fact]
    public async Task Tai_Xiu_Live_gen_B_on_a_host_that_cannot_read_its_switch_is_closed_and_refuses_a_bet_with_nothing_written()
    {
        await using var host = await GenerationBHostAsync(services: services => services
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IGameSwitches>(new UnreadableSwitches()));
        // Open in the database: the round driver reads it there, in its own statement, and lays ours on the Dealer's round.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(TaiXiuLiveGenB)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        var player = await host.SignUpAsync("gbtxl04", "gbtxlshow4");
        var (page, table) = await JoinTaiXiuLiveGenBAsync(host, player);
        using var socket = page;
        Assert.Equal(TaiXiuLiveUnderMaintenance, $"[5,{table.ToJsonString()}]");

        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), LiveGenerationBWire.Maintenance, TaiXiuLiveMaintenanceWords);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(Grant, await MainBalanceAsync(host, "gbtxl04"));
    }

    /// <summary>
    /// The switch read open, then reads that fail: the last answer stands for <see cref="GameSwitchCache.StaleAfter"/>, then the game is
    /// closed on this host — every page told the maintenance, a bet refused with nothing written (CLAUDE.md rule 16: the switch is the
    /// only gate of a bet on a round already open) — and the first read that answers opens it again, a bet taken.
    /// </summary>
    [Fact]
    public async Task Tai_Xiu_Live_gen_B_whose_switch_reads_fail_past_their_bound_says_maintenance_refuses_a_bet_and_serves_again_once_read()
    {
        var reads = new SwitchesThatFail();
        await using var host = await GenerationBHostAsync(services: services => services
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IGameSwitches>(reads));
        var switches = new GameSwitchStore(host.Db.App);
        reads.Store = switches;
        Assert.NotNull(await switches.SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>();
        await UntilLiveAsync(() => narrator.Open ? narrator : null);

        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(TaiXiuLiveGenB)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        var player = await host.SignUpAsync("gbtxl06", "gbtxlshow6");
        var before = await LedgerBalancesAsync(host, player.PlayerId);
        var (page, table) = await JoinTaiXiuLiveGenBAsync(host, player);
        using var socket = page;
        Assert.Equal((session, 2L, 0L), (table["sid"]!.GetValue<long>(), table["gS"]!.GetValue<long>(), table["errC"]!.GetValue<long>()));

        // The switch cannot be read any more (it is still open in the database): not closed at once — after the bound.
        var failing = Stopwatch.StartNew();
        reads.Failing = true;
        await UntilLiveAsync(() => narrator.Open ? null : narrator);
        Assert.True(failing.Elapsed >= GameSwitchCache.StaleAfter - TimeSpan.FromSeconds(1), $"closed after {failing.Elapsed}");
        await UntilGenerationBLiveAsync(page, 15007, frame => frame["errC"]!.GetValue<long>() == LiveGenerationBWire.Maintenance);

        // Ours still takes bets, the core would take this one: the switch nobody could read refuses it, nothing sent.
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), LiveGenerationBWire.Maintenance, TaiXiuLiveMaintenanceWords);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(before, await LedgerBalancesAsync(host, player.PlayerId));

        // Read again: the next frame ends the maintenance, and a bet is taken.
        reads.Failing = false;
        await UntilGenerationBLiveAsync(page, 15007, frame => frame["errC"]!.GetValue<long>() == 0);
        Assert.True(narrator.Open);
        await SendTextAsync(page, TaiXiuLiveGenBBet(1_000, session, eid: 1));
        Assert.Equal("""[{"eid":1,"b":1000,"v":1000,"bc":1}]""", (await UntilGenerationBLiveAsync(page, 15002))["bs"]!.ToJsonString());
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
    }

    /// <summary>
    /// The gen-B versions are no Dual games (ILiveGenerationBGame): a Sunwin host, their switches open, answers none of their commands on
    /// the Sunwin Live socket and writes nothing — the first answer is this test's own Dual game's, asked after them.
    /// </summary>
    [Fact]
    public async Task A_sunwin_host_serves_no_gen_B_live_game_even_open()
    {
        await using var host = await HostAsync(services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IDualGame>(new AnsweringGame());
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("gbtxl05", "gbtxlshow5");
        await using var page = await host.ConnectAsync("tx-live", player.Tokens.WsToken, json: true);
        await page.SendAsync(Frame(1, LiveWire.Zone, "", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = player.Tokens.Signature,
            ["pid"] = 4,
            ["subi"] = true,
        }));
        Assert.Equal("""[1,true]""", (await page.ReceiveAsync()).ToJsonString());
        // A Sunwin Live page's USER_INFO after [1,true] (SunwinSocketDialect.LoggedIn): then nothing until this test's game, asked after them.
        Assert.Equal(100L, (await page.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());

        foreach (var body in new[]
        {
            """{"cmd":15012,"iM":true}""", """{"cmd":15000}""", """{"cmd":15002,"b":1000,"sid":1,"aid":1,"eid":1}""", """{"cmd":15011}""",
            """{"cmd":15017,"eIds":[{"eId":1,"q":1}],"sid":1,"aid":1,"dN":"FAKE","dI":-2}""",
        })
        {
            await page.SendAsync(Frame(6, LiveWire.Zone, TaiXiuLiveGenBPlugin, JsonNode.Parse(body)!.AsObject()));
        }

        foreach (var body in new[]
        {
            """{"cmd":14012,"iM":true}""", """{"cmd":14000}""", """{"cmd":14002,"b":1000,"sid":1,"aid":1,"eid":5}""",
            """{"cmd":14010,"b":[{"eid":5,"v":1000}],"sid":1}""", """{"cmd":14016}""", """{"cmd":14011}""",
            """{"cmd":14017,"eIds":[{"eId":1,"q":1}],"sid":1,"aid":1,"dN":"FAKE","dI":-2}""",
        })
        {
            await page.SendAsync(Frame(6, LiveWire.Zone, XocDiaLiveGenBPlugin, JsonNode.Parse(body)!.AsObject()));
        }

        await page.SendAsync(Frame(6, LiveWire.Zone, AnsweringGame.Plugin, new JsonObject { ["cmd"] = AnsweringGame.Command }));
        Assert.Equal(AnsweringGame.Command, (await page.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id = {player.PlayerId}"));
    }

    /// <summary>The Live socket as the gen-B page opens a game on it: logged in, then 15012 and 15000 (G T099/TXLiveController.ts:313-331); its table.</summary>
    private static async Task<(WebSocket Page, JsonObject Table)> JoinTaiXiuLiveGenBAsync(GameHostOverDatabase host, SignedIn player)
    {
        var page = await ConnectJwtAsync(host, player.Tokens.WsToken, "/ws/live");
        await SendTextAsync(page, LiveLogIn.Replace("{0}", player.Tokens.Signature, StringComparison.Ordinal));
        Assert.Equal("[1,true]", await ReceiveTextAsync(page));
        await SendTextAsync(page, TaiXiuLiveGenBFrame("""{"cmd":15012,"iM":true}"""));
        await SendTextAsync(page, TaiXiuLiveGenBFrame("""{"cmd":15000}"""));
        return (page, await UntilGenerationBLiveAsync(page, 15000));
    }

    private static string TaiXiuLiveGenBFrame(string body) => $"""["6","MiniGame2","{TaiXiuLiveGenBPlugin}",{body}]""";

    private static string TaiXiuLiveGenBBet(long amount, long session, long eid) =>
        TaiXiuLiveGenBFrame($$"""{"cmd":15002,"b":{{amount}},"sid":{{session}},"aid":1,"eid":{{eid}}}""");

    private static void AssertRefusedGenB(JsonObject refusal, long code, string words) =>
        Assert.Equal((code, words), (refusal["c"]!.GetValue<long>(), refusal["mgs"]!.GetValue<string>()));

    /// <summary>
    /// The next frame <c>[5, {cmd, …}]</c> of command <paramref name="cmd"/> (and <paramref name="when"/>) on a gen-B Live socket, what is told
    /// meanwhile let by — within 200 frames and a minute.
    /// </summary>
    private static async Task<JsonObject> UntilGenerationBLiveAsync(WebSocket socket, long cmd, Func<JsonObject, bool>? when = null)
    {
        var seen = new List<string>();
        var waited = Stopwatch.StartNew();
        for (var frames = 0; frames < 200 && waited.Elapsed < TimeSpan.FromMinutes(1); frames++)
        {
            var text = await ReceiveTextAsync(socket);
            if (JsonNode.Parse(text) is JsonArray { Count: 2 } frame && frame[0]!.GetValue<long>() == 5 && frame[1] is JsonObject body
                && body["cmd"]?.GetValue<long>() == cmd && (when is null || when(body)))
            {
                return body;
            }

            seen.Add(text[..Math.Min(160, text.Length)]);
        }

        Assert.Fail($"No {cmd} in {seen.Count} frames, {waited.Elapsed.TotalSeconds:0} s: {string.Join(" | ", seen)}");
        return null!;
    }

    /// <summary>A switch store whose every read fails: the database out of reach for the host's reads, never for the round driver's own statement.</summary>
    private sealed class UnreadableSwitches : IGameSwitches
    {
        public Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken) =>
            Task.FromException<GameSwitchRow?>(new TimeoutException("The switches cannot be read."));
    }

    /// <summary>The switches as the database holds them — until a test says they cannot be read; before the store is given, none can.</summary>
    private sealed class SwitchesThatFail : IGameSwitches
    {
        private volatile GameSwitchStore? _store;
        private volatile bool _failing;

        public GameSwitchStore? Store { get => _store; set => _store = value; }

        public bool Failing { get => _failing; set => _failing = value; }

        public Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken) =>
            !Failing && Store is { } store
                ? store.ReadAsync(gameId, cancellationToken)
                : Task.FromException<GameSwitchRow?>(new TimeoutException("The switches cannot be read."));
    }

    /// <summary>A Dual game of this test's own on the live page's zone, answering its one command: the answer read after the gen-B commands.</summary>
    private sealed class AnsweringGame : IDualGame
    {
        public const string Plugin = "AnsweringLivestreamPlugin";

        public const long Command = 9_002;

        public long GameId => 9_002;

        public IReadOnlyList<string> Plugins { get; } = [Plugin];

        public IReadOnlyList<DualCommand> Commands { get; } =
            [new DualCommand(Plugin, Command, QueueClass.Ordered, null, RequiresLogin: true, new Answer())];

        private sealed class Answer : IZoneCommandHandler
        {
            public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
                Task.FromResult(request.Reply(DualFrames.Extension(Command, new JsonObject { ["cmd"] = Command })));
        }
    }
}
