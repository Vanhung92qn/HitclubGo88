using System.Net;
using System.Text.Json;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.Identity.Tests;

/// <summary>
/// C6 (docs/cong/THIET-KE-C5-DOI-B.md §2.9): the eight C5 tables' generation-B history through the real API of a hitclub portal, on rounds
/// played through the real money path on each table's own rules. One gate of one round a row — its stake, what the rules priced it at, its
/// net —, <c>total</c> the (round, gate) pairs; in play "Running", refunded "Draw" or the Sicbo cell's "Cancel"; a round whose gates do not
/// add up to what it returned is one row, with a warning naming the game and the round; each cell's text and <c>current_result</c>.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    [Fact]
    public async Task A_c5_sicbo_history_is_a_row_a_gate_priced_by_the_rules_the_refunded_cancelled_and_those_in_play_running()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histc5s01", "histshowc51");
        var other = await SignUpAsync(api, "histc5s02", "histshowc52");
        var table = await GenBLiveTable.CreateAsync(api, 322);
        const short Even = 1, Odd = 2, Big = 3, Small = 4;

        // 9001 on 1-4-5 (10, Xỉu, Chẵn): Chẵn 10,000 comes back 20,000; Tài 20,000 is lost. The other player's Xỉu 30,000 wins, theirs alone.
        var settled = await table.OpenAsync(9_001);
        await table.BetAsync(settled, me.PlayerId, (Even, 10_000), (Big, 20_000));
        await table.BetAsync(settled, other.PlayerId, (Small, 30_000));
        await table.SettleAsync(settled, "145");
        // 9002: Xỉu 10,000 refunded whole. 9003: Lẻ 10,000, still open.
        var refunded = await table.OpenAsync(9_002);
        await table.BetAsync(refunded, me.PlayerId, (Small, 10_000));
        await table.RefundAsync(refunded);
        var open = await table.OpenAsync(9_003);
        await table.BetAsync(open, me.PlayerId, (Odd, 10_000));

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 10, "lctp_sicbo_77783");

        var (rows, total) = AssertPage(page);
        Assert.Equal(4, total);
        Assert.Equal(4, rows.Count);
        await AssertC5RowAsync(api, rows[0], open, me.PlayerId, 10_000, 0, "Cược: Lẻ", "Running", null, "lctp_sicbo_77783");
        await AssertC5RowAsync(api, rows[1], refunded, me.PlayerId, 10_000, 0, "Cược: Xỉu", "Cancel", null, "lctp_sicbo_77783");
        await AssertC5RowAsync(
            api, rows[2], settled, me.PlayerId, 10_000, 10_000, "Cược: Chẵn; Kết quả: 1-4-5", "Win", """{"result":"1,4,5"}""", "lctp_sicbo_77783");
        await AssertC5RowAsync(
            api, rows[3], settled, me.PlayerId, 20_000, -20_000, "Cược: Tài; Kết quả: 1-4-5", "Lose", """{"result":"1,4,5"}""", "lctp_sicbo_77783");

        // Paged by pairs: a page may end inside a round, the next one goes on from its next gate.
        using var third = await HistoryAsync(client, me.Session, from: 3, size: 2, "lctp_sicbo_77783");
        var (last, count) = AssertPage(third);
        Assert.Equal(4, count);
        Assert.Equal("Cược: Tài; Kết quả: 1-4-5", Assert.Single(last).GetProperty("_source").GetProperty("game_your_bet").GetString());

        // The other player sees its own gate; Tài Xỉu Jackpot's history (the other Sicbo id) has none of Sicbo's rounds.
        using var theirs = await HistoryAsync(client, other.Session, from: 0, size: 10, "lctp_sicbo_77783");
        var (otherRows, otherTotal) = AssertPage(theirs);
        Assert.Equal(1, otherTotal);
        await AssertC5RowAsync(
            api, Assert.Single(otherRows), settled, other.PlayerId, 30_000, 30_000, "Cược: Xỉu; Kết quả: 1-4-5", "Win", """{"result":"1,4,5"}""",
            "lctp_sicbo_77783");
        using var jackpot = await HistoryAsync(client, me.Session, from: 0, size: 10, "lctp_sicbo_77782");
        Assert.Equal(0, AssertPage(jackpot).Total);
    }

    [Fact]
    public async Task A_c5_round_whose_gates_do_not_add_up_is_one_row_at_its_first_gate_and_a_warning_naming_the_game_and_the_round()
    {
        var logs = new CapturedLogs();
        await using var api = await ApiAsync(logs);
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histc5b01", "histshowb51");
        var table = await GenBLiveTable.CreateAsync(api, 324);
        const short Player = 1, Banker = 2, Tie = 3, PlayerPair = 4;

        // 6001: Banker wins on J♠ J♠ K♠ (0) against 4♥ 9♣ 6♥ (9), the Player's pair out: Cái 10,000 comes back 19,500, Con Đôi 10,000 130,000.
        var priced = await table.OpenAsync(6_001);
        await table.BetAsync(priced, me.PlayerId, (Banker, 10_000), (PlayerPair, 10_000));
        await table.SettleAsync(priced, "2-1-s1v11:s1v11:s1v13-s2v4:s4v9:s2v6-");
        // 6002: Player wins on 2♦ 5♥ (7) against A♣ J♥ K♥ (1): Con 20,000 comes back 40,000, Hoà 10,000 is lost — and then the stored
        // return is one coin off what the rules price the gates at.
        var off = await table.OpenAsync(6_002);
        await table.BetAsync(off, me.PlayerId, (Player, 20_000), (Tie, 10_000));
        await table.SettleAsync(off, "1-0-s3v2:s2v5-s4v1:s2v11:s2v13-");
        await LayEndedRoundsAsync(api.Db, $"UPDATE game.live_bet_player SET returned = returned + 1 WHERE round_id = {off.Id} AND player_id = {me.PlayerId}");

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 10, "lctp_baccarat_77778");

        var (rows, total) = AssertPage(page);
        Assert.Equal(4, total);
        Assert.Equal(3, rows.Count);
        const string OffHands = "Kết quả: Nhà con (2♦, 5♥), Nhà cái (A♣, J♥, K♥)";
        await AssertC5RowAsync(api, rows[0], off, me.PlayerId, 30_000, 10_001, $"Cược: Con, Hoà; {OffHands}", "Win", null, "lctp_baccarat_77778");
        const string Hands = "Kết quả: Nhà con (J♠, J♠, K♠), Nhà cái (4♥, 9♣, 6♥)";
        await AssertC5RowAsync(api, rows[1], priced, me.PlayerId, 10_000, 9_500, $"Cược: Cái; {Hands}", "Win", null, "lctp_baccarat_77778");
        await AssertC5RowAsync(api, rows[2], priced, me.PlayerId, 10_000, 120_000, $"Cược: Con Đôi; {Hands}", "Win", null, "lctp_baccarat_77778");
        var warning = Assert.Single(logs.Messages, line => line.Contains("C5 history", StringComparison.Ordinal));
        Assert.Contains($"round {off.Id} of game 324", warning, StringComparison.Ordinal);

        // A page that holds the round's second gate and not its first: no second whole row — that page is a row short.
        using var second = await HistoryAsync(client, me.Session, from: 1, size: 2, "lctp_baccarat_77778");
        var (paged, count) = AssertPage(second);
        Assert.Equal(4, count);
        Assert.Equal($"Cược: Cái; {Hands}", Assert.Single(paged).GetProperty("_source").GetProperty("game_your_bet").GetString());
    }

    [Fact]
    public async Task Each_c5_table_s_row_speaks_its_cell_s_text_and_result()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histc5t01", "histshowt51");

        // Rồng Hổ: the store keeps the winning side alone — no card for the cell to draw, the side in the text.
        var rongHo = await SettledAsync(api, 320, me.PlayerId, "tiger", null, (2, 10_000));
        await AssertC5RowAsync(api, await OnlyRowAsync(client, me.Session, "lctp_dragontiger_314"), rongHo, me.PlayerId, 10_000, 10_000,
            "Cược: Hổ; Kết quả: Hổ", "Win", null, "lctp_dragontiger_314");
        // Xóc Đĩa: the face the cell knows ("3 Đỏ") and the reds.
        var xocDia = await SettledAsync(api, 321, me.PlayerId, "3", null, (6, 10_000));
        await AssertC5RowAsync(api, await OnlyRowAsync(client, me.Session, "lctp_xocdia_77786"), xocDia, me.PlayerId, 10_000, 9_600,
            "Cược: Lẻ; Kết quả: 3 Đỏ", "Win", """{"result":3}""", "lctp_xocdia_77786");
        // Bầu Cua: the faces by their English names.
        var bauCua = await SettledAsync(api, 323, me.PlayerId, "gourd-gourd-chicken", null, (2, 10_000));
        await AssertC5RowAsync(api, await OnlyRowAsync(client, me.Session, "lctp_baucua_77784"), bauCua, me.PlayerId, 10_000, 20_000,
            "Cược: Bầu; Kết quả: Bầu-Bầu-Gà", "Win", """{"faces":["gourd","gourd","chicken"]}""", "lctp_baucua_77784");
        // Tài Xỉu Jackpot: as Sicbo.
        var jackpot = await SettledAsync(api, 327, me.PlayerId, "1,1,3", null, (2, 10_000));
        await AssertC5RowAsync(api, await OnlyRowAsync(client, me.Session, "lctp_sicbo_77782"), jackpot, me.PlayerId, 10_000, 9_500,
            "Cược: Xỉu; Kết quả: 1-1-3", "Win", """{"result":"1,1,3"}""", "lctp_sicbo_77782");
        // Long Bảo: the hands, as Baccarat.
        var longBao = await SettledAsync(
            api, 328, me.PlayerId, "s3v13-s3v13-s1v4|s3v8-s3v8|banker::1.95-banker_pair::12-either_pair::6-player_pair::12-perfect_pair:2_pairs:200", null,
            (2, 10_000));
        await AssertC5RowAsync(api, await OnlyRowAsync(client, me.Session, "lctp_baccarat_77779"), longBao, me.PlayerId, 10_000, 9_500,
            "Cược: Cái; Kết quả: Nhà con (K♦, K♦, 4♠), Nhà cái (8♦, 8♦)", "Win", null, "lctp_baccarat_77779");

        // Roulette: 19 with 19 a lucky number at 200: the straight bet, "Cược đơn (19)", comes back 200 times; Đỏ twice.
        var roulette = await SettledAsync(api, 435, me.PlayerId, "19", "straight:19=200,straight:36=50", (20, 10_000), (155, 10_000));
        using var page = await HistoryAsync(client, me.Session, from: 0, size: 10, "lctp_roulette_77886");
        var (rows, total) = AssertPage(page);
        Assert.Equal(2, total);
        const string Lucky = """{"result":19,"multipliers":{"straight:19":200,"straight:36":50}}""";
        await AssertC5RowAsync(api, rows[0], roulette, me.PlayerId, 10_000, 1_990_000, "Cược: Cược đơn (19); Kết quả: 19", "Win", Lucky, "lctp_roulette_77886");
        await AssertC5RowAsync(api, rows[1], roulette, me.PlayerId, 10_000, 10_000, "Cược: Đỏ; Kết quả: 19", "Win", Lucky, "lctp_roulette_77886");

        // The all-games "Live Casino" tab asks with prefix=lc and no game_id (SlotLSCView.ts:63-66): an empty page of the right shape (Q3).
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/history/bets/?from=0&size=10&prefix=lc", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-TOKEN", me.Session);
        using var liveCasino = await ReadAsync(await client.SendAsync(request, Ct));
        var (none, noTotal) = AssertPage(liveCasino);
        Assert.Empty(none);
        Assert.Equal(0, noTotal);
    }

    /// <summary>
    /// C6c (§2.9): the player's tips to a table's dealer are rows of its history, merged with the (round, gate) pairs by time — a pair at the
    /// player's first bet of its round, a tip when it was taken — and counted in <c>total</c>; the player's own tips at this table only; pages
    /// cut across rounds and tips neither repeat nor miss a row. A tip's row is what the cells read: "Tip", "Tip &lt;amount&gt; to
    /// &lt;dealer&gt;", the Dealer round as <c>id</c> and <c>current_result.number</c>, the amount as a loss, no stake; no dealer or round known:
    /// left empty. Bầu Cua and Roulette (whose cell has no branch for it) are told the same row.
    /// </summary>
    [Fact]
    public async Task A_c5_tip_is_a_row_of_its_table_merged_by_time_with_the_rounds_its_own_player_s_only_and_paged_across_both()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histc5p01", "histshowp51");
        var other = await SignUpAsync(api, "histc5p02", "histshowp52");
        const short Even = 3, Odd = 6;
        const string XocDia = "lctp_xocdia_77786";

        // 7001 on 3 reds: Lẻ 20,000 comes back 39,200, Chẵn 10,000 is lost. Then a tip of 10,000 to Dealer A; the other player tips too.
        var xocDia = await GenBLiveTable.CreateAsync(api, 321);
        var settled = await xocDia.OpenAsync(7_001);
        await xocDia.BetAsync(settled, me.PlayerId, (Even, 10_000), (Odd, 20_000));
        await xocDia.BetAsync(settled, other.PlayerId, (Odd, 10_000));
        await xocDia.SettleAsync(settled, "3");
        var dealerTip = await TipAsync(api, 321, me.PlayerId, 10_000, 7_001, "Dealer A");
        await TipAsync(api, 321, other.PlayerId, 5_000, 7_001, "Dealer A");
        // 7002: Lẻ 10,000, still open. Then a tip the host knew no round or dealer of.
        var open = await xocDia.OpenAsync(7_002);
        await xocDia.BetAsync(open, me.PlayerId, (Odd, 10_000));
        var blindTip = await TipAsync(api, 321, me.PlayerId, 1_000, null, null);
        // The same player's tips at two other tables: rows of theirs, never of Xóc Đĩa's.
        await GenBLiveTable.CreateAsync(api, 323);
        var bauCuaTip = await TipAsync(api, 323, me.PlayerId, 50_000, 8_001, "Dealer B");
        await GenBLiveTable.CreateAsync(api, 435);
        var rouletteTip = await TipAsync(api, 435, me.PlayerId, 20_000, 9_001, "Dealer C");

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 10, XocDia);

        var (rows, total) = AssertPage(page);
        Assert.Equal(5, total);
        Assert.Equal(5, rows.Count);
        await AssertTipRowAsync(api, rows[0], blindTip, 0, 1_000, "Tip 1000 to ", "{}", XocDia);
        await AssertC5RowAsync(api, rows[1], open, me.PlayerId, 10_000, 0, "Cược: Lẻ", "Running", null, XocDia);
        await AssertTipRowAsync(api, rows[2], dealerTip, 7_001, 10_000, "Tip 10000 to Dealer A", """{"number":7001}""", XocDia);
        await AssertC5RowAsync(api, rows[3], settled, me.PlayerId, 10_000, -10_000, "Cược: Chẵn; Kết quả: 3 Đỏ", "Lose", """{"result":3}""", XocDia);
        await AssertC5RowAsync(api, rows[4], settled, me.PlayerId, 20_000, 19_200, "Cược: Lẻ; Kết quả: 3 Đỏ", "Win", """{"result":3}""", XocDia);

        // Pages of two cut across a tip and a round: together they are the whole page above, in its order, each row once.
        var paged = new List<string>();
        for (var from = 0; from < 6; from += 2)
        {
            using var part = await HistoryAsync(client, me.Session, from, size: 2, XocDia);
            var (partRows, partTotal) = AssertPage(part);
            Assert.Equal(5, partTotal);
            Assert.Equal(Math.Min(2, Math.Max(0, 5 - from)), partRows.Count);
            paged.AddRange(partRows.Select(row => row.GetRawText()));
        }

        Assert.Equal(rows.Select(row => row.GetRawText()), paged);

        // The other player sees its own gate and its own tip, nothing of mine.
        using var theirs = await HistoryAsync(client, other.Session, from: 0, size: 10, XocDia);
        var (otherRows, otherTotal) = AssertPage(theirs);
        Assert.Equal(2, otherTotal);
        Assert.Collection(
            otherRows.Select(YourBet),
            tip => Assert.Equal("Tip 5000 to Dealer A", tip),
            gate => Assert.Equal("Cược: Lẻ; Kết quả: 3 Đỏ", gate));

        // Bầu Cua names the gift by the amount; Roulette's cell shows the words as they are: the same row at both.
        await AssertTipRowAsync(api, await OnlyRowAsync(client, me.Session, "lctp_baucua_77784"), bauCuaTip, 8_001, 50_000, "Tip 50000 to Dealer B",
            """{"number":8001}""", "lctp_baucua_77784");
        await AssertTipRowAsync(api, await OnlyRowAsync(client, me.Session, "lctp_roulette_77886"), rouletteTip, 9_001, 20_000,
            "Tip 20000 to Dealer C", """{"number":9001}""", "lctp_roulette_77886");

        static string? YourBet(JsonElement row) => row.GetProperty("_source").GetProperty("game_your_bet").GetString();
    }

    /// <summary>A tip through the real money path (<see cref="LiveTipStore"/>): its id, read back by the row's assertion.</summary>
    private static async Task<long> TipAsync(ApiOverDatabase api, short game, long playerId, long amount, long? dealerSession, string? dealer)
    {
        var tips = new LiveTipStore(api.Db.App, api.Db.Ledger, TimeProvider.System);
        var login = await api.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {playerId}");
        var order = new LiveTipOrder(
            Guid.NewGuid(), await tips.NextTipIdAsync(Ct), game, playerId, login, $"name{playerId}", amount, dealerSession, dealer);
        Assert.NotNull((await tips.TipAsync(order, Ct)).Taken);
        return order.TipId;
    }

    /// <summary>A tip's row, every key and value: the Dealer round, the instant the tip was taken, no stake, the amount lost, the words, "Tip".</summary>
    private static async Task AssertTipRowAsync(
        ApiOverDatabase api, JsonElement row, long tipId, long id, long amount, string yourBet, string currentResult, string gameId)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status", "current_result", "game_id");
        Assert.Equal(id, source.GetProperty("id").GetInt64());
        Assert.Equal(
            await api.Db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM tipped_at) * 1000)::bigint FROM game.live_tip WHERE id = {tipId}"),
            source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal(0, source.GetProperty("game_stake").GetInt64());
        Assert.Equal(-amount, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
        Assert.Equal("Tip", source.GetProperty("game_ticket_status").GetString());
        Assert.Equal(currentResult, source.GetProperty("current_result").GetString());
        Assert.Equal(gameId, source.GetProperty("game_id").GetString());
    }

    /// <summary>One round of <paramref name="game"/>, settled on <paramref name="raw"/> (and its lightning, at Roulette), the player's bets on it.</summary>
    private static async Task<LiveBetRoundRecord> SettledAsync(
        ApiOverDatabase api, short game, long playerId, string raw, string? lightning, params (short Gate, long Amount)[] lines)
    {
        var table = await GenBLiveTable.CreateAsync(api, game);
        var round = await table.OpenAsync(5_001);
        await table.BetAsync(round, playerId, lines);
        await table.SettleAsync(round, raw, lightning);
        return round;
    }

    private static async Task<JsonElement> OnlyRowAsync(HttpClient client, string session, string game)
    {
        using var page = await HistoryAsync(client, session, from: 0, size: 10, game);
        var (rows, total) = AssertPage(page);
        Assert.Equal(1, total);
        return Assert.Single(rows).Clone();
    }

    /// <summary>
    /// A C5 row against the round as the store wrote it: the Dealer's round number, the player's first bet's instant, the stake, the net, the
    /// text, the ticket, the cell's <c>current_result</c> (none where the cell reads none, and on a row with no result) and the page's id.
    /// </summary>
    private static async Task AssertC5RowAsync(
        ApiOverDatabase api, JsonElement row, LiveBetRoundRecord round, long playerId, long stake, long net, string yourBet, string ticket,
        string? currentResult, string gameId)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        if (currentResult is null)
        {
            AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status", "game_id");
        }
        else
        {
            AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status", "current_result", "game_id");
            Assert.Equal(currentResult, source.GetProperty("current_result").GetString());
        }

        Assert.Equal(round.SessionId, source.GetProperty("id").GetInt64());
        Assert.Equal(
            await api.Db.ScalarAsync<long>(
                $"SELECT floor(extract(epoch FROM first_bet_at) * 1000)::bigint FROM game.live_bet_player WHERE round_id = {round.Id} AND player_id = {playerId}"),
            source.GetProperty("created_time_ts").GetInt64());
        Assert.Equal(stake, source.GetProperty("game_stake").GetInt64());
        Assert.Equal(net, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(yourBet, source.GetProperty("game_your_bet").GetString());
        Assert.Equal(ticket, source.GetProperty("game_ticket_status").GetString());
        Assert.Equal(gameId, source.GetProperty("game_id").GetString());
    }

    /// <summary>
    /// C6b (§2.9 Q4): the C5 tables' "Tổng thắng" is the game host's — the portal's door sends <c>top/lctp_*</c> there. Asked of the api instead
    /// (the door's route missing), it answers as for any game it does not rank, as does the jackpot tab, the api's own, of a table whose popup
    /// hides it: without a session the same 401 body, byte for byte, as the game host's (SocketGatewayTests.C5GenerationBRanking); with one, the
    /// empty list.
    /// </summary>
    [Fact]
    public async Task A_c5_ranking_asked_of_the_api_is_its_401_without_a_session_and_the_empty_list_with_one()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histc5r01", "histshowr51");
        var ended = $$"""{"status":"FAIL","code":401,"message":{{JsonSerializer.Serialize(IdentityMessages.SessionEnded)}}}""";
        const string Empty = """{"status":"OK","code":200,"message":"","data":[]}""";

        foreach (var path in new[] { "/api/history/ranking/top/lctp_baucua_77784/daily/win", "/api/history/ranking/top-jp/lctp_baucua_77784/weekly" })
        {
            using var anonymous = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, anonymous.StatusCode);
            Assert.Equal(ended, await anonymous.Content.ReadAsStringAsync(Ct));

            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
            request.Headers.TryAddWithoutValidation("X-TOKEN", me.Session);
            using var signedIn = await client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
            Assert.Equal(Empty, await signedIn.Content.ReadAsStringAsync(Ct));
        }
    }
}
