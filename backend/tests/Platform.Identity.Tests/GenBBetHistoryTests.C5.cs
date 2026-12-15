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
    /// C6b (§2.9 Q4): the C5 tables' ranking is the game host's — the portal's door sends <c>top/lctp_*</c> and <c>top-jp/lctp_*</c> there.
    /// Asked of the api instead (the door's route missing), it answers as for any game it does not rank: without a session the same 401 body,
    /// byte for byte, as the game host's (SocketGatewayTests.C5GenerationBRanking); with one, the empty list where the game host has rows.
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
