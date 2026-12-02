using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Protocol.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live end to end on the real game host and a real database (docs/THIET-KE-XOC-DIA-LIVE.md §12, G2b), in JSON and in MessagePack:
/// a fake Dealer opens a round, the core's driver opens ours, the page logs in on /ws/xd-live, subscribes, bets (Chẵn, then Lẻ too, a rebet
/// taken whole), a second page joins mid-round, the round closes, the Dealer's result settles it and the page is told its own line to the coin;
/// then a round whose result came before our close is refunded and said so; the history answers; a tip moves real coins to the house and its
/// line reaches the room, a chat line comes back to every page escaped, the chat history and the tip ranking have them; the ledger reconciles.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short XocDiaLive = 306;

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Xoc_dia_live_takes_bets_tells_the_round_and_pays_on_the_dealers_result(bool json)
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaLive, open: true, "the tests", "open for the tests", Ct));
        var alice = await host.SignUpAsync("xdl001", "xdlalice");
        var bob = await host.SignUpAsync("xdl002", "xdlbob");
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();

        var session = feed.NextSessionId();
        await feed.OpenAsync(XocDiaLive, session, TimeSpan.FromMinutes(1), Ct);
        var round = await UntilLiveAsync(() => desk.TableOf(XocDiaLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        await using var page = await XocDiaLivePageAsync(host, alice, json);
        var table = Body(await NextAsync(page, 1950));
        Assert.Equal(session, table["sessionId"]!.GetValue<long>());
        Assert.InRange(table["timeBetCountdown"]!.GetValue<long>(), 40, 60);
        Assert.Equal(3, table["stopBetSecond"]!.GetValue<long>());
        Assert.Equal("[]", table["b"]!.ToJsonString());
        Assert.Equal(6, table["bs"]!.AsArray().Count);
        Assert.Equal(13, table["coins"]!.AsArray().Count);
        Assert.False(table["maintain"]!.GetValue<bool>());

        // One chip on Chẵn: answered after the COMMIT with the totals and the balance to the coin.
        await page.SendAsync(XocDiaLiveRequest(1952, new JsonObject { ["b"] = 10_000, ["eid"] = "EVEN", ["sid"] = session }));
        var taken = Body(await NextAsync(page, 1952));
        Assert.Equal(10_000, Own(taken, "EVEN"));
        Assert.Equal(Grant - 10_000, taken["m"]!.GetValue<long>());
        Assert.Equal(Grant - 10_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct));

        // Lẻ after Chẵn: taken too (the owner's choice of 2026-12-03: both sides may be bet in one round).
        await page.SendAsync(XocDiaLiveRequest(1952, new JsonObject { ["b"] = 1_000, ["eid"] = "ODD", ["sid"] = session }));
        var odd = Body(await NextAsync(page, 1952));
        Assert.Equal((10_000L, 1_000L, Grant - 11_000), (Own(odd, "EVEN"), Own(odd, "ODD"), odd["m"]!.GetValue<long>()));

        // A rebet: taken whole, answered 1952.
        await page.SendAsync(XocDiaLiveRequest(1953, new JsonObject
        {
            ["bs"] = new JsonArray(new JsonObject { ["b"] = 2_000, ["eid"] = "RED_X4" }, new JsonObject { ["b"] = 1_000, ["eid"] = "EVEN" }),
            ["sid"] = session,
        }));
        var rebet = Body(await NextAsync(page, 1952));
        Assert.Equal((11_000L, 2_000L, Grant - 14_000), (Own(rebet, "EVEN"), Own(rebet, "RED_X4"), rebet["m"]!.GetValue<long>()));

        // Another round's sid, and a chip below the least: neither is sent on.
        await page.SendAsync(XocDiaLiveRequest(1952, new JsonObject { ["b"] = 1_000, ["eid"] = "EVEN", ["sid"] = session + 1 }));
        Assert.Equal("Ngưng đặt cược!", Body(await NextAsync(page, 1))["mgs"]!.GetValue<string>());
        await page.SendAsync(XocDiaLiveRequest(1952, new JsonObject { ["b"] = 500, ["eid"] = "EVEN", ["sid"] = session }));
        Assert.Equal("Cược không hợp lệ", Body(await NextAsync(page, 1))["mgs"]!.GetValue<string>());
        Assert.Equal(Grant - 14_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct));

        // The table's betting, told to the room.
        JsonObject betting;
        do
        {
            betting = Body(await NextAsync(page, 1957));
        }
        while (Total(betting, "EVEN") != 11_000);
        Assert.Equal((1_000L, 2_000L, 1L), (Total(betting, "ODD"), Total(betting, "RED_X4"), betting["uC"]!.GetValue<long>()));

        // A page joining mid-round sees the table and only its own bets; the same player's second page sees its bets.
        await using var bobPage = await XocDiaLivePageAsync(host, bob, json);
        var bobTable = Body(await NextAsync(bobPage, 1950));
        Assert.Equal(("[]", 11_000L, 1L), (bobTable["b"]!.ToJsonString(), Total(bobTable, "EVEN"), bobTable["uC"]!.GetValue<long>()));
        await using var aliceAgain = await XocDiaLivePageAsync(host, alice, json);
        var again = Body(await NextAsync(aliceAgain, 1950));
        Assert.Equal((11_000L, 1_000L, 2_000L), (Held(again, "EVEN"), Held(again, "ODD"), Held(again, "RED_X4")));

        // Our close, then the Dealer's result: 4 red — Chẵn ×1.98 and 4 Đỏ ×15.4; Lẻ lost.
        await ShiftLiveRoundAsync(host, round.Id, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(XocDiaLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await feed.RevealAsync(XocDiaLive, session, "4", Ct);
        const long paid = (11_000 * 19_800 / 10_000) + (2_000 * 154_000 / 10_000);
        var finish = Body(await NextAsync(page, 1956));
        Assert.Equal((session, "4", "EVEN,RED_X4"), (finish["id"]!.GetValue<long>(), finish["resultRaw"]!.GetValue<string>(), finish["betTypeResult"]!.GetValue<string>()));
        var line = Assert.Single(finish["wns"]!.AsArray())!.AsObject();
        Assert.Equal((alice.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), paid, Grant - 14_000 + paid),
            (line["uid"]!.GetValue<string>(), line["wm"]!.GetValue<long>(), line["m"]!.GetValue<long>()));
        Assert.Equal((0L, "[]"), (finish["totalBetJackpotAmount"]!.GetValue<long>(), finish["Jws"]!.ToJsonString()));
        Assert.Equal("[]", Body(await NextAsync(bobPage, 1956))["wns"]!.ToJsonString());
        Assert.Equal(Grant - 14_000 + paid, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct));

        await page.SendAsync(XocDiaLiveRequest(1954, new JsonObject { ["limit"] = 4, ["skip"] = 0 }));
        var history = Body(await NextAsync(page, 1954));
        var settledRow = history["items"]!.AsArray()[0]!.AsObject();
        Assert.Equal((session, paid - 14_000, 1L, "4"),
            (settledRow["sid"]!.GetValue<long>(), settledRow["wm"]!.GetValue<long>(), settledRow["gS"]!.GetValue<long>(), settledRow["rs"]!.GetValue<string>()));

        // A round whose result is recorded before our close: refunded, and its bettor told so with the balance it had.
        var before = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct);
        var second = feed.NextSessionId();
        await feed.OpenAsync(XocDiaLive, second, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(XocDiaLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == second ? open : null);
        Assert.Equal(second, Body(await NextAsync(page, 1955))["sid"]!.GetValue<long>());
        await page.SendAsync(XocDiaLiveRequest(1952, new JsonObject { ["b"] = 5_000, ["eid"] = "ODD", ["sid"] = second }));
        Assert.Equal(before - 5_000, Body(await NextAsync(page, 1952))["m"]!.GetValue<long>());
        await feed.RevealAsync(XocDiaLive, second, "1", Ct);
        var refundedResult = Body(await NextAsync(page, 1956));
        Assert.Equal((second, "[]"), (refundedResult["id"]!.GetValue<long>(), refundedResult["wns"]!.ToJsonString()));
        var refund = Body(await NextAsync(page, 1964));
        Assert.Equal(($"Phiên #{second} đã huỷ, hoàn tiền cược", before), (refund["msg"]!.GetValue<string>(), refund["m"]!.GetValue<long>()));
        Assert.Equal(before, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct));

        await page.SendAsync(XocDiaLiveRequest(1954, new JsonObject { ["limit"] = 4, ["skip"] = 0 }));
        var afterRefund = Body(await NextAsync(page, 1954));
        var refundedRow = afterRefund["items"]!.AsArray()[0]!.AsObject();
        Assert.Equal((second, 0L, 2L, "", 2L),
            (refundedRow["sid"]!.GetValue<long>(), refundedRow["wm"]!.GetValue<long>(), refundedRow["gS"]!.GetValue<long>(), refundedRow["rs"]!.GetValue<string>(),
                afterRefund["count"]!.GetValue<long>()));

        // A gift the page does not have: never sent on, nothing moves.
        await page.SendAsync(XocDiaLiveRequest(1961, new JsonObject { ["m"] = 7_777, ["sid"] = second }));
        Assert.Equal("Cược không hợp lệ", Body(await NextAsync(page, 1))["mgs"]!.GetValue<string>());
        Assert.Equal(before, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct));

        // A tip of 10K: real coins to the house, answered after the COMMIT; its line told to the room — the other page too.
        await page.SendAsync(XocDiaLiveRequest(1961, new JsonObject { ["m"] = 10_000, ["sid"] = second }));
        var tipped = Body(await NextAsync(page, 1961));
        Assert.Equal((10_000L, before - 10_000), (tipped["m"]!.GetValue<long>(), tipped["ba"]!.GetValue<long>()));
        Assert.Equal(before - 10_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct));
        var tipLine = Body(await NextAsync(bobPage, 1958));
        Assert.Equal(("TIP", "xdlalice", "", 10_000L, tipped["dn"]!.GetValue<string>()),
            (tipLine["t"]!.GetValue<string>(), tipLine["dn"]!.GetValue<string>(), tipLine["mgs"]!.GetValue<string>(), tipLine["tA"]!.GetValue<long>(),
                tipLine["dN"]!.GetValue<string>()));

        // A chat line comes back to every page, the sender's too, its brackets made harmless for the page's RichText.
        await page.SendAsync(XocDiaLiveRequest(1958, new JsonObject { ["mgs"] = "  <color=red>xin vía</color> ae  " }));
        Assert.Equal(("CHAT", "xdlalice", "‹color=red›xin vía‹/color› ae"), ChatOf(await NextChatAsync(bobPage)));
        Assert.Equal(("CHAT", "xdlalice", "‹color=red›xin vía‹/color› ae"), ChatOf(await NextChatAsync(page)));

        // The page that comes is told the room's history: the tip and the line, oldest first.
        await bobPage.SendAsync(XocDiaLiveRequest(1959, []));
        var chatHistory = Body(await NextAsync(bobPage, 1959))["d"]!.AsArray().Select(item => item!.AsObject()).ToList();
        Assert.Equal(["TIP", "CHAT"], chatHistory.TakeLast(2).Select(item => item["t"]!.GetValue<string>()));

        // Today's tip ranking: the tipper, the amount; the betting ranking empty (Q8 of the core).
        await page.SendAsync(XocDiaLiveRequest(1960, new JsonObject { ["t"] = "TIP" }));
        var top = Body(await NextAsync(page, 1960));
        var first = Assert.Single(top["d"]!.AsArray())!.AsObject();
        Assert.Equal(("TIP", 1L, "xdlalice", 10_000L), (top["t"]!.GetValue<string>(), first["r"]!.GetValue<long>(), first["dN"]!.GetValue<string>(), first["m"]!.GetValue<long>()));
        // Today's winners: Alice, the first round's net (+38 580: Chẵn and 4 Đỏ won, Lẻ lost; the refunded round adds nothing); Bob had no bet.
        await page.SendAsync(XocDiaLiveRequest(1960, new JsonObject { ["t"] = "BET" }));
        var winners = Body(await NextAsync(page, 1960));
        var winner = Assert.Single(winners["d"]!.AsArray())!.AsObject();
        Assert.Equal(("BET", 1L, "xdlalice", paid - 14_000), (winners["t"]!.GetValue<string>(), winner["r"]!.GetValue<long>(), winner["dN"]!.GetValue<string>(), winner["m"]!.GetValue<long>()));
        await page.SendAsync(XocDiaLiveRequest(1963, new JsonObject { ["limit"] = 5, ["skip"] = 0 }));
        Assert.Equal(0, Body(await NextAsync(page, 1963))["count"]!.GetValue<long>());

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    /// <summary>
    /// A Sunwin pop on our table (docs/THIET-KE-XOC-DIA-LIVE.md §9.1, the core's §5.14): the Dealer's round opens with its jackpot (1950,
    /// 1955 show it), two players stake on 3 Trắng, the slot shows four 3s and the result is one red face — 3 Trắng wins, so it pops (Sunwin pops
    /// only a winning gate: prod rounds 2586621 and 2586636) —, and the whole jackpot is shared by stake: every page plays it, each winner is told
    /// its own share to the coin and its wallet holds it; the jackpot history has the pop and its winners; the ledger reconciles.
    /// </summary>
    [Fact]
    public async Task Xoc_dia_live_shares_a_sunwin_pop_on_our_table_and_tells_each_winner_its_share()
    {
        const long Jackpot = 1_000_000;
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaLive, open: true, "the tests", "open for the tests", Ct));
        var ann = await host.SignUpAsync("xdl011", "xdlann");
        var ben = await host.SignUpAsync("xdl012", "xdlben");
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();

        var session = feed.NextSessionId();
        await feed.OpenAsync(XocDiaLive, session, TimeSpan.FromMinutes(1), new LiveFakeJackpot(Jackpot, "3,3,3,3"), Ct);
        var round = await UntilLiveAsync(() => desk.TableOf(XocDiaLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);
        await UntilLiveAsync(() => desk.TableOf(XocDiaLive)?.Table.Dealer is { JackpotAmount: Jackpot } dealer ? dealer : null);

        await using var annPage = await XocDiaLivePageAsync(host, ann, json: true);
        Assert.Equal(Jackpot, Body(await NextAsync(annPage, 1950))["jackpotAmount"]!.GetValue<long>());
        await using var benPage = await XocDiaLivePageAsync(host, ben, json: true);
        Assert.Equal(Jackpot, Body(await NextAsync(benPage, 1950))["jackpotAmount"]!.GetValue<long>());

        await annPage.SendAsync(XocDiaLiveRequest(1953, new JsonObject
        {
            ["bs"] = new JsonArray(new JsonObject { ["b"] = 1_000, ["eid"] = "WHITE_X3" }, new JsonObject { ["b"] = 10_000, ["eid"] = "EVEN" }),
            ["sid"] = session,
        }));
        Assert.Equal(Grant - 11_000, Body(await NextAsync(annPage, 1952))["m"]!.GetValue<long>());
        await benPage.SendAsync(XocDiaLiveRequest(1952, new JsonObject { ["b"] = 3_000, ["eid"] = "WHITE_X3", ["sid"] = session }));
        Assert.Equal(Grant - 3_000, Body(await NextAsync(benPage, 1952))["m"]!.GetValue<long>());

        await ShiftLiveRoundAsync(host, round.Id, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(XocDiaLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await feed.RevealAsync(XocDiaLive, session, "1", new LiveFakeJackpot(Jackpot, "3,3,3,3"), Ct);

        // 1 red: Lẻ and 3 Trắng win (3 Trắng ×3.91), Chẵn loses — and 3 Trắng pops: 1 000 000 by stake, 1 000 : 3 000 (no guest: the table is off).
        const long annShare = Jackpot / 4;
        const long benShare = Jackpot - annShare;
        var annFinish = Body(await NextAsync(annPage, 1956));
        Assert.Equal((session, "1", "ODD,WHITE_X3", 4_000L), (annFinish["id"]!.GetValue<long>(), annFinish["resultRaw"]!.GetValue<string>(),
            annFinish["betTypeResult"]!.GetValue<string>(), annFinish["totalBetJackpotAmount"]!.GetValue<long>()));
        var annJackpot = Assert.Single(annFinish["Jws"]!.AsArray())!.AsObject();
        Assert.Equal((ann.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), annShare), (annJackpot["uid"]!.GetValue<string>(), annJackpot["wM"]!.GetValue<long>()));
        var annLine = Assert.Single(annFinish["wns"]!.AsArray())!.AsObject();
        Assert.Equal((3_910L, Grant - 11_000 + 3_910 + annShare), (annLine["wm"]!.GetValue<long>(), annLine["m"]!.GetValue<long>()));
        Assert.Equal(Grant - 11_000 + 3_910 + annShare, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, ann.PlayerId, Ct));

        var benFinish = Body(await NextAsync(benPage, 1956));
        Assert.Equal(4_000, benFinish["totalBetJackpotAmount"]!.GetValue<long>());
        Assert.Equal(benShare, Assert.Single(benFinish["Jws"]!.AsArray())!["wM"]!.GetValue<long>());
        Assert.Equal(Grant - 3_000 + 11_730 + benShare, Assert.Single(benFinish["wns"]!.AsArray())!["m"]!.GetValue<long>());
        Assert.Equal(Grant - 3_000 + 11_730 + benShare, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, ben.PlayerId, Ct));

        // The jackpot history: Sunwin's pops as the worker's recorder keeps them (live-core-7) — this one with our table's shares, largest first.
        await new LiveSunwinPopRecorder(host.Db.App, new LiveRulesCatalog(), TimeProvider.System, NullLogger<LiveSunwinPopRecorder>.Instance).RecordAsync(Ct);
        await annPage.SendAsync(XocDiaLiveRequest(1963, new JsonObject { ["limit"] = 5, ["skip"] = 0 }));
        var history = Body(await NextAsync(annPage, 1963));
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var pop = Assert.Single(history["items"]!.AsArray())!.AsObject();
        Assert.Equal((session, Jackpot, "3,3,3,3"), (pop["sid"]!.GetValue<long>(), pop["jackpotValue"]!.GetValue<long>(), pop["jackpotResult"]!.GetValue<string>()));
        Assert.Equal([("xdlben", benShare, 3_000L), ("xdlann", annShare, 1_000L)],
            pop["wns"]!.AsArray().Select(winner => (winner!["dn"]!.GetValue<string>(), winner["wm"]!.GetValue<long>(), winner["bA"]!.GetValue<long>())));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    /// <summary>
    /// A guest of the virtual table tips the dealer (the human-chat overhaul, the owner 2026-11-16): the narrator's very call
    /// (<see cref="ILivestreamChat.TellTip"/>) reaches every page as a TIP line on its own wire (1958 t "TIP", its message empty, the dealer
    /// named) — and it is decoration only: no coin moves, no real tip is written, and no chat row is kept, the money-path guard of the real
    /// tips (LivestreamChatTests) proven here at the page (the lead, like 305).
    /// </summary>
    [Fact]
    public async Task A_guest_tip_reaches_the_page_as_a_tip_line_and_moves_no_money()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaLive, open: true, "the tests", "open for the tests", Ct));
        var alice = await host.SignUpAsync("xdl021", "xdltipa");
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();

        var session = feed.NextSessionId();
        await feed.OpenAsync(XocDiaLive, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(XocDiaLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        await using var page = await XocDiaLivePageAsync(host, alice, json: true);
        Assert.Equal(session, Body(await NextAsync(page, 1950))["sessionId"]!.GetValue<long>());

        var chatRows = $"SELECT count(*) FROM game.live_chat WHERE game_id = {XocDiaLive}";
        var rowsBefore = await host.Db.ScalarAsync<long>(chatRows);
        var balanceBefore = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct);

        // The narrator's own call for a bot tip: a guest leaves the dealer 5 000.
        host.Services.GetRequiredService<ILivestreamChat>().TellTip(XocDiaLive, "Khách 7", 5_000);

        JsonObject tip;
        do
        {
            tip = Body(await NextAsync(page, 1958));
        }
        while (tip["t"]!.GetValue<string>() != "TIP");
        Assert.Equal(("TIP", "Khách 7", "", 5_000L, "Dealer"),
            (tip["t"]!.GetValue<string>(), tip["dn"]!.GetValue<string>(), tip["mgs"]!.GetValue<string>(), tip["tA"]!.GetValue<long>(), tip["dN"]!.GetValue<string>()));

        // Decoration only (CLAUDE.md §3; the lead, like 305): no chat row kept, no real tip written, no coin moved.
        Assert.Equal(rowsBefore, await host.Db.ScalarAsync<long>(chatRows));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(balanceBefore, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, alice.PlayerId, Ct));
    }

    /// <summary>A Xóc Đĩa Live page logged in on /ws/xd-live and subscribed (its 1950 still to be read).</summary>
    private static async Task<TestSocket> XocDiaLivePageAsync(GameHostOverDatabase host, Platform.Core.Identity.SignedIn player, bool json)
    {
        var page = await host.ConnectAsync("xd-live", player.Tokens.WsToken, json);
        await page.SendAsync(Frame(1, LiveWire.Zone, "", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = player.Tokens.Signature,
            ["pid"] = 4,
            ["subi"] = true,
        }));
        Assert.Equal("""[1,true]""", (await page.ReceiveAsync()).ToJsonString());
        await page.SendAsync(XocDiaLiveRequest(1950, []));
        return page;
    }

    private static JsonArray XocDiaLiveRequest(long cmd, JsonObject body)
    {
        body["cmd"] = cmd;
        return Frame(6, LiveWire.Zone, LiveWire.XocDiaPlugin, body);
    }

    /// <summary>The next game frame of <paramref name="cmd"/>, the frames before it (told while it was awaited) passed over.</summary>
    private static async Task<JsonArray> NextAsync(TestSocket page, long cmd)
    {
        for (var seen = 0; seen < 200; seen++)
        {
            var frame = await page.ReceiveAsync();
            if (frame[0]!.GetValue<long>() == 5 && frame[1] is JsonObject body && body["cmd"]!.GetValue<long>() == cmd)
            {
                return frame;
            }
        }

        throw new Xunit.Sdk.XunitException($"No frame {cmd} in 200.");
    }

    private static JsonObject Body(JsonArray frame) => frame[1]!.AsObject();

    /// <summary>The next player's or guest's chat line (1958 t CHAT), tips passed over.</summary>
    private static async Task<JsonObject> NextChatAsync(TestSocket page)
    {
        while (true)
        {
            var line = Body(await NextAsync(page, 1958));
            if (line["t"]!.GetValue<string>() == "CHAT")
            {
                return line;
            }
        }
    }

    private static (string Kind, string Name, string Message) ChatOf(JsonObject line) =>
        (line["t"]!.GetValue<string>(), line["dn"]!.GetValue<string>(), line["mgs"]!.GetValue<string>());

    private static long Own(JsonObject frame, string eid) => Amount(frame["bs"]!.AsArray(), eid, "b");

    private static long Total(JsonObject frame, string eid) => Amount(frame["bs"]!.AsArray(), eid, "v");

    private static long Held(JsonObject frame, string eid) => Amount(frame["b"]!.AsArray(), eid, "v");

    private static long Amount(JsonArray gates, string eid, string name) =>
        gates.Select(gate => gate!.AsObject()).FirstOrDefault(gate => gate["eid"]!.GetValue<string>() == eid)?[name]!.GetValue<long>() ?? 0;
}
