using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// Step C4 of docs/cong/THIET-KE-C5-DOI-B.md (§2.7): what a generation-B page reads beyond its seat's Sunwin frames — its balance, in the 100
/// and in a 102 after a bet, a tip and a round it had money on, each as the ledger has it after the money's COMMIT; the Dealer round's number
/// as <c>roundId</c> at Xóc Đĩa, Tài Xỉu JP and Bầu Cua — and that a Sunwin page is told none of it. On the real database, the Dealer faked by
/// the core's feed.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>The tables whose seats told no balance on any wire before step C4: Rồng Hổ, Sicbo, Baccarat, Tài Xỉu JP, Long Bảo.</summary>
    private static readonly short[] BalanceToldFromC4 = [320, 322, 324, 327, 328];

    /// <summary>The tables whose seats told no <c>roundId</c> on any wire before step C4: Xóc Đĩa, Bầu Cua, Tài Xỉu JP.</summary>
    private static readonly short[] RoundIdToldFromC4 = [321, 323, 327];

    /// <summary>A Dealer result each table's gate in <see cref="GenerationBC5Tables"/> wins on (the lanes' own tests' results).</summary>
    private static readonly Dictionary<short, string> GenerationBC5Wins = new()
    {
        [320] = "dragon",
        [321] = "2",
        [322] = "456",
        [323] = "chicken-chicken-crab",
        [324] = "2-1-s1v5:s3v5-s3v1:s2v7-",
        [327] = "2,5,6",
        [328] = BankerBySixOnAPerfectPair,
    };

    /// <summary>
    /// At the five tables that told no balance before C4, a generation-B page is told its balance: in its 100; in the 102 right after the 103
    /// of a bet taken (the balance the bet's own transaction gave back); after a tip taken at the three that take tips; and right after the
    /// 104 of a round it won — each the main balance the ledger has when the frame is read.
    /// </summary>
    [Fact]
    public async Task A_generation_b_page_of_five_c5_tables_is_told_its_balance_in_100_and_after_a_bet_a_tip_and_a_round_it_won_as_the_ledger_has_it()
    {
        await using var host = await GenerationBC5HostAsync();
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var switches = new GameSwitchStore(host.Db.App);
        var player = await host.SignUpAsync("c5genb13", "c5genbshow13");

        var first = feed.NextSessionId();
        foreach (var (table, index) in GenerationBC5Tables.Where(table => BalanceToldFromC4.Contains(table.GameId)).Select((table, index) => (table, index)))
        {
            Assert.NotNull(await switches.SetAsync(table.GameId, open: true, "the tests", "open for the tests", Ct));
            var session = first + index;
            await feed.OpenAsync(table.GameId, session, TimeSpan.FromMinutes(1), Ct);
            var round = (await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open
                && open.SessionId == session ? open : null)).Id;
            using var page = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId={table.TableId}&gameId={table.PageGameId}");

            var opening = await ReceiveC5Async(page, code: 100);
            Assert.Equal((table.GameId, (long?)await MainBalanceAsync(host, "c5genb13")), (table.GameId, opening["balance"]?.GetValue<long>()));

            await SendC5Async(page, BetOf(table, table.PageGameId, table.Amount));
            await ReceiveC5Async(page, code: 103);
            Assert.Equal((table.GameId, $"102 {await MainBalanceAsync(host, "c5genb13")}"), (table.GameId, BalanceFrameOf(await ReceiveC5Async(page))));

            if (TipOf(table) is { } tip)
            {
                var beforeTip = await MainBalanceAsync(host, "c5genb13");
                await SendC5Async(page, tip);
                var told = await ReceiveC5Async(page, code: 102);
                Assert.Equal((table.GameId, beforeTip - 10_000), (table.GameId, await MainBalanceAsync(host, "c5genb13")));
                Assert.Equal((table.GameId, $"102 {beforeTip - 10_000}"), (table.GameId, BalanceFrameOf(told)));
            }

            var beforeResult = await MainBalanceAsync(host, "c5genb13");
            await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
            await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
            await feed.RevealAsync(table.GameId, session, GenerationBC5Wins[table.GameId], Ct);

            await NextC5Async(page, frame => CodeOf(frame) == 104);
            var afterResult = await ReceiveC5Async(page);
            var won = await MainBalanceAsync(host, "c5genb13");
            Assert.Equal((table.GameId, $"102 {won}"), (table.GameId, BalanceFrameOf(afterResult)));
            Assert.True(won > beforeResult, $"{table.GameId}: the round was won, the balance went from {beforeResult} to {won}");
        }
    }

    /// <summary>
    /// At Xóc Đĩa, Bầu Cua and Tài Xỉu JP a generation-B page tells a new round by a change of <c>roundId</c>: its 100, its 101s and its 104
    /// carry the Dealer round's number, as a string; the next round's 101 the next one's.
    /// </summary>
    [Fact]
    public async Task A_generation_b_page_of_xoc_dia_bau_cua_and_tai_xiu_jp_is_told_the_dealer_rounds_number_as_its_round_id()
    {
        await using var host = await GenerationBC5HostAsync();
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var switches = new GameSwitchStore(host.Db.App);
        var player = await host.SignUpAsync("c5genb14", "c5genbshow14");

        var first = feed.NextSessionId();
        foreach (var (table, index) in GenerationBC5Tables.Where(table => RoundIdToldFromC4.Contains(table.GameId)).Select((table, index) => (table, index)))
        {
            Assert.NotNull(await switches.SetAsync(table.GameId, open: true, "the tests", "open for the tests", Ct));
            var session = first + index;
            var said = session.ToString(CultureInfo.InvariantCulture);
            await feed.OpenAsync(table.GameId, session, TimeSpan.FromMinutes(1), Ct);
            var round = (await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open
                && open.SessionId == session ? open : null)).Id;
            using var page = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId={table.TableId}&gameId={table.PageGameId}");

            Assert.Equal((table.GameId, said), (table.GameId, (await ReceiveC5Async(page, code: 100))["roundId"]?.GetValue<string>()));
            Assert.Equal((table.GameId, said), (table.GameId, (await ReceiveC5Async(page, code: 101))["roundId"]?.GetValue<string>()));

            await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
            await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
            await feed.RevealAsync(table.GameId, session, GenerationBC5Wins[table.GameId], Ct);
            Assert.Equal((table.GameId, said), (table.GameId, (await NextC5Async(page, frame => CodeOf(frame) == 104))["roundId"]?.GetValue<string>()));

            // The next Dealer round: a 101 that names another round names it.
            var next = first + 100 + index;
            await feed.OpenAsync(table.GameId, next, TimeSpan.FromMinutes(1), Ct);
            var update = await NextC5Async(page, frame => CodeOf(frame) == 101 && frame["roundId"]?.GetValue<string>() != said);
            Assert.Equal((table.GameId, next.ToString(CultureInfo.InvariantCulture)), (table.GameId, update["roundId"]?.GetValue<string>()));
        }
    }

    /// <summary>
    /// A Sunwin page is told none of it (the lead's condition, §8.1 question 2): at the five tables no balance in the 100 and no 102 after a
    /// bet taken or after the 104 of a round it won; at Xóc Đĩa, Bầu Cua and Tài Xỉu JP no <c>roundId</c> in the 100, the 101 or the 104.
    /// </summary>
    [Fact]
    public async Task A_sunwin_page_of_the_c5_tables_is_told_no_balance_and_no_round_id_its_seat_did_not_tell_before()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var switches = new GameSwitchStore(host.Db.App);
        var player = await host.SignUpAsync("c5sw15", "c5swshow15");

        var first = feed.NextSessionId();
        var seen = 0;
        foreach (var (table, index) in GenerationBC5Tables.Where(table => table.GameId != 435).Select((table, index) => (table, index)))
        {
            var balance = BalanceToldFromC4.Contains(table.GameId);
            var roundId = RoundIdToldFromC4.Contains(table.GameId);
            Assert.NotNull(await switches.SetAsync(table.GameId, open: true, "the tests", "open for the tests", Ct));
            var session = first + index;
            await feed.OpenAsync(table.GameId, session, TimeSpan.FromMinutes(1), Ct);
            var round = (await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open
                && open.SessionId == session ? open : null)).Id;
            using var page = await ConnectC5Async(host, $"?gameId={table.SunwinGameId}&token={await TicketOfAsync(host, player)}&tableId={table.TableId}");

            var opening = await ReceiveC5Async(page, code: 100);
            var update = await ReceiveC5Async(page, code: 101);
            Assert.False(balance && opening.ContainsKey("balance"), $"{table.GameId}: {opening}");
            Assert.False(roundId && (opening.ContainsKey("roundId") || update.ContainsKey("roundId")), $"{table.GameId}: {opening} {update}");

            if (balance)
            {
                await SendC5Async(page, BetOf(table, table.SunwinGameId!, table.Amount));
                await ReceiveC5Async(page, code: 103);
                Assert.DoesNotContain(102, (await UntilNextUpdateAsync(page)).Select(CodeOf));
            }

            var beforeResult = await MainBalanceAsync(host, "c5sw15");
            await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
            await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
            await feed.RevealAsync(table.GameId, session, GenerationBC5Wins[table.GameId], Ct);
            var result = await NextC5Async(page, frame => CodeOf(frame) == 104);
            Assert.False(roundId && result.ContainsKey("roundId"), $"{table.GameId}: {result}");
            if (balance)
            {
                Assert.DoesNotContain(102, (await UntilNextUpdateAsync(page)).Select(CodeOf));
                Assert.True(await MainBalanceAsync(host, "c5sw15") > beforeResult, $"{table.GameId}: the round was won");
            }

            seen++;
        }

        Assert.Equal(7, seen);
    }

    /// <summary>
    /// The balance a generation-B page is told is one the ledger has (the lead's conditions, rules 12, 19, 20): its 100 waits for a balance
    /// that could not be read — a 101 is told meanwhile, never a 100 with none or with 0 — and a won round's 102 is read after the settlement's
    /// COMMIT. While the settlement waits on the round's row the page is told neither the result nor a balance; once it commits, the 104, then
    /// the 102 of the won balance.
    /// </summary>
    [Fact]
    public async Task A_generation_b_rong_ho_page_is_told_no_balance_it_could_not_read_and_a_won_balance_only_after_the_settlement_commits()
    {
        await using var host = await GenerationBC5HostAsync();
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var player = await host.SignUpAsync("c5genb16", "c5genbshow16");
        var rongHo = GenerationBC5Tables.Single(table => table.GameId == 320);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(rongHo.GameId, open: true, "the tests", "open for the tests", Ct));
        var session = feed.NextSessionId();
        await feed.OpenAsync(rongHo.GameId, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(rongHo.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open
            && open.SessionId == session ? open : null)).Id;

        WebSocket page;
        await using (var locker = await host.Db.Admin.OpenConnectionAsync(Ct))
        {
            // The accounts held by another transaction: the balance read fails at its lock timeout or its budget.
            await using var hold = await locker.BeginTransactionAsync(Ct);
            await using (var take = new NpgsqlCommand("LOCK TABLE ledger.account IN ACCESS EXCLUSIVE MODE", locker, hold))
            {
                await take.ExecuteNonQueryAsync(Ct);
            }

            page = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId={rongHo.TableId}&gameId={rongHo.PageGameId}");
            var meanwhile = await ReceiveC5Async(page);
            Assert.Equal("101 waiting False", $"{CodeOf(meanwhile)} {meanwhile["state"]} {meanwhile.ContainsKey("balance")}");
            await hold.RollbackAsync(Ct);
        }

        using (page)
        {
            Assert.Equal((long?)Grant, (await ReceiveC5Async(page, code: 100))["balance"]?.GetValue<long>());
            await SendC5Async(page, BetOf(rongHo, rongHo.PageGameId, rongHo.Amount));
            await ReceiveC5Async(page, code: 103);
            Assert.Equal($"102 {Grant - rongHo.Amount}", BalanceFrameOf(await ReceiveC5Async(page)));

            await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
            await UntilLiveAsync(() => desk.TableOf(rongHo.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
            await using (var locker = await host.Db.Admin.OpenConnectionAsync(Ct))
            {
                // Hold our round's row: its settlement's transition (Closed to Settled) waits on it.
                await using var hold = await locker.BeginTransactionAsync(Ct);
                int holder;
                await using (var take = new NpgsqlCommand($"SELECT pg_backend_pid() FROM game.live_bet_round WHERE id = {round} FOR UPDATE", locker, hold))
                {
                    holder = (int)(await take.ExecuteScalarAsync(Ct))!;
                }

                await feed.RevealAsync(rongHo.GameId, session, GenerationBC5Wins[rongHo.GameId], Ct);
                await UntilAsync(() => BlockedByAsync(host, holder), TimeSpan.FromSeconds(60));

                // The table has the Dealer's result — the seat could show it — while our round's settlement waits.
                await UntilLiveAsync(() => desk.TableOf(rongHo.GameId)?.Table is { Dealer: { ResultIn: true } dealer, Round: { Status: LiveBetRoundStatus.Closed } }
                    && dealer.SessionId == session ? dealer : null);

                // Every frame told until one comes 3 s later (the frames before the hold, still unread, too; a tell a second at most): neither
                // the result nor a balance.
                var told = new List<int>();
                var held = System.Diagnostics.Stopwatch.StartNew();
                while (held.Elapsed < TimeSpan.FromSeconds(3))
                {
                    told.Add(CodeOf(await ReceiveC5Async(page)));
                }

                Assert.DoesNotContain(104, told);
                Assert.DoesNotContain(102, told);
                await hold.RollbackAsync(Ct);
            }

            await NextC5Async(page, frame => CodeOf(frame) == 104);
            var afterResult = await ReceiveC5Async(page);
            Assert.Equal(Grant + rongHo.Amount, await MainBalanceAsync(host, "c5genb16"));
            Assert.Equal($"102 {Grant + rongHo.Amount}", BalanceFrameOf(afterResult));
        }
    }

    private Task<GameHostOverDatabase> GenerationBC5HostAsync() =>
        HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
            });

    /// <summary>A gift of 10 000 at the tables that take tips (the lanes' own tests' commands, the page's id), null at the others.</summary>
    private static string? TipOf(GenerationBC5Table table) => table.GameId switch
    {
        320 => $$"""{"code":201,"tableId":"314","roomId":"dragontiger_314","amount":10000,"gameId":"{{table.PageGameId}}"}""",
        322 => $$"""{"code":201,"roomId":"sicbo_77783","tableId":"77783","gameId":"{{table.PageGameId}}","amount":10000}""",
        327 => $$"""{"code":201,"tableId":"77782","roomId":"sicbo_77782","amount":10000,"gameId":"{{table.PageGameId}}"}""",
        _ => null,
    };

    private static int CodeOf(JsonObject frame) => frame["code"]!.GetValue<int>();

    /// <summary>A frame as "code balance": "102 9990000" for a 102, whatever else for another, to fail on.</summary>
    private static string BalanceFrameOf(JsonObject frame) => $"{CodeOf(frame)} {frame["balance"]}";

    /// <summary>The page's next frame <paramref name="wanted"/> wants, the frames before it skipped: a hundred and twenty at most.</summary>
    private static async Task<JsonObject> NextC5Async(WebSocket page, Func<JsonObject, bool> wanted)
    {
        for (var seen = 0; seen < 120; seen++)
        {
            var frame = await ReceiveC5Async(page);
            if (wanted(frame))
            {
                return frame;
            }
        }

        throw new InvalidOperationException("No such frame in 120.");
    }

    /// <summary>The page's frames up to and with its next 101: what a tell sends after the one it is in, the table's next tell begins with.</summary>
    private static async Task<List<JsonObject>> UntilNextUpdateAsync(WebSocket page)
    {
        var frames = new List<JsonObject>();
        while (frames.Count < 40)
        {
            var frame = await ReceiveC5Async(page);
            frames.Add(frame);
            if (CodeOf(frame) == 101)
            {
                return frames;
            }
        }

        throw new InvalidOperationException("No 101 in 40 frames.");
    }
}
