using System.Globalization;
using System.Net.WebSockets;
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

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Live (322) end to end on the real game host, a real database and the Dealer faked by the core's feed (docs/THIET-KE-SICBO-LIVE.md §8):
/// the page opens on its ticket and is told the table; it bets one gate and many, is refused a second side of Tài–Xỉu and what its wallet cannot
/// hold, and is answered after the COMMIT; a second page sees our money on the table; a page back mid-round sees its bets; the round locks;
/// the Dealer's triple pays the double and the total and loses Tài, to the coin, every winning gate named, then "starting"; the bet history
/// prices each gate; the room chats; a tip moves real coins to the house and the room is told; the day's tippers rank; a round refunded by the
/// operator is said so; and the ledger reconciles. One host for all of it (each costs ~50 s to stop).
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short SicboLive = 322;

    private const string SicboLiveQuery = "&tableId=77783&gameId=sb_77783";

    [Fact]
    public async Task A_sicbo_live_page_is_told_the_table_bets_is_paid_on_the_dealers_dice_and_the_ledger_reconciles()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("sbl001", "sblshow1");
        var bob = await host.SignUpAsync("sbl002", "sblshow2");

        // A past result, while the game is still closed: the page's road must not be empty (r000/C5SBL_GameController.ts:495).
        var past = feed.NextSessionId();
        await feed.OpenAsync(SicboLive, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(SicboLive, past, "145", Ct);
        await UntilLiveAsync(() => desk.TableOf(SicboLive) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(SicboLive, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(SicboLive, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(SicboLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The opening: 100, then the round betting, its seconds to our close (the Dealer's minute less the 3 s margin).
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{SicboLiveQuery}");
        Assert.Equal(
            $$$"""{"code":100,"tableId":"77783","user":"sblshow1","roundNumber":{{{session}}},"roundId":"77783-{{{session}}}","chatRoomId":"sicbo_77783","history":[{"roundId":"77783-{{{past}}}","roundNumber":{{{past}}},"result":"145"}],"qbPlayerCount":0,"userBets":{}}""",
            (await ReceiveC5Async(page, code: 100)).ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 50, 57);
        Assert.Equal("{}", betting["tableBets"]!.ToJsonString());

        // One gate, then the "bet again": the player's totals on each gate, after the COMMIT.
        await SendC5Async(page, """{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"big","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"big":10000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        await SendC5Async(page, """{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"s_pair:4","amount":20000},{"type":"points:12","amount":10000},{"type":"dice:4","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"big":10000,"s_pair:4":20000,"dice:4":10000,"points:12":10000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal(Grant - 50_000, await MainBalanceAsync(host, "sbl001"));

        // Refused, nothing moved: the other side of Tài; below the least chip; more than the wallet holds.
        await SendC5Async(page, """{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"small","amount":10000}]}""");
        Assert.Equal("Không thể cược hai cửa đối nhau trong một ván!", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(page, """{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"triple","amount":5000}]}""");
        Assert.Equal("Cược không hợp lệ", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(page, $$"""{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"triple","amount":{{Grant}}}]}""");
        Assert.Equal("Số dư không đủ để đặt cược!", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        Assert.Equal(Grant - 50_000, await MainBalanceAsync(host, "sbl001"));

        // A second page sees our players' money on the table, and how many bet; it bets the triple.
        using var other = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, bob)}{SicboLiveQuery}");
        var seen = await ReceiveSicboLiveAsync(other, frame => Code(frame) == 101 && frame["tableBets"]!.AsObject().Count == 4);
        Assert.Equal("""{"big":10000,"s_pair:4":20000,"dice:4":10000,"points:12":10000}""", seen["tableBets"]!.ToJsonString());
        Assert.Equal(1, seen["qbPlayerCount"]!.GetValue<int>());
        await SendC5Async(other, """{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"triple","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"triple":10000}}""", (await ReceiveSicboLiveAsync(other, frame => Code(frame) == 103)).ToJsonString());

        // Back mid-round: the opening shows the page its own bets.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{SicboLiveQuery}");
        Assert.Equal("""{"big":10000,"s_pair:4":20000,"dice:4":10000,"points:12":10000}""", (await ReceiveC5Async(back, code: 100))["userBets"]!.ToJsonString());

        // Our close: the round's window moved into the past; the driver closes it, the page reads locked.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await ReceiveSicboLiveAsync(back, frame => Code(frame) == 101 && frame["state"]!.GetValue<string>() == "locked");

        // The Dealer's triple of fours: the double, the total and the face win, Tài loses (the table's own round 843902). Every gate it wins,
        // the player's wins with their stakes, then "starting".
        await feed.RevealAsync(SicboLive, session, "444", Ct);
        Assert.Equal(
            $$$"""{"code":104,"tableId":"77783","roundId":"77783-{{{session}}}","result":"444","win_options":["s_pair:4","triple","s_triple:4","dice:4","points:12"],"win":{"s_pair:4":180000,"dice:4":40000,"points:12":70000}}""",
            (await ReceiveSicboLiveAsync(back, frame => Code(frame) == 104)).ToJsonString());
        Assert.Equal("starting", (await ReceiveC5Async(back, code: 101))["state"]!.GetValue<string>());
        Assert.Equal(Grant + 240_000, await MainBalanceAsync(host, "sbl001"));
        Assert.Equal("""{"triple":300000}""", (await ReceiveSicboLiveAsync(other, frame => Code(frame) == 104))["win"]!.ToJsonString());
        Assert.Equal(Grant + 290_000, await MainBalanceAsync(host, "sbl002"));

        // The page's bet history: the round, each gate's stake and what it brought back, the stake included.
        await SendC5Async(back, """{"code":218,"tableId":"77783","gameId":"sb_77783","page":1,"pageSize":20}""");
        var history = (await ReceiveC5Async(back, code: 116))["rounds"]!["data"]!.AsArray();
        var played = Assert.Single(history)!;
        Assert.Equal(("CONCLUDED", session, "444"), (played["roundStatus"]!.GetValue<string>(), played["roundNumber"]!.GetValue<long>(), played["roundResult"]!.GetValue<string>()));
        Assert.Equal(
            ["big:10000:0", "s_pair:4:20000:180000", "dice:4:10000:40000", "points:12:10000:70000"],
            played["bets"]!.AsArray().Select(bet => $"{bet!["betOption"]!.GetValue<string>()}:{bet["betAmount"]!.GetValue<long>()}:{bet["winAmount"]!.GetValue<long>()}"));

        // The day's tippers before any tip: an ARRAY, empty — the page opens its chat on it (r001/C5SBL_ChatController.ts:81-88).
        await SendC5Async(back, """{"code":216,"tableId":"77783","gameId":"sb_77783","type":"day","date":"2026-11-17"}""");
        Assert.Equal("""{"code":114,"data":[]}""", (await ReceiveC5Async(back, code: 114)).ToJsonString());

        // Our chat room, the one the opening named: a line comes back to the whole room, its sender too.
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "sicbo_77783");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "sicbo_77783");
        foreach (var chat in new[] { aliceChat, bobChat })
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        }

        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","gameId":"sb_77783","body":{"message":"Bão rồi ae","senderUserId":"sblshow2","type":"MESSAGE"}}""");
        Assert.Equal("Bão rồi ae", (await ReceiveChatAsync(aliceChat, "BACK_MESSAGE"))["body"]!["message"]!.GetValue<string>());

        // A tip, a gift of the page's, in real coins: a 103 with no gate (the page reads its balance), and the room is told who tipped what.
        await SendC5Async(back, """{"code":201,"roomId":"sicbo_77783","tableId":"77783","gameId":"sb_77783","amount":10000}""");
        Assert.Equal("""{"code":103,"bets":{}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        Assert.Equal(Grant + 230_000, await MainBalanceAsync(host, "sbl001"));
        var tip = (await ReceiveChatAsync(bobChat, "BACK_USER_EVENT"))["body"]!;
        // owner 2026-11-17: the tip's label is the dealer it names (the fake feed's "Fake"), not the amount — the amount stays the gift's picture.
        Assert.Equal(("sblshow1", "DEALER_TIPS", "10000-Fake"), (tip["senderFullName"]!.GetValue<string>(), tip["type"]!.GetValue<string>(), tip["message"]!.GetValue<string>()));
        await SendC5Async(back, """{"code":201,"roomId":"sicbo_77783","tableId":"77783","gameId":"sb_77783","amount":3000}""");
        Assert.Equal("Tip không hợp lệ", (await ReceiveC5Async(back, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(back, """{"code":216,"tableId":"77783","gameId":"sb_77783","type":"day","date":"2026-11-17"}""");
        Assert.Equal("""{"code":114,"data":[{"displayName":"sblshow1","amount":10000}]}""", (await ReceiveC5Async(back, code: 114)).ToJsonString());

        // A round refunded by the operator: the player is told so and reads the refunded balance (Q9); its result, when it comes, wins nothing.
        var refunded = session + 1;
        await feed.OpenAsync(SicboLive, refunded, TimeSpan.FromMinutes(1), Ct);
        var third = (await UntilLiveAsync(() => desk.TableOf(SicboLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == refunded ? open : null)).Id;
        await ReceiveSicboLiveAsync(back, frame => Code(frame) == 101 && frame["state"]!.GetValue<string>() == "betting");
        await SendC5Async(back, """{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"odd","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"odd":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        Assert.Equal(Grant + 220_000, await MainBalanceAsync(host, "sbl001"));
        await ShiftLiveRoundAsync(host, third, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(SicboLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == third ? closed : null);
        Assert.True(await host.Services.GetRequiredService<LiveBetStore>().VoidByOperatorAsync(third, "the tests", Ct));
        Assert.Equal(
            $"Ván #{refunded.ToString(CultureInfo.InvariantCulture)} đã bị huỷ, tiền cược đã được hoàn",
            (await ReceiveSicboLiveAsync(back, frame => Code(frame) == 406))["message"]!.GetValue<string>());
        Assert.Equal("""{"code":103,"bets":{}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        Assert.Equal(Grant + 230_000, await MainBalanceAsync(host, "sbl001"));
        await feed.RevealAsync(SicboLive, refunded, "123", Ct);
        Assert.Equal("{}", (await ReceiveSicboLiveAsync(back, frame => Code(frame) == 104))["win"]!.ToJsonString());

        // The ledger agrees with the rounds and the tip: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }

    private static int Code(JsonObject frame) => frame["code"]!.GetValue<int>();

    /// <summary>The first frame <paramref name="wanted"/>, the ones before it skipped (a minute and a half of heartbeats at most).</summary>
    private static async Task<JsonObject> ReceiveSicboLiveAsync(WebSocket socket, Func<JsonObject, bool> wanted)
    {
        for (var seen = 0; seen < 90; seen++)
        {
            var frame = await ReceiveC5Async(socket);
            if (wanted(frame))
            {
                return frame;
            }
        }

        throw new InvalidOperationException("No such frame in 90.");
    }
}
