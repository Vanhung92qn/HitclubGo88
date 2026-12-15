using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.KimCuong.AnyTwo;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B bet history (Pha 3, C7a; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.5) through the real API of a hitclub portal, on a
/// real database: <c>GET {bet_history_url}/?from=&amp;size=&amp;game_id=vgmn_N</c> with the session in <c>X-TOKEN</c>, as
/// [H] T075/SlotLSCView.showData sends it, for the four games. Every key as the cells read it, every number against the rows written,
/// the session holder's rows alone, a page and its total, and no data for a session the server does not know.
/// </summary>
public sealed partial class GenBBetHistoryTests(PostgresFixture fixture)
{
    private const string Password = "secret123";

    /// <summary>A pair of queens (a win) and a hand that pays nothing: Mini Poker's card codes (SlotEndpointContractTests).</summary>
    private static readonly short[] Queens = [44, 45, 28, 22, 9];
    private static readonly short[] Nothing = [4, 13, 22, 31, 36];

    /// <summary>Nine Reds: every line of Kim Cương AnyTwo pays three of a kind.</summary>
    private static readonly short[] NineReds = [.. Enumerable.Repeat(KimCuongAnyTwoMachine.Red, 9)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tai_xiu_s_history_is_the_session_holders_settled_rounds_with_their_dice_net_and_jackpot_share()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histtx01", "histshowtx1");
        var other = await SignUpAsync(api, "histtx02", "histshowtx2");

        // Four rounds: two settled (sid 501, 502), one closed and not yet settled (503), one voided (504). The first popped Tài's
        // jackpot: the player's share 1,234 (a wallet's), a crowd name's beside it.
        await LayEndedRoundsAsync(
            api.Db,
            $"""
            INSERT INTO game.round (id, game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at, closed_at, settled_at,
                                    voided_at, die1, die2, die3, matched) OVERRIDING SYSTEM VALUE
            VALUES (1, 100, 501, 3, 50000, 10000, 100, 1000, '2026-12-14T01:00:00Z', '2026-12-14T01:00:50Z', '2026-12-14T01:00:50Z', '2026-12-14T01:01:00Z', NULL, 6, 5, 4, 20000),
                   (2, 100, 502, 3, 50000, 10000, 100, 1000, '2026-12-14T01:02:00Z', '2026-12-14T01:02:50Z', '2026-12-14T01:02:50Z', '2026-12-14T01:03:00Z', NULL, 1, 2, 3, 20000),
                   (3, 100, 503, 2, 50000, 10000, 100, 1000, '2026-12-14T01:04:00Z', '2026-12-14T01:04:50Z', '2026-12-14T01:04:50Z', NULL, NULL, 2, 2, 2, 5000),
                   (4, 100, 504, 4, 50000, 10000, 100, 1000, '2026-12-14T01:06:00Z', '2026-12-14T01:06:50Z', '2026-12-14T01:06:50Z', NULL, '2026-12-14T01:07:00Z', NULL, NULL, NULL, NULL);
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake, placed_at)
            VALUES (1, {me.PlayerId}, 1, 30000, 2, 10000, 39800, 200, '2026-12-14T01:00:10Z'),
                   (1, {other.PlayerId}, 2, 20000, 1, 0, 0, 0, '2026-12-14T01:00:20Z'),
                   (2, {me.PlayerId}, 1, 20000, 1, 0, 0, 0, '2026-12-14T01:02:10Z'),
                   (2, {other.PlayerId}, 2, 20000, 1, 0, 39800, 200, '2026-12-14T01:02:20Z'),
                   (3, {me.PlayerId}, 2, 5000, 1, 0, 9900, 100, '2026-12-14T01:04:10Z');
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets, placed_at)
            VALUES (4, {me.PlayerId}, 1, 7000, 1, '2026-12-14T01:06:10Z');
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES (100, 1, 501, 1, '2026-12-14T01:00:30Z', 'the tests', 2, '2026-12-14T01:00:50Z', 50000000, ARRAY[6, 5, 4]::smallint[]);
            INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet)
            SELECT k.id, v.player_id, v.name, v.stake, v.won, v.wallet
              FROM game.jackpot_pop AS k,
                   (VALUES ({me.PlayerId}, 'histshowtx1', 20000::bigint, 1234::bigint, true), (987654321, 'a crowd name', 5000, 300, false))
                     AS v (player_id, name, stake, won, wallet)
             WHERE k.round_id = 1;
            """);

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100");

        var (rows, total) = AssertPage(page);
        Assert.Equal(2, total);
        Assert.Equal(2, rows.Count);
        // Newest first. 502: Tài 20,000 lost, nothing back. 501: 10,000 back unmatched, 39,800 paid, the pop's 1,234: +21,034.
        AssertTaiXiuRow(rows[0], 502, "2026-12-14T01:02:10Z", 20_000, -20_000, "Tổng đặt Tài 20,000 - Hoàn trả 0 - Nhận 0", "Lose", (1, 2, 3));
        AssertTaiXiuRow(
            rows[1], 501, "2026-12-14T01:00:10Z", 30_000, 21_034, "Tổng đặt Tài 30,000 - Hoàn trả 10,000 - Nhận 39,800 - Jackpot 1,234", "Win", (6, 5, 4));

        // A page of one, skipping one: the older round, the same total.
        using var second = await HistoryAsync(client, me.Session, from: 1, size: 1, "vgmn_100");
        var (secondRows, secondTotal) = AssertPage(second);
        Assert.Equal(2, secondTotal);
        Assert.Equal(501, Assert.Single(secondRows).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's own: its one settled win, no share of the pop.
        using var theirs = await HistoryAsync(client, other.Session, from: 0, size: 6, "vgmn_100");
        var (theirRows, theirTotal) = AssertPage(theirs);
        Assert.Equal(2, theirTotal);
        Assert.Equal([502L, 501L], theirRows.Select(row => row.GetProperty("_source").GetProperty("id").GetInt64()));
        Assert.Equal(19_800, theirRows[0].GetProperty("_source").GetProperty("game_winlost").GetInt64());
        Assert.Equal("Tổng đặt Xỉu 20,000 - Hoàn trả 0 - Nhận 39,800", theirRows[0].GetProperty("_source").GetProperty("game_your_bet").GetString());
    }

    /// <summary>
    /// Tài Xỉu MD5's history (<c>vgmn_101</c>; HOP-DONG-TAI-XIU-MD5.md §8, the lane's M3c): the session holder's rounds of 2100 that ended —
    /// settled with their dice, and refunded whole as a row of its own: its stake back, a net of 0, no dice (T106/LSCTXItemMD5.ts:35-59
    /// hides them). A round waiting to be paid is not there, and neither version's rounds are in the other's history.
    /// </summary>
    [Fact]
    public async Task Tai_xiu_md5_s_history_is_the_session_holders_settled_and_refunded_rounds_of_2100_alone()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histmd501", "histshowmd1");
        var other = await SignUpAsync(api, "histmd502", "histshowmd2");

        // Of 2100: settled (601, 602), refunded whole (604, frozen while taking bets), and the one live round (uq_round_live): closed, its
        // payouts written, not yet paid (603). Of 100: one settled (606).
        await LayEndedRoundsAsync(
            api.Db,
            $"""
            INSERT INTO game.round (id, game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at, closed_at, settled_at,
                                    voided_at, die1, die2, die3, matched) OVERRIDING SYSTEM VALUE
            VALUES (11, 2100, 601, 3, 50000, 15000, 0, 1000, '2026-12-14T02:00:00Z', '2026-12-14T02:00:50Z', '2026-12-14T02:00:50Z', '2026-12-14T02:00:59Z', NULL, 6, 5, 4, 0),
                   (12, 2100, 602, 3, 50000, 15000, 0, 1000, '2026-12-14T02:02:00Z', '2026-12-14T02:02:50Z', '2026-12-14T02:02:50Z', '2026-12-14T02:02:59Z', NULL, 1, 2, 3, 0),
                   (13, 2100, 603, 2, 50000, 15000, 0, 1000, '2026-12-14T02:04:00Z', '2026-12-14T02:04:50Z', '2026-12-14T02:04:50Z', NULL, NULL, 2, 2, 2, 0),
                   (14, 2100, 604, 4, 50000, 15000, 0, 1000, '2026-12-14T02:06:00Z', '2026-12-14T02:06:50Z', '2026-12-14T02:06:20Z', NULL, '2026-12-14T02:06:30Z', NULL, NULL, NULL, NULL),
                   (16, 100, 606, 3, 50000, 10000, 100, 1000, '2026-12-14T02:10:00Z', '2026-12-14T02:10:50Z', '2026-12-14T02:10:50Z', '2026-12-14T02:11:00Z', NULL, 3, 3, 3, 4000);
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake, placed_at)
            VALUES (11, {me.PlayerId}, 1, 10000, 1, 0, 19800, 0, '2026-12-14T02:00:10Z'),
                   (11, {other.PlayerId}, 2, 4000, 1, 0, 0, 0, '2026-12-14T02:00:20Z'),
                   (12, {me.PlayerId}, 2, 5000, 2, 0, 0, 0, '2026-12-14T02:02:10Z'),
                   (13, {me.PlayerId}, 1, 3000, 1, 0, 5940, 0, '2026-12-14T02:04:10Z'),
                   (16, {me.PlayerId}, 2, 2000, 1, 0, 0, 0, '2026-12-14T02:10:10Z');
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets, placed_at)
            VALUES (14, {me.PlayerId}, 1, 7000, 1, '2026-12-14T02:06:10Z');
            """);

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_101");

        var (rows, total) = AssertPage(page);
        Assert.Equal(3, total);
        Assert.Equal(3, rows.Count);
        // Newest first. 604: refunded whole, 7,000 back. 602: Xỉu 5,000 lost. 601: Tài 10,000 won ⌊1.98 × 10,000⌋ = 19,800, +9,800.
        AssertTaiXiuRow(rows[0], 604, "2026-12-14T02:06:10Z", 7_000, 0, "Tổng đặt Tài 7,000 - Hoàn trả 7,000 - Nhận 0", "Draw", null);
        AssertTaiXiuRow(rows[1], 602, "2026-12-14T02:02:10Z", 5_000, -5_000, "Tổng đặt Xỉu 5,000 - Hoàn trả 0 - Nhận 0", "Lose", (1, 2, 3));
        AssertTaiXiuRow(rows[2], 601, "2026-12-14T02:00:10Z", 10_000, 9_800, "Tổng đặt Tài 10,000 - Hoàn trả 0 - Nhận 19,800", "Win", (6, 5, 4));

        // A page of one, skipping two: the oldest, the same total.
        using var last = await HistoryAsync(client, me.Session, from: 2, size: 1, "vgmn_101");
        var (lastRows, lastTotal) = AssertPage(last);
        Assert.Equal(3, lastTotal);
        Assert.Equal(601, Assert.Single(lastRows).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's own: its one loss.
        using var theirs = await HistoryAsync(client, other.Session, from: 0, size: 6, "vgmn_101");
        var (theirRows, theirTotal) = AssertPage(theirs);
        Assert.Equal(1, theirTotal);
        AssertTaiXiuRow(Assert.Single(theirRows), 601, "2026-12-14T02:00:20Z", 4_000, -4_000, "Tổng đặt Xỉu 4,000 - Hoàn trả 0 - Nhận 0", "Lose", (6, 5, 4));

        // Tài Xỉu 100's history: its own round alone — and never a refunded one.
        using var classic = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100");
        var (classicRows, classicTotal) = AssertPage(classic);
        Assert.Equal(1, classicTotal);
        Assert.Equal(606, Assert.Single(classicRows).GetProperty("_source").GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task The_mini_slots_history_is_the_session_holders_spins_with_their_symbols_as_a_json_string()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histslot01", "histshowsl1");
        var other = await SignUpAsync(api, "histslot02", "histshowsl2");
        var mine = await SpinWorldAsync(api, me.PlayerId);
        var theirs = await SpinWorldAsync(api, other.PlayerId);

        var lost = await mine.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Nothing);
        var queens = await mine.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Queens);
        await theirs.SpinAsync(MiniPokerMachine.Gid, 100, [0], Queens);
        // The generation-B Kim Cương: its client asks vgmn_202, the spin runs as 2202.
        var reds = await mine.SpinAsync(SlotMachines.KimCuongAnyTwoGid, 100, [0, 1, 2], NineReds);

        using var poker = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_199");
        var (pokerRows, pokerTotal) = AssertPage(poker);
        Assert.Equal(2, pokerTotal);
        Assert.Equal([queens, lost], pokerRows.Select(row => row.GetProperty("_source").GetProperty("id").GetInt64()));
        foreach (var row in pokerRows)
        {
            await AssertSlotRowAsync(api, row, Queens.Length);
        }

        Assert.Equal(Queens, SymbolsOf(pokerRows[0]));
        Assert.Equal(Nothing, SymbolsOf(pokerRows[1]));
        Assert.Equal("Lose", pokerRows[1].GetProperty("_source").GetProperty("game_ticket_status").GetString());
        Assert.Equal(-1_000, pokerRows[1].GetProperty("_source").GetProperty("game_winlost").GetInt64());

        using var diamonds = await HistoryAsync(client, me.Session, from: 0, size: 5, "vgmn_202");
        var (diamondRows, diamondTotal) = AssertPage(diamonds);
        Assert.Equal(1, diamondTotal);
        var diamond = Assert.Single(diamondRows);
        Assert.Equal(reds, diamond.GetProperty("_source").GetProperty("id").GetInt64());
        await AssertSlotRowAsync(api, diamond, NineReds.Length);
        Assert.Equal(NineReds, SymbolsOf(diamond));
        // Three lines of 100: 300 staked.
        Assert.Equal(300, diamond.GetProperty("_source").GetProperty("game_stake").GetInt64());
        Assert.Equal("Win", diamond.GetProperty("_source").GetProperty("game_ticket_status").GetString());
    }

