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
/// Xóc Đĩa Techplay (321) end to end on the real game host, a real database and the Dealer faked by the core's feed
/// (docs/THIET-KE-XOC-DIA-C5.md §9): the page opens on its ticket (its own query order, <c>gameId</c> first) and is told the table, bets and
/// is answered after the COMMIT, a second page sees our money on the table, a page that comes back mid-round sees its bets, the round locks,
/// the Dealer's red faces show in the page's "result" state and pay each gate its own rate to the coin, the win ranking lists the day's
/// real winner, the history answers, the room chats on the page's own limits, a tip moves real coins to the house and the room is told, the
/// day's tippers rank, a refunded round tells its result with nothing won, and the ledger reconciles. One host for all of it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short XocDiaTechplay = 321;

    [Fact]
    public async Task A_xoc_dia_c5_page_is_told_the_table_bets_is_paid_on_the_dealers_red_faces_and_the_ledger_reconciles()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("xdc001", "xdcshow1");
        var bob = await host.SignUpAsync("xdc002", "xdcshow2");

        // A past result, while the game is still closed: the page's road starts with it.
        var past = feed.NextSessionId();
        await feed.OpenAsync(XocDiaTechplay, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(XocDiaTechplay, past, "2", Ct);
        await UntilLiveAsync(() => desk.TableOf(XocDiaTechplay) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaTechplay, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(XocDiaTechplay, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(XocDiaTechplay)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The opening: 100, then the round betting, its seconds to our close (the Dealer's minute less the 3 s margin).
        using var page = await ConnectC5Async(host, $"?gameId=xd_77786&token={await TicketOfAsync(host, alice)}&tableId=77786");
        Assert.Equal(
            $$$"""{"code":100,"user":"xdcshow1","balance":{{{Grant}}},"roundNumber":{{{session}}},"tableId":"77786","chatRoomId":"xocdia_77786","history":[{"roundNumber":{{{past}}},"result":"2"}],"players":0,"userBets":{}}""",
            (await ReceiveC5Async(page, code: 100)).ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 50, 57);

        // A bet on three gates: the player's totals on each, then the balance — after the COMMIT, as the ledger has it.
        await SendC5Async(page, """{"code":200,"gameId":"xd_77786","tableId":"77786","bets":[{"type":"even","amount":10000},{"type":"2_red","amount":20000},{"type":"4_red","amount":50000}]}""");
        Assert.Equal("""{"code":103,"bets":{"4_red":50000,"even":10000,"2_red":20000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 80_000}}}""", (await ReceiveC5Async(page, code: 102)).ToJsonString());
        Assert.Equal(Grant - 80_000, await MainBalanceAsync(host, "xdc001"));

        // Another bet on a gate it already holds: told its total there, not the line.
        await SendC5Async(page, """{"code":200,"gameId":"xd_77786","tableId":"77786","bets":[{"type":"4_red","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"4_red":60000,"even":10000,"2_red":20000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 90_000}}}""", (await ReceiveC5Async(page, code: 102)).ToJsonString());

        // Refused bets move nothing: below the least; more than the wallet holds; a gate the page does not name.
        await SendC5Async(page, """{"code":200,"gameId":"xd_77786","tableId":"77786","bets":[{"type":"odd","amount":5000}]}""");
        await ReceiveC5Async(page, code: 1);
        await SendC5Async(page, $$"""{"code":200,"gameId":"xd_77786","tableId":"77786","bets":[{"type":"odd","amount":{{Grant}}}]}""");
        Assert.Equal("Số dư của bạn không đủ", (await ReceiveC5Async(page, code: 1))["message"]!.GetValue<string>());
        await SendC5Async(page, """{"code":200,"gameId":"xd_77786","tableId":"77786","bets":[{"type":"EVEN","amount":10000}]}""");
        Assert.Equal("Cược không hợp lệ", (await ReceiveC5Async(page, code: 1))["message"]!.GetValue<string>());
        Assert.Equal(Grant - 90_000, await MainBalanceAsync(host, "xdc001"));

        // A second page sees our players' money on the table, and how many bet. The table is read again every 500 ms: one read between the
        // two bets above shows 4 đỏ at 50,000 with three gates already — the page waits for the read that holds both.
        using var other = await ConnectC5Async(host, $"?gameId=xd_77786&token={await TicketOfAsync(host, bob)}&tableId=77786");
        var seen = await ReceiveBauCuaAsync(
            other, frame => frame["code"]!.GetValue<int>() == 101 && frame["tableBets"]?["4_red"]?.GetValue<long>() == 60_000);
        Assert.Equal("""{"4_red":60000,"even":10000,"2_red":20000}""", seen["tableBets"]!.ToJsonString());
        Assert.Equal(1, seen["players"]!.GetValue<int>());

        // The second player bets Chẵn and Lẻ in one round — the page lets it (no exclusive gates, XC3): the day's one real winner.
        await SendC5Async(other, """{"code":200,"gameId":"xd_77786","tableId":"77786","bets":[{"type":"even","amount":20000},{"type":"odd","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"even":20000,"odd":10000}}""", (await ReceiveBauCuaAsync(other, frame => frame["code"]!.GetValue<int>() == 103)).ToJsonString());

        // Back mid-round: the opening shows the page its own bets.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?gameId=xd_77786&token={await TicketOfAsync(host, alice)}&tableId=77786");
        Assert.Equal("""{"4_red":60000,"even":10000,"2_red":20000}""", (await ReceiveC5Async(back, code: 100))["userBets"]!.ToJsonString());

        // Our close: the round's window moved into the past; the driver closes it, the page reads locked.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        var locked = await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "locked");
        Assert.False(locked.ContainsKey("timer"));

        // The Dealer opens: two red faces. Shown in the page's "result" state, then each gate's win after the settlement — Chẵn 1.96,
        // Sấp Đôi 2.55, 4 Đỏ lost — then the balance.
        await feed.RevealAsync(XocDiaTechplay, session, "2", Ct);
        var shown = await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "result");
        Assert.Equal("2", shown["result"]!.GetValue<string>());
        Assert.Equal("""{"code":104,"result":"2","win":{"even":19600,"2_red":51000}}""", (await ReceiveC5Async(back, code: 104)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 19_400}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());
        Assert.Equal(Grant - 19_400, await MainBalanceAsync(host, "xdc001"));
        Assert.Equal("""{"code":104,"result":"2","win":{"even":39200}}""", (await ReceiveBauCuaAsync(other, frame => frame["code"]!.GetValue<int>() == 104)).ToJsonString());
        Assert.Equal(Grant + 9_200, await MainBalanceAsync(host, "xdc002"));

        // The page's win ranking, on the game host: the day's real winners — Bob +9 200; Alice lost, not listed.
        using (var web = host.Server.CreateClient())
        {
            Assert.Equal(
                """{"status":0,"code":0,"data":[{"displayName":"xdcshow2","total":9200}]}""",
                await web.GetStringAsync(new Uri("/api100/gameapi/public/ranking?gameId=321", UriKind.Relative), Ct));
        }

        // The page's popup: its own bets of the round, priced gate by gate.
        await SendC5Async(back, """{"code":211,"gameId":"xd_77786","tableId":"77786"}""");
        var history = (await ReceiveC5Async(back, code: 106))["bets"]!.AsArray();
        Assert.Equal(
            ["4_red:LOSE:60000:0", "even:WIN:10000:19600", "2_red:WIN:20000:51000"],
            history.Select(bet => $"{bet!["betOption"]!.GetValue<string>()}:{bet["status"]!.GetValue<string>()}:{bet["betAmount"]!.GetValue<long>()}:{bet["winAmount"]!.GetValue<long>()}"));
        Assert.All(history, bet => Assert.Equal((session, "2"), (bet!["roundNumber"]!.GetValue<long>(), bet["roundResult"]!.GetValue<string>())));

        // Our chat room, the one the opening named: a line comes back to the whole room, its sender too.
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "xocdia_77786");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "xocdia_77786");
        foreach (var chat in new[] { aliceChat, bobChat })
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        }

        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"Chẵn đi ae","senderUserId":"xdcshow2","type":"MESSAGE"}}""");
        Assert.Equal("BACK_MESSAGE xdcshow2 MESSAGE Chẵn đi ae", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_MESSAGE")));
        Assert.Equal("BACK_MESSAGE xdcshow2 MESSAGE Chẵn đi ae", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_MESSAGE")));

        // The page's own limits: a word over 8, a line over its box's 60 — refused to its sender alone.
        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"ngonnnnnn","senderUserId":"xdcshow2","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(bobChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());
        var sixtyOne = string.Join(' ', Enumerable.Repeat("chẵn", 12)) + " a";
        Assert.Equal(61, sixtyOne.Length);
        await SendC5Async(bobChat, $$$"""{"type":"FRONT_MESSAGE","body":{"message":"{{{sixtyOne}}}","senderUserId":"xdcshow2","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(bobChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());

        // A tip, a gift of the page's, in real coins: the balance after it — and the room is told who tipped what.
        await SendC5Async(back, """{"amount":10000,"code":201,"gameId":"xd_77786","roomId":"xocdia_77786","tableId":"77786"}""");
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 29_400}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());
        Assert.Equal(Grant - 29_400, await MainBalanceAsync(host, "xdc001"));
        // owner 2026-11-17: the tip's label is the dealer it names (the fake feed's "Fake"), not the amount label.
        Assert.Equal("BACK_USER_EVENT xdcshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_USER_EVENT")));
        Assert.Equal("BACK_USER_EVENT xdcshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_USER_EVENT")));

        // Not one of the gifts; more than the wallet holds: refused, nothing moved.
        await SendC5Async(back, """{"amount":3000,"code":201,"gameId":"xd_77786","roomId":"xocdia_77786","tableId":"77786"}""");
        Assert.Equal("Quà tặng không hợp lệ", (await ReceiveC5Async(back, code: 1))["message"]!.GetValue<string>());
        await SendC5Async(back, """{"amount":20000000,"code":201,"gameId":"xd_77786","roomId":"xocdia_77786","tableId":"77786"}""");
        Assert.Equal("Số dư của bạn không đủ", (await ReceiveC5Async(back, code: 1))["message"]!.GetValue<string>());
        Assert.Equal(Grant - 29_400, await MainBalanceAsync(host, "xdc001"));

        // The day's tippers, as the page's ranking reads them.
        await SendC5Async(back, """{"code":216,"gameId":"xd_77786","tableId":"77786","type":"day","date":"2026-11-17"}""");
        Assert.Equal("""{"code":114,"data":[{"displayName":"xdcshow1","amount":10000}]}""", (await ReceiveC5Async(back, code: 114)).ToJsonString());

        // A round refunded by the operator: its result, when it comes, tells nothing won — and the refunded balance.
        var refunded = session + 1;
        await feed.OpenAsync(XocDiaTechplay, refunded, TimeSpan.FromMinutes(1), Ct);
        var third = (await UntilLiveAsync(() => desk.TableOf(XocDiaTechplay)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == refunded ? open : null)).Id;
        await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting");
        await SendC5Async(back, """{"code":200,"gameId":"xd_77786","tableId":"77786","bets":[{"type":"odd","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"odd":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 39_400}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());
        await ShiftLiveRoundAsync(host, third, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(XocDiaTechplay)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == third ? closed : null);
        Assert.True(await host.Services.GetRequiredService<LiveBetStore>().VoidByOperatorAsync(third, "the tests", Ct));
        Assert.Equal(Grant - 29_400, await MainBalanceAsync(host, "xdc001"));
        await feed.RevealAsync(XocDiaTechplay, refunded, "1", Ct);
        Assert.Equal("""{"code":104,"result":"1","win":{}}""", (await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 104)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 29_400}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());

        // The ledger agrees with the rounds and the tip: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }
}
