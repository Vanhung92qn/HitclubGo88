using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.BauCua;
using Games.LoDe;
using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.BauCua.Bonus;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.BauCua;
using XocDiaGate = Games.XocDia.Gate;

namespace Platform.Identity.Tests;

/// <summary>
/// The all-games cell's detail (ticket C, C2b-2; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9): each game's <c>game_your_bet</c> in the shape its
/// branch of G T625/LSCAllItem.ts:98-195 reads — the slot's lines (:99-105), Aviator's best rate and round (showDetailAviator, :248-263),
/// Xóc Đĩa's and Bầu Cua's result, stakes and return (convertDataXDJson, T625/LSCAllItemXD.ts:12-35; convertDataBCJson, LSCAllItemBC.ts:12-35),
/// Bầu Cua Bonus's own JSON, a Lô Đề draw's tickets as the cell cuts them (:144-154) — and a C5 table's text with its <c>current_result</c>
/// (showDetailGameC5, :449-488); nothing where the cell reads nothing (its "-").
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    private static readonly JsonSerializerOptions ReadableJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Theory]
    [InlineData(2202)]
    [InlineData(2204)]
    public void A_slot_spins_detail_is_its_lines_played_and_paid(int game)
    {
        var source = Source(LedgerReferenceKind.SlotSpin, (short)game, 2_500, -2_000, new SpinLinesDetail([0, 1, 2], [1]));
        Assert.Equal(("""{"betlines":[0,1,2],"paylines":[1]}""", null), (Readable(source.GameYourBet), source.CurrentResult));
    }

    /// <summary>Aviator (the lead, C2b Q4, Q5): one row a round, the best rate cashed out at (0 when none: the cell's "-"); a pop's row the round alone.</summary>
    [Fact]
    public void An_aviator_rows_detail_is_its_best_rate_and_round_and_a_pops_its_round_alone()
    {
        Assert.Equal(
            """{"pEOd":2.45,"sessionId":812}""",
            Readable(Source(LedgerReferenceKind.AviatorRound, 2506, 15_000, 9_500, new CashOutDetail(812, 245)).GameYourBet));
        Assert.Equal(
            """{"pEOd":0,"sessionId":813}""",
            Readable(Source(LedgerReferenceKind.AviatorRound, 2506, 2_000, -2_000, new CashOutDetail(813, null)).GameYourBet));
        Assert.Equal(
            """{"sessionId":814}""",
            Readable(Source(LedgerReferenceKind.JackpotPop, 2506, 0, 70_000, new PopDetail(814, 0)).GameYourBet));
    }

    /// <summary>
    /// Xóc Đĩa 2009: its result in the cell's words — the parity, then the face —, its gates in the client's order with their stakes, what came
    /// back; a voided round its stakes and their refund, no result; a pop's row the gate and the share, which is all it moved.
    /// </summary>
    [Fact]
    public void A_xoc_dia_rows_detail_is_its_result_its_stakes_and_what_came_back()
    {
        var settled = Source(
            LedgerReferenceKind.XocDiaRound, 2009, 8_000, 1_900, new GateStakesDetail([((short)XocDiaGate.Even, 5_000), ((short)XocDiaGate.Odd, 3_000)], [1, 1, 0, 0]));
        Assert.Equal(("""{"r":["Chẵn","Sấp Đôi"],"pBS":[{"bE":"Chẵn","v":5000},{"bE":"Lẻ","v":3000}],"tR":9900}""", null), (Readable(settled.GameYourBet), settled.CurrentResult));
        // Three white: Lẻ, 3 Trắng; four red: Chẵn, 4 Đỏ.
        Assert.Contains(
            "\"r\":[\"Lẻ\",\"3 Trắng\"]",
            Readable(Source(LedgerReferenceKind.XocDiaRound, 2009, 1_000, -1_000, new GateStakesDetail([((short)XocDiaGate.FourRed, 1_000)], [1, 0, 1, 1])).GameYourBet),
            StringComparison.Ordinal);
        Assert.Contains(
            "\"r\":[\"Chẵn\",\"4 Đỏ\"]",
            Readable(Source(LedgerReferenceKind.XocDiaRound, 2009, 1_000, 13_000, new GateStakesDetail([((short)XocDiaGate.FourRed, 1_000)], [0, 0, 0, 0])).GameYourBet),
            StringComparison.Ordinal);
        Assert.Equal(
            """{"pBS":[{"bE":"4 Trắng","v":1000}],"tR":1000}""",
            Readable(Source(LedgerReferenceKind.XocDiaRound, 2009, 1_000, 0, new GateStakesDetail([((short)XocDiaGate.FourWhite, 1_000)], []), HistoryEnd.Voided).GameYourBet));
        Assert.Equal(
            """{"jpE":"Sấp Đôi","jpR":50000075,"tR":50000075}""",
            Readable(Source(LedgerReferenceKind.JackpotPop, 2009, 0, 50_000_075, new PopDetail(41, (short)XocDiaGate.DoublePair)).GameYourBet));
    }

    /// <summary>Bầu Cua 2012: the three animals, the gates in the client's order (Bầu, Cua, Tôm, Cá, Gà, Nai), what came back; a pop's gate an animal.</summary>
    [Fact]
    public void A_bau_cua_rows_detail_is_its_animals_its_stakes_in_the_clients_order_and_what_came_back()
    {
        var settled = Source(
            LedgerReferenceKind.BauCuaRound,
            2012,
            6_000,
            2_000,
            new GateStakesDetail([((short)Animal.Deer, 4_000), ((short)Animal.Fish, 2_000)], [(short)Animal.Crab, (short)Animal.Crab, (short)Animal.Deer]));
        Assert.Equal("""{"r":["Cua","Cua","Nai"],"pBS":[{"bE":"Cá","v":2000},{"bE":"Nai","v":4000}],"tR":8000}""", Readable(settled.GameYourBet));
        Assert.Equal(
            """{"jpE":"Bầu","jpR":1234,"tR":1234}""",
            Readable(Source(LedgerReferenceKind.JackpotPop, 2012, 0, 1_234, new PopDetail(9, (short)Animal.Gourd)).GameYourBet));
    }

    [Fact]
    public void A_bau_cua_bonus_rows_detail_is_its_own_historys()
    {
        var round = new BauCuaBonusPlayerRound(77, DateTimeOffset.UnixEpoch, null, [], 3_000, 3_000, [new BauCuaGateResult((int)Animal.Crab, 3_000, 3_000)]);
        var source = Source(LedgerReferenceKind.BauCuaRound, 3012, 3_000, 0, new BauCuaBonusDetail(round), HistoryEnd.Voided);
        Assert.Equal((SimmsJsonRest.BauCuaBonusYourBet(round), null), (source.GameYourBet, source.CurrentResult));
        Assert.StartsWith("""{"sid":77,"pBS":[""", source.GameYourBet, StringComparison.Ordinal);
    }

    /// <summary>
    /// A Plinko spin (showDetailPlinko, G T625/LSCAllItem.ts:347-386, H T626 the same): the cell has two branches and the row carries both -
    /// <c>sm</c>, the words it prints as they stand while <c>plinkoConfig.isGYBUseFE</c> is off (T607/RMCPlinkoConfig.ts:3-7, the default), and
    /// the figures the other branch writes its own words from. A spin that opened no mini game sends no <c>mNs</c> and one that popped nothing
    /// no <c>jpa</c>: the cell adds up what is there (:362-379).
    /// </summary>
    [Fact]
    public void A_plinko_rows_detail_is_its_words_and_the_figures_the_cells_other_branch_reads()
    {
        var bins = Source(LedgerReferenceKind.PlinkoSpin, 608, 1_000, -820, new PlinkoDetail(100, 10, 180, 0, [], [], 0));
        Assert.Equal("""{"sm":"Đặt","b":100,"nB":10,"tWA":180,"mG":{"wA":180,"wALw":0}}""", Readable(bins.GameYourBet));
        Assert.Null(bins.CurrentResult);

        // A spin whose wheel paid, whose mini game ran two levels and then a second round of one, and which popped the jackpot.
        var whole = Source(LedgerReferenceKind.PlinkoSpin, 608, 1_000, 50_270, new PlinkoDetail(100, 10, 20, 50, [300, 400], [500], 50_000));
        Assert.Equal(
            """{"sm":"Đặt","b":100,"nB":10,"tWA":51270,"mG":{"wA":20,"wALw":50},"mNs":{"mNG1":[{"wA":300},{"wA":400}],"mNG2":[{"wA":500}]},"jpa":50000}""",
            Readable(whole.GameYourBet));

        // The mini game a won "Thử Vận May" opened: no balls of its own, so the cell takes its "Thử vận may" branch and reads tWA for won or lost.
        var opened = Source(LedgerReferenceKind.PlinkoSpin, 608, 0, 900, new PlinkoDetail(100, 0, 0, 0, [900], [], 0));
        Assert.Equal("""{"sm":"Đặt","b":100,"nB":0,"tWA":900,"mG":{"wA":0,"wALw":0},"mNs":{"mNG1":[{"wA":900}]}}""", Readable(opened.GameYourBet));
    }

    /// <summary>
    /// A Lô Đề Siêu Tốc draw (the lead, C2b Q7 A): every ticket, joined by "; " — the first as the cell cuts it ("&lt;name&gt; đánh &lt;number&gt;
    /// &lt;stake&gt;, …, rate &lt;rate&gt;"), the next ones already in the shape the cut leaves ("12 - 34, 10000/con, tỷ lệ thắng 17"); money a
    /// plain integer, since the cell strips every ".0".
    /// </summary>
    [Fact]
    public void A_lo_de_rows_detail_is_every_ticket_the_first_as_the_cell_cuts_it()
    {
        LoDeTicketLine[] tickets =
        [
            Ticket(BetKind.AnyPrize2, ["75", "12"], 1_000, 980_000, "Lô 2 Số"),
            Ticket(BetKind.AllOf2, ["12", "34"], 10_000, 170_000, "Xiên 2"),
            Ticket(BetKind.NoneOf4, ["01", "02", "03", "04"], 5_000, 29_000, "Trượt Xiên 4"),
        ];
        var source = Source(LedgerReferenceKind.LoDeDraw, 2303, 64_000, -64_000, new LoDeTicketsDetail(tickets));
        Assert.Equal(
            ("Lô 2 Số đánh 75 1000, 12 1000, rate 98; Xiên 2 đánh 12 - 34, 10000/con, tỷ lệ thắng 17; Trượt Xiên 4 đánh 01 - 02 - 03 - 04, 5000/con, tỷ lệ thắng 2.9", (string?)null),
            (source.GameYourBet, source.CurrentResult));
        // A ticket of several numbers together leads the same way.
        Assert.Equal(
            "Xiên 2 đánh 12-34 10000, rate 17",
            Source(LedgerReferenceKind.LoDeDraw, 2303, 10_000, -10_000, new LoDeTicketsDetail([tickets[1]])).GameYourBet);
    }

    /// <summary>A C5 table: one row a round, every gate bet, the result in the table's own words and its <c>current_result</c>; voided, the gates alone.</summary>
    [Fact]
    public void A_c5_rows_detail_is_its_gates_its_result_and_its_current_result()
    {
        const short Even = 3, Odd = 6;
        var settled = Source(LedgerReferenceKind.LiveRound, 321, 30_000, 9_200, new LiveGatesDetail([Even, Odd], "3"));
        Assert.Equal(("Cược: Chẵn, Lẻ; Kết quả: 3 Đỏ", """{"result":3}"""), (settled.GameYourBet, settled.CurrentResult));
        var voided = Source(LedgerReferenceKind.LiveRound, 321, 10_000, 0, new LiveGatesDetail([Odd], null), HistoryEnd.Voided);
        Assert.Equal(("Cược: Lẻ", (string?)null), (voided.GameYourBet, voided.CurrentResult));
        using var written = JsonDocument.Parse(JsonSerializer.Serialize(settled));
        Assert.Equal("""{"result":3}""", written.RootElement.GetProperty("current_result").GetString());
        using var none = JsonDocument.Parse(JsonSerializer.Serialize(voided));
        Assert.False(none.RootElement.TryGetProperty("current_result", out _));
    }

    /// <summary>
    /// What the cell does not read gets nothing: a game whose id is not in allowShowGameYourBet (Xì Dách), a detail its cell has no shape for,
    /// a line with none.
    /// </summary>
    [Fact]
    public void A_detail_its_cell_does_not_read_is_never_sent()
    {
        var gates = new GateStakesDetail([(1, 1_000)], [1, 1, 0, 0]);
        Assert.Equal((null, null), Pair(Source(LedgerReferenceKind.XiDachRound, 2422, 1_000, 1_000, gates)));
        Assert.Equal((null, null), Pair(Source(LedgerReferenceKind.AviatorRound, 2506, 1_000, 1_000, gates)));
        Assert.Equal((null, null), Pair(Source(LedgerReferenceKind.XocDiaRound, 2009, 1_000, 1_000, new CashOutDetail(1, 100))));
        Assert.Equal((null, null), Pair(Source(LedgerReferenceKind.LoDeDraw, 2303, 1_000, 1_000, null)));
    }

    /// <summary>
    /// Through the real API (C2b-2): a Bầu Cua 2012 round's row and a C5 Xóc Đĩa Techplay round's, played through their stores — the JSON
    /// convertDataBCJson reads, the C5 text and its <c>current_result</c>, each row with exactly the keys it has.
    /// </summary>
    [Fact]
    public async Task The_all_games_rows_carry_the_detail_their_cells_read()
    {
        await using var api = await BonusApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histdet01", "histshowdt1");
        var mine = await BettorAsync(api, me.PlayerId);
        const short Even = 3, Odd = 6;

        // Bầu Cua 2012 on Cua Cua Nai: Cá 2,000 and Nai 4,000.
        var bauCua = await BauCuaWorld.CreateAsync(api.Db, Ct);
        var balance = await bauCua.BalanceAsync(mine.Main, Ct);
        var lease = await bauCua.LeaseAsync(cancellationToken: Ct);
        var round = await bauCua.BettingAsync(lease, new Dice(Animal.Crab, Animal.Crab, Animal.Deer), Ct);
        await bauCua.BetAsync(round.Id, Ct, BauCuaWorld.Request(mine, 1, ((int)Animal.Fish, 2_000), ((int)Animal.Deer, 4_000)));
        await bauCua.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True((await bauCua.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
        await bauCua.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await bauCua.Store.SettleAsync(lease, round.Id, Ct));
        var back = await bauCua.BalanceAsync(mine.Main, Ct) - (balance - 6_000);
        Assert.True(back > 0);

        // Xóc Đĩa Techplay (321) on 3 reds: Lẻ 20,000 comes back 39,200, Chẵn 10,000 is lost.
        var table = await GenBLiveTable.CreateAsync(api, 321);
        var live = await table.OpenAsync(7_101);
        await table.BetAsync(live, me.PlayerId, (Even, 10_000), (Odd, 20_000));
        await table.SettleAsync(live, "3");

        using var page = await AllGamesAsync(client, me.Session, "/?from=0&size=5");
        var (rows, total) = AssertPage(page);
        Assert.Equal(2, total);
        string[] keys = ["id", "created_time_ts", "game_name", "game_id", "game_stake", "game_winlost", "amount_after", "game_ticket_status", "game_your_bet"];
        var c5 = rows[0].GetProperty("_source");
        AssertKeys(c5, [.. keys, "current_result"]);
        Assert.Equal(
            ("lctp_xocdia_77786", 30_000L, 9_200L, "Cược: Chẵn, Lẻ; Kết quả: 3 Đỏ", """{"result":3}"""),
            (c5.GetProperty("game_id").GetString(), c5.GetProperty("game_stake").GetInt64(), c5.GetProperty("game_winlost").GetInt64(),
                c5.GetProperty("game_your_bet").GetString(), c5.GetProperty("current_result").GetString()));
        var bc = rows[1].GetProperty("_source");
        AssertKeys(bc, keys);
        Assert.Equal(("vgcg_14", 6_000L, back - 6_000), (bc.GetProperty("game_id").GetString(), bc.GetProperty("game_stake").GetInt64(), bc.GetProperty("game_winlost").GetInt64()));
        Assert.Equal(
            "{\"r\":[\"Cua\",\"Cua\",\"Nai\"],\"pBS\":[{\"bE\":\"Cá\",\"v\":2000},{\"bE\":\"Nai\",\"v\":4000}],\"tR\":" + Number(back) + "}",
            Readable(bc.GetProperty("game_your_bet").GetString()));
    }

    private static AllGamesHistorySource Source(short kind, short game, long stake, long net, RoundDetail? detail, HistoryEnd end = HistoryEnd.Settled) =>
        SimmsJsonRest.AllGamesSourceOf(new AllGamesLine(
            DateTimeOffset.UnixEpoch, kind, 1, game, "Game", "1", game == 2303 ? "5" : null, stake, net, 1_000_000, "Đặt", null, end, detail));

    private static (string?, string?) Pair(AllGamesHistorySource source) => (source.GameYourBet, source.CurrentResult);

    /// <summary>The JSON as it reads, non-ASCII written as it is (the server escapes it; the client's JSON.parse reads either).</summary>
    private static string Readable(string? json) => JsonNode.Parse(json ?? throw new InvalidOperationException("No JSON."))!.ToJsonString(ReadableJson);

    private static LoDeTicketLine Ticket(BetKind kind, string[] numbers, long unitStake, long rateBp, string name) => new(
        new LoDeTicketRecord(1, Guid.Empty, 1, 1, 1, 1, kind, numbers, unitStake, new Price(1, rateBp), unitStake, DateTimeOffset.UnixEpoch, null, null),
        new LoDeDrawRecord(
            1, 2303, "5", "1", new DateOnly(2026, 12, 18), Region.North, LoDeDrawStatus.Settled, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch, null, null, null, null, null, null),
        name);
}