    [Fact]
    public async Task Tren_duoi_s_history_is_the_session_holders_sessions_one_a_line_an_open_one_running()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histtd01", "histshowtd1");
        var other = await SignUpAsync(api, "histtd02", "histshowtd2");
        await TrenDuoiSessionAsync(api.Db, 7, me.PlayerId, stake: 1_000, status: 2, credit: 2_350, jackpot: null, "2026-12-14T02:00:00Z");
        await TrenDuoiSessionAsync(api.Db, 8, me.PlayerId, stake: 10_000, status: 3, credit: 0, jackpot: 500_000, "2026-12-14T02:05:00Z");
        await TrenDuoiSessionAsync(api.Db, 9, other.PlayerId, stake: 1_000, status: 2, credit: 9_000, jackpot: null, "2026-12-14T02:06:00Z");
        await TrenDuoiSessionAsync(api.Db, 10, me.PlayerId, stake: 50_000, status: 1, credit: 50_000, jackpot: null, "2026-12-14T02:10:00Z");

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_206");

        var (rows, total) = AssertPage(page);
        Assert.Equal(3, total);
        Assert.Equal(3, rows.Count);
        AssertTrenDuoiRow(rows[0], 10, "2026-12-14T02:10:00Z", 50_000, 0, "Running");
        // Lost after its third ace paid 500,000: −10,000 + 500,000.
        AssertTrenDuoiRow(rows[1], 8, "2026-12-14T02:05:00Z", 10_000, 490_000, "Win");
        AssertTrenDuoiRow(rows[2], 7, "2026-12-14T02:00:00Z", 1_000, 1_350, "Win");
    }

    /// <summary>
    /// The history asks a session as every signed-in call does: none, or one the server does not know, is a 401 without <c>data</c> — no
    /// row of anyone, though there are rows to leak.
    /// </summary>
    [Fact]
    public async Task No_session_is_a_401_with_no_row_and_a_game_the_history_does_not_serve_is_an_empty_page()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histnone01", "histshownn1");
        await TrenDuoiSessionAsync(api.Db, 11, me.PlayerId, stake: 1_000, status: 2, credit: 2_000, jackpot: null, "2026-12-14T03:00:00Z");

        foreach (var session in new[] { null, "", "rt_not-a-session" })
        {
            using var refused = await HistoryAsync(client, session, from: 0, size: 6, "vgmn_100");
            var root = refused.RootElement;
            AssertKeys(root, "status", "code", "message");
            Assert.Equal("FAIL", root.GetProperty("status").GetString());
            Assert.Equal(401, root.GetProperty("code").GetInt32());
            Assert.Equal(IdentityMessages.SessionEnded, root.GetProperty("message").GetString());
        }

        // The row is there for the session that holds it.
        using var mine = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_206");
        Assert.Equal(1, AssertPage(mine).Total);

        foreach (var game in new[] { "vgmn_101", "vgmn_2202", "", "100" })
        {
            using var empty = await HistoryAsync(client, me.Session, from: 0, size: 6, game);
            var (rows, total) = AssertPage(empty);
            Assert.Empty(rows);
            Assert.Equal(0, total);
        }
    }

    /// <summary>The profile names the history on the portal's own origin: SlotLSCView appends "/?from=…" to it.</summary>
    [Fact]
    public async Task The_profile_names_the_history_and_the_history_answers_at_it()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histprof01", "histshowpf1");

        using var profile = JsonDocument.Parse(await client.GetStringAsync(new Uri("/ahit?key=1", UriKind.Relative), Ct));
        var url = profile.RootElement.GetProperty("bet_history_url").GetString()!;
        Assert.Equal("https://lab.example/api/history/bets", url);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(url).AbsolutePath + "/?from=0&size=6&game_id=vgmn_206", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-TOKEN", me.Session);
        using var reply = await ReadAsync(await client.SendAsync(request, Ct));
        Assert.Equal(0, AssertPage(reply).Total);
    }

    /// <param name="dice">Null for a round refunded whole: the row has no <c>result</c> (the MD5 cell then hides its dice).</param>
    private static void AssertTaiXiuRow(
        JsonElement row, long sid, string at, long stake, long net, string yourBet, string ticket, (int First, int Second, int Third)? dice)
    {
        if (dice is null)
        {
            AssertKeys(row, "_source");
        }
        else
        {
            AssertKeys(row, "_source", "result");
        }

        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        Assert.Equal(sid, source.GetProperty("id").GetInt64());
        Assert.Equal(DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(), source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal(stake, source.GetProperty("game_stake").GetInt64());
        Assert.Equal(net, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
        Assert.Equal(ticket, source.GetProperty("game_ticket_status").GetString());
        if (dice is null)
        {
            return;
        }

        var result = row.GetProperty("result");
        AssertKeys(result, "dice1", "dice2", "dice3");
        Assert.Equal(dice, (result.GetProperty("dice1").GetInt32(), result.GetProperty("dice2").GetInt32(), result.GetProperty("dice3").GetInt32()));
    }

    private static void AssertTrenDuoiRow(JsonElement row, long session, string at, long stake, long net, string ticket)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_ticket_status");
        Assert.Equal(session, source.GetProperty("id").GetInt64());
        Assert.Equal(DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(), source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal(stake, source.GetProperty("game_stake").GetInt64());
        Assert.Equal(net, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(ticket, source.GetProperty("game_ticket_status").GetString());
    }

    /// <summary>A slot's row against its spin as the store wrote it: when, what left the wallet, the net, and the symbols' count.</summary>
    private static async Task AssertSlotRowAsync(ApiOverDatabase api, JsonElement row, int symbols)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        var id = source.GetProperty("id").GetInt64();
        Assert.Equal(
            await api.Db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM created_at) * 1000)::bigint FROM game.slot_spin WHERE id = {id}"),
            source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal(await api.Db.ScalarAsync<long>($"SELECT total_bet FROM game.slot_spin WHERE id = {id}"), source.GetProperty("game_stake").GetInt64());
        var net = await api.Db.ScalarAsync<long>($"SELECT won + bonus_won + jackpot_won - total_bet FROM game.slot_spin WHERE id = {id}");
        Assert.Equal(net, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(net > 0 ? "Win" : net < 0 ? "Lose" : "Draw", source.GetProperty("game_ticket_status").GetString());
        // A string the client parses unguarded (JSON.parse, no try).
        using var yourBet = JsonDocument.Parse(source.GetProperty("game_your_bet").GetString()!);
        AssertKeys(yourBet.RootElement, "symbols");
        Assert.Equal(symbols, yourBet.RootElement.GetProperty("symbols").GetArrayLength());
    }

    private static short[] SymbolsOf(JsonElement row)
    {
        using var yourBet = JsonDocument.Parse(row.GetProperty("_source").GetProperty("game_your_bet").GetString()!);
        return [.. yourBet.RootElement.GetProperty("symbols").EnumerateArray().Select(symbol => (short)symbol.GetInt32())];
    }

    /// <summary>A reply with a page: <c>data</c> an array and <c>total</c>, besides the status every reply has.</summary>
    private static (List<JsonElement> Rows, long Total) AssertPage(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data", "total");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        return ([.. root.GetProperty("data").EnumerateArray()], root.GetProperty("total").GetInt64());
    }

    /// <summary>As SlotLSCView sends it: the URL, then "/?from=&amp;size=&amp;game_id=", the session in X-TOKEN.</summary>
    private static async Task<JsonDocument> HistoryAsync(HttpClient client, string? session, int from, int size, string game)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/history/bets/?from={from}&size={size}&game_id={game}", UriKind.Relative));
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    /// <summary>
    /// Rounds laid as they ended, in one transaction with the triggers off (as RoundPaidCheckTests and AviatorCrashAdminTests lay theirs):
    /// a position is only ever inserted into an open round, and these are past.
    /// </summary>
    private static async Task LayEndedRoundsAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task TrenDuoiSessionAsync(TestDatabase db, long id, long playerId, long stake, short status, long credit, long? jackpot, string startedAt)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.trenduoi_session (id, game_id, player_id, login_id, stake, status, step, credit, current_card, next_card, auto_dir, aces,
                                                jackpot_won, watch_token, deadline_at, business_day, started_at, ended_at)
            VALUES ({id}, 206, {playerId}, 1, {stake}, {status}, 1, {credit}, 36, 40, 1, 0, {(jackpot is { } j ? j : "NULL")},
                    gen_random_uuid(), now() + interval '2 minutes', '2026-12-14', '{startedAt}', {(status == 1 ? "NULL" : $"'{startedAt}'::timestamptz + interval '1 minute'")})
            """);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <param name="logs">Where the API's log lines go, when a test reads them (C6's warning).</param>
    private async Task<ApiOverDatabase> ApiAsync(CapturedLogs? logs = null) =>
        new(
            await fixture.CreateDatabaseAsync(),
            logs,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStamp()));

    /// <summary>A player and its session: what login hands the client as <c>session_id</c>, the login's refresh token.</summary>
    private static async Task<(long PlayerId, string Session)> SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        var signedIn = signedUp.Value ?? throw new InvalidOperationException(signedUp.Error!.Message);
        return (signedIn.PlayerId, signedIn.Tokens.RefreshToken);
    }

    /// <summary>A player's spins through the real store, each laid as an operator orders it (SlotEndpointContractTests' world).</summary>
    private static async Task<SpinWorld> SpinWorldAsync(ApiOverDatabase api, long playerId)
    {
        var switches = new GameSwitchStore(api.Db.App);
        foreach (var game in new[] { MiniPokerMachine.Gid, SlotMachines.KimCuongAnyTwoGid })
        {
            await switches.SetAsync(game, open: true, "the tests", null, Ct);
        }

        var login = await api.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {playerId}");
        return new SpinWorld(api.Db, playerId, login);
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        }
    }

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }

    private sealed class SpinWorld(TestDatabase db, long player, long login)
    {
        private readonly SlotSpinStore _store = new(
            db.App,
            db.Ledger,
            TimeProvider.System,
            new CryptoRandomSource(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build());

        public async Task<long> SpinAsync(short game, long stake, int[] lines, short[] symbols)
        {
            await using (var order = db.Admin.CreateCommand("INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ($1, $2, $3, 'the tests')"))
            {
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = symbols });
                await order.ExecuteNonQueryAsync(Ct);
            }

            var spin = new SlotSpinOrder(await _store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player, login, stake, lines);
            return (await _store.SpinAsync(spin, Ct)).Taken!.SpinId;
        }
    }
}
