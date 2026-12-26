using System.Text.Json;
using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.BatMon;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.TamHoa;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Identity.Tests;

/// <summary>
/// The all-games tab of the account popup (ticket C, C2a; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9) through the real API of a hitclub portal,
/// its rounds played through each game's real store: <c>GET {bet_history_url}/?from=&amp;size=</c> with no <c>game_id</c> and no <c>prefix</c>
/// (T075/SlotLSCView.ts:56-68), each row's keys as T625/LSCAllItem.ts:46-204 reads them — the name gameNameConvert knows or the game's own,
/// the client's id of the game, the balance after the round against the real one, text only where the cell prints text —, the session
/// holder's rounds alone, newest first, a page and its total.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    [Fact]
    public async Task The_all_games_tab_is_a_row_a_round_of_every_game_with_its_clients_name_and_id_and_the_balance_after_it()
    {
        await using var api = await BonusApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histall01", "histshowal1");
        var other = await SignUpAsync(api, "histall02", "histshowal2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);
        var balance = 1_000_000L;

        // Bát Môn 601: gate 2 x4 (10,000), gate 4 lost (3,000): +27,000.
        var batMon = await BatMonWorld.CreateAsync(api.Db, Ct);
        var batMonLease = await batMon.LeaseAsync(cancellationToken: Ct);
        var batMonRound = await batMon.OpenAsync(batMonLease, Ct);
        await batMon.TakeAsync(batMonRound.Id, mine, Ct, (2, 10_000), (4, 3_000));
        await batMon.CloseAndSettleOnAsync(batMonLease, batMonRound.Id, [2, 2, 5, 7], [2, 0, 5, 1], Ct);
        var afterBatMon = await batMon.BalanceAsync(mine.Main, Ct);
        Assert.Equal(balance + 27_000, afterBatMon);

        // Tài Xỉu 100: Tài 6,000 against their Xỉu 3,000, Tài wins: 3,000 back by balancing, 2,940 paid (rake 60).
        var taiXiu = new TaiXiuWorld(api.Db);
        var taiXiuLease = await taiXiu.LeaseAsync(cancellationToken: Ct);
        var taiXiuRound = await taiXiu.OpenAsync(taiXiuLease, Ct);
        await taiXiu.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(taiXiuRound.Id, TaiXiuWorld.Bet(mine, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(theirs, TaiXiuSide.Xiu, 3_000)), Ct);
        await taiXiu.MakeDueAsync(taiXiuRound.Id, Ct);
        Assert.True(await taiXiu.Store.CloseAsync(taiXiuLease, taiXiuRound.Id, Thirteen, Ct));
        Assert.True(await taiXiu.Store.SettleAsync(taiXiuLease, taiXiuRound.Id, Ct));
        var afterTaiXiu = await taiXiu.BalanceAsync(mine.Main, Ct);
        Assert.Equal(afterBatMon + 2_940, afterTaiXiu);

        // Tam Hoa 602: gate 1 5,000, lost on gate 3.
        var tamHoa = await TamHoaWorld.CreateAsync(api.Db, Ct);
        var tamHoaLease = await tamHoa.LeaseAsync(cancellationToken: Ct);
        var tamHoaRound = await tamHoa.OpenAsync(tamHoaLease, Ct);
        await tamHoa.TakeAsync(tamHoaRound.Id, mine, Ct, (1, 5_000));
        await tamHoa.CloseAndSettleOnAsync(tamHoaLease, tamHoaRound.Id, 3, Ct);
        var afterTamHoa = await tamHoa.BalanceAsync(mine.Main, Ct);
        Assert.Equal(afterTaiXiu - 5_000, afterTamHoa);

        using var page = await AllGamesAsync(client, me.Session, "/?from=0&size=5");
        var (rows, total) = AssertPage(page);
        Assert.Equal(3, total);
        Assert.Equal(3, rows.Count);
        // Tam Hoa: gameNameConvert's "Tam Hoa" (Tam Quốc Đại Chiến), not in allowShowGameYourBet: no text.
        AssertAllGamesRow(rows[0], Number(tamHoaRound.Counter), "Tam Hoa", "vgmn_89", 5_000, -5_000, afterTamHoa, "Lose", yourBet: null);
        // Tài Xỉu: no key in gameNameConvert, its own name; the cell breaks its text at "Tổng đặt" and "Nhận ". Half of the 6,000 came back
        // unmatched, so the staked column is the 3,000 that played, which the 2,940 won is paid on (ticket 06, item 1).
        AssertAllGamesRow(
            rows[1], Number(taiXiuRound.Sid), "Tài Xỉu", "vgmn_100", 3_000, 2_940, afterTaiXiu, "Win", "Đặt Tài(6,000), Hoàn 3,000, Kết quả : 2-5-6(Tài)");
        AssertAllGamesRow(rows[2], Number(batMonRound.Counter), "Bát Môn", "vgmn_99", 13_000, 27_000, afterBatMon, "Win", yourBet: null);

        // A page of one, after one: the middle row, the same total (the client's page count).
        using var second = await AllGamesAsync(client, me.Session, "/?from=1&size=1");
        var (secondRows, secondTotal) = AssertPage(second);
        Assert.Equal(3, secondTotal);
        Assert.Equal(Number(taiXiuRound.Sid), Assert.Single(secondRows).GetProperty("_source").GetProperty("id").GetString());

        // The other player's own: its Xỉu.
        using var theirPage = await AllGamesAsync(client, other.Session, "/?from=0&size=5");
        var (theirRows, theirTotal) = AssertPage(theirPage);
        Assert.Equal(1, theirTotal);
        AssertAllGamesRow(
            Assert.Single(theirRows), Number(taiXiuRound.Sid), "Tài Xỉu", "vgmn_100", 3_000, -3_000, 997_000, "Lose", "Đặt Xỉu(3,000), Kết quả : 2-5-6(Tài)");

        // The "Live Casino" tab (prefix=lc) is not the all-games tab: an empty page, as before.
        using var liveCasino = await AllGamesAsync(client, me.Session, "/?from=0&size=5&prefix=lc");
        var (liveRows, liveTotal) = AssertPage(liveCasino);
        Assert.Empty(liveRows);
        Assert.Equal(0, liveTotal);

        // A session the server does not know: no data.
        foreach (var session in new[] { null, "", "rt_not-a-session" })
        {
            using var refused = await AllGamesAsync(client, session, "/?from=0&size=5");
            AssertKeys(refused.RootElement, "status", "code", "message");
            Assert.Equal(401, refused.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(IdentityMessages.SessionEnded, refused.RootElement.GetProperty("message").GetString());
        }
    }

    /// <summary>
    /// A round voided and refunded, and a Tài Xỉu bet whose whole stake came back by balancing (ticket C, C2b; the lead, Q1, Q2): rows the cell
    /// writes "Huỷ" for, in white over the net (T625/LSCAllItem.ts:74-77) — "Cancel" and "REFUND" —, what was put in their stake, a net of 0,
    /// the balance the refund left; a voided round's text says what was put in and no result.
    /// </summary>
    [Fact]
    public async Task A_voided_round_and_a_bet_given_back_whole_are_rows_the_cell_writes_huy_for()
    {
        await using var api = await BonusApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histvoid01", "histshowvo1");
        var mine = await BettorAsync(api, me.PlayerId);
        const long balance = 1_000_000L;

        // Bát Môn 601: gate 6 4,000, frozen and refunded.
        var batMon = await BatMonWorld.CreateAsync(api.Db, Ct);
        var batMonLease = await batMon.LeaseAsync(cancellationToken: Ct);
        var batMonRound = await batMon.OpenAsync(batMonLease, Ct);
        await batMon.TakeAsync(batMonRound.Id, mine, Ct, (6, 4_000));
        Assert.True(await batMon.Store.FreezeForVoidAsync(batMonLease, batMonRound.Id, Ct));
        Assert.True(await batMon.Store.VoidAsync(batMonLease, batMonRound.Id, Ct));

        // Tài Xỉu 100: Xỉu 2,000, frozen and refunded; then Tài 3,000 alone on its side, settled — all of it back by balancing.
        var taiXiu = new TaiXiuWorld(api.Db);
        var taiXiuLease = await taiXiu.LeaseAsync(cancellationToken: Ct);
        var voided = await taiXiu.OpenAsync(taiXiuLease, Ct);
        await taiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(voided.Id, TaiXiuWorld.Bet(mine, TaiXiuSide.Xiu, 2_000)), Ct);
        Assert.True(await taiXiu.Store.FreezeForVoidAsync(taiXiuLease, voided.Id, Ct));
        Assert.True(await taiXiu.Store.VoidAsync(taiXiuLease, voided.Id, Ct));
        var alone = await taiXiu.OpenAsync(taiXiuLease, Ct);
        await taiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(alone.Id, TaiXiuWorld.Bet(mine, TaiXiuSide.Tai, 3_000)), Ct);
        await taiXiu.MakeDueAsync(alone.Id, Ct);
        Assert.True(await taiXiu.Store.CloseAsync(taiXiuLease, alone.Id, Thirteen, Ct));
        Assert.True(await taiXiu.Store.SettleAsync(taiXiuLease, alone.Id, Ct));
        Assert.Equal(balance, await taiXiu.BalanceAsync(mine.Main, Ct));

        using var page = await AllGamesAsync(client, me.Session, "/?from=0&size=5");
        var (rows, total) = AssertPage(page);
        Assert.Equal(3, total);
        // Wholly refunded: nothing played, so nothing staked; a voided round keeps the stake it was placed with.
        AssertAllGamesRow(rows[0], Number(alone.Sid), "Tài Xỉu", "vgmn_100", 0, 0, balance, "REFUND", "Đặt Tài(3,000), Hoàn 3,000, Kết quả : 2-5-6(Tài)");
        AssertAllGamesRow(rows[1], Number(voided.Sid), "Tài Xỉu", "vgmn_100", 2_000, 0, balance, "Cancel", "Đặt Xỉu(2,000)");
        AssertAllGamesRow(rows[2], Number(batMonRound.Counter), "Bát Môn", "vgmn_99", 4_000, 0, balance, "Cancel", yourBet: null);
    }

    /// <summary>A row's <c>game_ticket_status</c> by how its round ended (no database): the net decides a settled one alone.</summary>
    [Theory]
    [InlineData(HistoryEnd.Settled, 500, "Win")]
    [InlineData(HistoryEnd.Settled, -500, "Lose")]
    [InlineData(HistoryEnd.Settled, 0, "Draw")]
    [InlineData(HistoryEnd.Voided, 0, "Cancel")]
    [InlineData(HistoryEnd.WhollyRefunded, 0, "REFUND")]
    public void A_rows_ticket_status_is_cancel_when_voided_refund_when_given_back_whole_else_by_its_net(HistoryEnd end, long net, string ticket)
    {
        var source = SimmsJsonRest.AllGamesSourceOf(new AllGamesLine(
            DateTimeOffset.UnixEpoch, LedgerReferenceKind.GameRound, 1, 100, "Tài Xỉu", "1", null, 1_000, net, 1_000, "Đặt Tài(1,000)", null, end, null));
        Assert.Equal((ticket, "Đặt Tài(1,000)"), (source.GameTicketStatus, source.GameYourBet));
    }

    /// <summary>
    /// A row's name, id and text by the game (no database): gameNameConvert's key where it has one (G T606/GamePlayManager.ts:125-158) — Lô Đề
    /// Siêu Tốc's by the round's line —, the game's own name where it has none; text only where the cell prints it; a table-stack round with no
    /// <c>amount_after</c> (the cell says "-"), a round that netted 0 a Draw ("Hoà").
    /// </summary>
    [Theory]
    [InlineData(2303, "5", "Lô Đề Siêu Tốc", "Lô đề 5 phút", "mn_1005", false)]
    [InlineData(2303, "1", "Lô Đề Siêu Tốc", "Lô đề 1 phút", "mn_1005", false)]
    [InlineData(2100, null, "Tài Xỉu MD5", "Tài Xỉu KCB", "vgmn_101", true)]
    [InlineData(2305, null, "Tài Xỉu Livestream", "Tài Xỉu Live", "vgmn_110", true)]
    [InlineData(2306, null, "Xóc Đĩa Livestream", "Xóc Đĩa Live", "vgmn_109", true)]
    [InlineData(2422, null, "Xì Dách", "Xi Dach", "ktc_7994", false)]
    [InlineData(2400, null, "Tỷ Phú Đại Dương", "TiPhuDaiDuong", "ktf_1999", false)]
    [InlineData(602, null, "Tam Quốc Đại Chiến", "Tam Hoa", "vgmn_89", false)]
    [InlineData(206, null, "Trên Dưới", "Trên Dưới", "vgmn_206", true)]
    [InlineData(313, null, "Volta", "Volta", "sb_volta", true)]
    [InlineData(2415, null, "Keno", "Keno", "vgkn_1003", false)]
    [InlineData(2009, null, "Xóc Đĩa", "Xóc Đĩa", "vgcg_9", false)]
    [InlineData(2005, null, "Liêng", "Liêng", "vgcg_5", false)]
    [InlineData(321, null, "Xóc Đĩa Techplay", "Xóc Đĩa Techplay", "lctp_xocdia_77786", false)]
    public void A_rows_name_id_and_text_are_its_games_as_the_client_reads_them(int game, string? line, string service, string name, string id, bool text)
    {
        var source = SimmsJsonRest.AllGamesSourceOf(new AllGamesLine(
            DateTimeOffset.FromUnixTimeMilliseconds(1_766_000_000_000), 2, 1, (short)game, service, "123", line, 1_000, 500, 1_500, "Đặt Tài(1,000)", "Tài", HistoryEnd.Settled, null));
        Assert.Equal((name, id, text ? "Đặt Tài(1,000), Kết quả : Tài" : null), (source.GameName, source.GameId, source.GameYourBet));
        Assert.Equal(("123", 1_766_000_000_000L, 1_000L, 500L, (long?)1_500, "Win"), (source.Id, source.CreatedTimeTs, source.GameStake, source.GameWinlost, source.AmountAfter, source.GameTicketStatus));
    }

    [Fact]
    public void A_table_stack_round_has_no_balance_after_and_a_round_that_netted_nothing_is_a_draw()
    {
        var stack = SimmsJsonRest.AllGamesSourceOf(new AllGamesLine(
            DateTimeOffset.UnixEpoch, LedgerReferenceKind.TableStackRound, 9, 2005, "Liêng", "9", null, 1_000, 0, null, "Cược bàn 1,000", null, HistoryEnd.Settled, null));
        Assert.Equal((null, "Draw"), (stack.AmountAfter, stack.GameTicketStatus));
        using var written = JsonDocument.Parse(JsonSerializer.Serialize(stack));
        AssertKeys(written.RootElement, "id", "created_time_ts", "game_name", "game_id", "game_stake", "game_winlost", "game_ticket_status");
    }

    /// <summary>Exactly the keys the cell reads, each as the row was played; <paramref name="yourBet"/> null where the cell prints none.</summary>
    private static void AssertAllGamesRow(
        JsonElement row, string id, string name, string gameId, long stake, long net, long balanceAfter, string ticket, string? yourBet)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        string[] keys = ["id", "created_time_ts", "game_name", "game_id", "game_stake", "game_winlost", "amount_after", "game_ticket_status"];
        AssertKeys(source, yourBet is null ? keys : [.. keys, "game_your_bet"]);
        Assert.Equal(id, source.GetProperty("id").GetString());
        Assert.Equal(name, source.GetProperty("game_name").GetString());
        Assert.Equal(gameId, source.GetProperty("game_id").GetString());
        Assert.Equal(stake, source.GetProperty("game_stake").GetInt64());
        Assert.Equal(net, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(balanceAfter, source.GetProperty("amount_after").GetInt64());
        Assert.Equal(ticket, source.GetProperty("game_ticket_status").GetString());
        Assert.InRange(
            DateTimeOffset.FromUnixTimeMilliseconds(source.GetProperty("created_time_ts").GetInt64()),
            DateTimeOffset.UtcNow - TimeSpan.FromMinutes(5),
            DateTimeOffset.UtcNow + TimeSpan.FromMinutes(1));
        if (yourBet is not null)
        {
            Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
        }
    }

    /// <summary>As SlotLSCView sends the all-games tab: the URL, then "/?from=&amp;size=" and nothing else, the session in X-TOKEN.</summary>
    private static async Task<JsonDocument> AllGamesAsync(HttpClient client, string? session, string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/history/bets" + query, UriKind.Relative));
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    private static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
