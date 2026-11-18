using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Protocol.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live end to end on the real game host and a real database (docs/THIET-KE-TAI-XIU-LIVE.md §8, G2), in JSON and in MessagePack: a
/// page logs in on /ws/tx-live and joins (1950 with the road of 120 past rounds), a fake Dealer opens a round, the narrator tells it (1955),
/// the page bets (1952), is refused the other side of a pair, bets again (1953), sees the totals (1957); our round closes, the Dealer gives
/// 4-5-6, the page is told its win and its gold (1956) and finds it in its history (1954) and the analytics (1965); a Dealer whose result
/// comes before our close has our round refunded (1956 + 1964); a second page joining mid-round sees what it holds; a tip in real coins
/// (1961) is answered with the gold left, told to the room as a TIP line and heads the tip board (1960); the reconciliation is clean. The
/// game is the lane's own, registered by its one line of LiveGameCatalog.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short TaiXiuLive = LiveWire.TaiXiuGameId;

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Tai_Xiu_Live_is_bet_settled_refunded_and_joined_mid_round_on_the_dealers_rounds(bool json)
    {
        // The drivers', the tables' and the narrator's loops on real time: this test moves no clock.
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLive, open: true, "the tests", "open for the tests", Ct));
        var mirror = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(mirror, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();

        // The road the client needs (28 at least, never exactly 100): 120 past rounds, as the feed backfills a history.
        var history = DateTimeOffset.UtcNow.AddHours(-3);
        for (var i = 0; i < 120; i++)
        {
            await mirror.SettleFromHistoryAsync(
                TaiXiuLive, 1_000 + i, history.AddMinutes(i), $"{(i % 6) + 1}{((i / 6) % 6) + 1}{((i / 36) % 6) + 1}", null, null, null, false, history.AddMinutes(i), Ct);
        }

        await UntilLiveAsync(() => desk.TableOf(TaiXiuLive) is { Results.Count: 120 } view ? view : null);

        var player = await host.SignUpAsync("txlive01", "txliveshow1");
        var uid = await host.Db.ScalarAsync<long>("SELECT id FROM identity.player WHERE username = 'txlive01'");
        await using var page = await host.ConnectAsync("tx-live", player.Tokens.WsToken, json);
        await LiveLogInAsync(page, player.Tokens.Signature);

        // Another player at the table, who bets nothing: what the first is paid never reaches it.
        var watcher = await host.SignUpAsync("txlive02", "txliveshow2");
        await using var watching = await host.ConnectAsync("tx-live", watcher.Tokens.WsToken, json);
        await LiveLogInAsync(watching, watcher.Tokens.Signature);
        await watching.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        await UntilTaiXiuLiveAsync(watching, 1950);

        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        var table = await UntilTaiXiuLiveAsync(page, 1950);
        var road = table["htr"]!.AsArray();
        Assert.Equal(120, road.Count);
        Assert.Equal(1_000, road[0]!["sessionId"]!.GetValue<long>());
        Assert.Equal(1_119, road[^1]!["sessionId"]!.GetValue<long>());
        Assert.Equal(history.ToUnixTimeMilliseconds(), road[0]!["st"]!.GetValue<long>());
        Assert.Equal(13, table["coins"]!.AsArray().Count);
        Assert.Equal(0, table["timeBetCountdown"]!.GetValue<long>());
        Assert.Equal(3, table["stopBetSecond"]!.GetValue<long>());
        Assert.Equal(2, (await UntilTaiXiuLiveAsync(page, 1967))["uC"]!.GetValue<long>());

        // A round: the Dealer opens it, ours is laid on it, the narrator tells it.
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLive, session, TimeSpan.FromMinutes(1), Ct);
        var start = await UntilTaiXiuLiveAsync(page, 1955);
        Assert.Equal(session, start["sessionId"]!.GetValue<long>());
        // A minute's window on the Dealer's clock, rounded down: told within the narrator's first look at ours.
        Assert.InRange(start["timeBetCountdown"]!.GetValue<long>(), 50, 59);
        var round = desk.TableOf(TaiXiuLive)!.Table.Round!;
        Assert.Equal(session, round.SessionId);

        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 10_000, ["eid"] = "BIG", ["sid"] = session }));
        var bet = await UntilTaiXiuLiveAsync(page, 1952);
        Assert.Equal("""[{"eid":"BIG","b":10000}]""", bet["bs"]!.ToJsonString());
        Assert.Equal(Grant - 10_000, bet["m"]!.GetValue<long>());

        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 1_000, ["eid"] = "SMALL", ["sid"] = session }));
        Assert.Equal("Mỗi phiên chỉ được đặt Tài hoặc Xỉu, Chẵn hoặc Lẻ.", (await UntilTaiXiuLiveAsync(page, 1))["mgs"]!.GetValue<string>());

        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1953, ["bs"] = new JsonArray(new JsonObject { ["b"] = 5_000, ["eid"] = "EVEN" }), ["sid"] = session }));
        var rebet = await UntilTaiXiuLiveAsync(page, 1952);
        Assert.Equal("""[{"eid":"BIG","b":10000},{"eid":"EVEN","b":5000}]""", rebet["bs"]!.ToJsonString());
        Assert.Equal(Grant - 15_000, rebet["m"]!.GetValue<long>());

        var totals = await UntilTaiXiuLiveAsync(page, 1957, frame => frame["bs"]![2]!["v"]!.GetValue<long>() == 5_000);
        Assert.Equal(
            """[{"eid":"BIG","v":10000,"uC":1},{"eid":"SMALL","v":0,"uC":0},{"eid":"EVEN","v":5000,"uC":1},{"eid":"ODD","v":0,"uC":0}]""",
            totals["bs"]!.ToJsonString());

        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 1_000, ["eid"] = "BIG", ["sid"] = session - 1 }));
        Assert.Equal("Đã hết thời gian đặt cược.", (await UntilTaiXiuLiveAsync(page, 1))["mgs"]!.GetValue<string>());

        // Our close, then the Dealer's 4-5-6 = 15: Tài and Lẻ. Tài 10,000 comes back 19,800; Chẵn 5,000 is lost.
        await ShiftLiveRoundAsync(host, round.Id, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(TaiXiuLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await feed.RevealAsync(TaiXiuLive, session, "456", Ct);
        var finish = await UntilTaiXiuLiveAsync(page, 1956);
        Assert.Equal("456", finish["resultRaw"]!.GetValue<string>());
        Assert.Equal("BIG,ODD", finish["betTypeResult"]!.GetValue<string>());
        Assert.Equal($$"""[{"uid":"{{uid}}","wm":19800,"m":{{Grant - 15_000 + 19_800}}}]""", finish["wns"]!.ToJsonString());
        Assert.Equal(0, finish["totalBetJackpotAmount"]!.GetValue<long>());
        Assert.Equal(Grant - 15_000 + 19_800, await MainBalanceAsync(host, "txlive01"));
        var seen = await UntilTaiXiuLiveAsync(watching, 1956);
        Assert.Equal("456", seen["resultRaw"]!.GetValue<string>());
        Assert.Equal("[]", seen["wns"]!.ToJsonString());

        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1954, ["limit"] = 4, ["skip"] = 0 }));
        var bets = await UntilTaiXiuLiveAsync(page, 1954);
        Assert.Equal(1, bets["count"]!.GetValue<long>());
        var item = bets["items"]![0]!;
        Assert.Equal("456", item["rs"]!.GetValue<string>());
        Assert.Equal(session, item["sid"]!.GetValue<long>());
        Assert.Equal(1, item["gS"]!.GetValue<long>());
        Assert.Equal(4_800, item["wm"]!.GetValue<long>());
        Assert.Equal("""[{"eid":"BIG","b":10000},{"eid":"EVEN","b":5000}]""", item["bs"]!.ToJsonString());

        // The round's statistics list its bets, gate by gate (Tài, Xỉu, Chẵn, Lẻ), each with its name and time (live-core-6; no guests: the table is off).
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1965, ["sid"] = session }));
        var analytics = await UntilTaiXiuLiveAsync(page, 1965);
        Assert.Equal("456", analytics["rs"]!.GetValue<string>());
        var lists = analytics["htr"]!.AsArray();
        Assert.Equal(4, lists.Count);
        var onTai = Assert.Single(lists[0]!["bs"]!.AsArray())!;
        Assert.Equal((10_000L, "txliveshow1"), (onTai["m"]!.GetValue<long>(), onTai["dn"]!.GetValue<string>()));
        // Its time is the bet's own, the round's two minutes earlier as the shift above moved them (bets and all).
        Assert.InRange(onTai["st"]!.GetValue<long>(), round.OpensAt.AddMinutes(-2).ToUnixTimeMilliseconds(), round.ClosesAt.AddMinutes(-2).ToUnixTimeMilliseconds());
        Assert.Empty(lists[1]!["bs"]!.AsArray());
        Assert.Equal(5_000, Assert.Single(lists[2]!["bs"]!.AsArray())!["m"]!.GetValue<long>());
        Assert.Empty(lists[3]!["bs"]!.AsArray());

        // The winners board: today's net of the round, 19,800 back of 15,000 put down (live-core-6; no racers: the table is off).
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1960, ["t"] = "BET" }));
        Assert.Equal("""{"cmd":1960,"t":"BET","d":[{"r":1,"dN":"txliveshow1","m":4800}],"gid":305}""", (await UntilTaiXiuLiveAsync(page, 1960)).ToJsonString());
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1960, ["t"] = "TIP" }));
        Assert.Equal("""{"cmd":1960,"t":"TIP","d":[],"gid":305}""", (await UntilTaiXiuLiveAsync(page, 1960)).ToJsonString());
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1963, ["limit"] = 5, ["skip"] = 0 }));
        Assert.Equal("""{"cmd":1963,"items":[],"count":0,"gid":305}""", (await UntilTaiXiuLiveAsync(page, 1963)).ToJsonString());
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1959 }));
        Assert.Equal("""{"cmd":1959,"d":[],"gid":305}""", (await UntilTaiXiuLiveAsync(page, 1959)).ToJsonString());

        // A round refunded: the Dealer's result comes while ours still takes bets — it may have been seen, so nothing is paid on it.
        var refunded = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLive, refunded, TimeSpan.FromMinutes(1), Ct);
        Assert.Equal(refunded, (await UntilTaiXiuLiveAsync(page, 1955))["sessionId"]!.GetValue<long>());
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 2_000, ["eid"] = "ODD", ["sid"] = refunded }));
        Assert.Equal(Grant - 15_000 + 19_800 - 2_000, (await UntilTaiXiuLiveAsync(page, 1952))["m"]!.GetValue<long>());
        await feed.RevealAsync(TaiXiuLive, refunded, "111", Ct);
        var told = await UntilTaiXiuLiveAsync(page, 1956);
        Assert.Equal("111", told["resultRaw"]!.GetValue<string>());
        Assert.Equal("[]", told["wns"]!.ToJsonString());
        var notice = await UntilTaiXiuLiveAsync(page, 1964);
        Assert.Contains($"#{refunded}", notice["msg"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(Grant - 15_000 + 19_800, notice["m"]!.GetValue<long>());
        Assert.Equal(Grant - 15_000 + 19_800, await MainBalanceAsync(host, "txlive01"));

        // A round in play, and a second page of the same player joining it: its table shows what the player holds and the time left.
        var third = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLive, third, TimeSpan.FromMinutes(1), Ct);
        Assert.Equal(third, (await UntilTaiXiuLiveAsync(page, 1955))["sessionId"]!.GetValue<long>());
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 3_000, ["eid"] = "SMALL", ["sid"] = third }));
        await UntilTaiXiuLiveAsync(page, 1952);
        // The totals with it told (the narrator's table follows the core's read, every 500 ms): a table shown after shows them too.
        await UntilTaiXiuLiveAsync(page, 1957, frame => frame["bs"]![1]!["v"]!.GetValue<long>() == 3_000);
        await using var again = await host.ConnectAsync("tx-live", player.Tokens.WsToken, json);
        await LiveLogInAsync(again, player.Tokens.Signature);
        await again.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        var joined = await UntilTaiXiuLiveAsync(again, 1950);
        Assert.Equal(third, joined["sessionId"]!.GetValue<long>());
        Assert.Equal("""[{"eid":"SMALL","v":3000}]""", joined["b"]!.ToJsonString());
        Assert.Equal("""{"eid":"SMALL","v":3000,"uC":1}""", joined["bs"]![1]!.ToJsonString());
        Assert.InRange(joined["timeBetCountdown"]!.GetValue<long>(), 30, 59);
        Assert.Equal(122, joined["htr"]!.AsArray().Count);

        // A tip in real coins to the house (live-core-3): answered after its COMMIT with the gold left and the Dealer's name; the room tells
        // it — a TIP line — to the player's other page too; it heads today's board and the chat's history. A gift the page has not is
        // refused quietly, nothing moved.
        var held = Grant - 15_000 + 19_800 - 3_000;
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1961, ["m"] = 7_000, ["sid"] = third }));
        Assert.Equal(Platform.Protocol.TaiXiu.Live.TaiXiuLiveWire.QuietRefusal, (await UntilTaiXiuLiveAsync(page, 1))["mgs"]!.GetValue<string>());
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1961, ["m"] = 10_000, ["sid"] = third }));
        Assert.Equal($$"""{"cmd":1961,"m":10000,"ba":{{held - 10_000}},"dn":"Fake","gid":305}""", (await UntilTaiXiuLiveAsync(page, 1961)).ToJsonString());
        var tipped = await UntilTaiXiuLiveAsync(again, 1958, frame => frame["t"]?.GetValue<string>() == "TIP");
        Assert.Equal(("txliveshow1", "Fake", 10_000L), (tipped["dn"]!.GetValue<string>(), tipped["dN"]!.GetValue<string>(), tipped["tA"]!.GetValue<long>()));
        Assert.NotNull(tipped["mgs"]);
        Assert.Equal(held - 10_000, await MainBalanceAsync(host, "txlive01"));
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1960, ["t"] = "TIP" }));
        Assert.Equal("""{"cmd":1960,"t":"TIP","d":[{"r":1,"dN":"txliveshow1","m":10000}],"gid":305}""", (await UntilTaiXiuLiveAsync(page, 1960)).ToJsonString());
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1959 }));
        var room = (await UntilTaiXiuLiveAsync(page, 1959))["d"]!.AsArray();
        Assert.Equal("TIP", Assert.Single(room)!["t"]!.GetValue<string>());

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    private static JsonArray TaiXiuLiveFrame(JsonObject body) => Frame(6, LiveWire.Zone, LiveWire.TaiXiuPlugin, body);

    private static async Task LiveLogInAsync(TestSocket page, string signature)
    {
        await page.SendAsync(Frame(1, LiveWire.Zone, "", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = signature,
            ["pid"] = 4,
            ["subi"] = true,
        }));
        Assert.Equal("""[1,true]""", (await page.ReceiveAsync()).ToJsonString());
    }

    /// <summary>
    /// The next Tài Xỉu Live frame of command <paramref name="cmd"/> (and <paramref name="when"/>), what is told meanwhile let by — within 200 frames and
    /// a minute: a table whose guests talk tells a frame every few seconds, and a wait that never ends would only end on the socket's patience.
    /// </summary>
    private static async Task<JsonObject> UntilTaiXiuLiveAsync(TestSocket page, long cmd, Func<JsonObject, bool>? when = null)
    {
        var seen = new List<string>();
        var waited = System.Diagnostics.Stopwatch.StartNew();
        for (var frames = 0; frames < 200 && waited.Elapsed < TimeSpan.FromMinutes(1); frames++)
        {
            var frame = await page.ReceiveAsync();
            if (frame.Count == 2 && frame[0]!.GetValue<long>() == 5 && frame[1] is JsonObject body
                && body["cmd"]?.GetValue<long>() == cmd && (when is null || when(body)))
            {
                return body;
            }

            seen.Add(frame.ToJsonString()[..Math.Min(120, frame.ToJsonString().Length)]);
        }

        Assert.Fail($"No {cmd} in {seen.Count} frames, {waited.Elapsed.TotalSeconds:0} s: {string.Join(" | ", seen)}");
        return null!;
    }
}
