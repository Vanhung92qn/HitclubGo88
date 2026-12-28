using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Phỏm's frames on the generation-B wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-PHOM.md §4-§10), character for character in JSON —
/// the only codec of its client —, beside Sunwin's of the same moment: an 851 whose <c>fP</c> says <c>pS</c> 4; an 853 with the eater's
/// balance as the table shows it (<c>fP.m</c>) and <c>−mX</c> at the victim (<c>fP.lm</c>); a 202 of a running round with <c>tft</c>,
/// <c>sAMC</c> outside the rows, <c>pS</c> 5 for Sunwin's 7 and <c>re</c> true; a plain 202 with every row <c>pi:false</c>; an 855
/// without <c>ps[].mes</c>. Every other byte is Sunwin's, and the overloads without a wire are Sunwin's (PhomFramesTests pins those in
/// both codecs).
/// </summary>
public sealed class PhomGenerationBFramesTests
{
    private const TableWireKind GenerationB = TableWireKind.GenerationB;

    // A four-seat table in mid-round: 1001 and 1002 dealt in, 1003 watching.
    private static readonly TableSnapshot Playing = new(
        Stake: 2_000,
        TablePhase.Playing,
        Seats: 4,
        ResultMilliseconds: 5_000,
        [
            new TableSeat(1001, 0, "p1", 500_000, IsOwner: true, "Avatar1", IsReady: false, Dealt: true),
            new TableSeat(1002, 1, "p2", 300_000, IsOwner: false, "Avatar2", IsReady: false, Dealt: true),
            new TableSeat(1003, 2, "p3", 250_000, IsOwner: false, "Avatar3", IsReady: false, Dealt: false),
        ],
        Wire: GenerationB);

    // 1002 sent a card in its laying turn and has still to throw: Sunwin's pS 7.
    private static readonly PhomSeatProgress[] Progress =
    [
        new(1001, PhomSeatStatus.Waiting, CardsLeft: 6, Discards: [38, 14, 9], Eaten: []),
        new(1002, PhomSeatStatus.Sent, CardsLeft: 3, Discards: [13, 21, 43], Eaten: []),
        new(1003, PhomSeatStatus.NotDealt, CardsLeft: 0, Discards: [], Eaten: []),
    ];

    private static readonly PhomTableMeld[] OnTheTable = [new(1001, 1, [0, 4, 8]), new(1002, 2, [36, 40, 44, 48]), new(1002, 3, [49, 50, 51])];

    // 1002 to throw, with a card it may still send onto 1001's meld.
    private static readonly PhomResume Resume = new(
        PlayerId: 1002,
        Hand: [12, 19, 41],
        TurnPlayerId: 1002,
        TurnMillisecondsLeft: 14_500,
        StockLeft: 2,
        OnTheTable,
        Progress,
        new PhomTurnHints(EatFromPlayerId: null, new PhomHints(ToLay: [], Sendable: [12], Arranged: [12, 19, 41])));

    private static readonly PhomEat FinalEat = new(EaterId: 1002, VictimId: 1001, Card: 44, Amount: 8_000, IsFinal: true);

    private static readonly PhomResultRow[] Rows =
    [
        new(1001, Balance: 484_000, Net: -16_000, Place: 4, Points: 47, [27, 26, 29], [new PhomMeld(1, [0, 4, 8])]),
        new(1002, Balance: 315_680, Net: 15_680, Place: 11, Points: 13, [12], [new PhomMeld(2, [36, 40, 44, 48]), new PhomMeld(3, [49, 50, 51])]),
    ];

    /// <summary>D6: the generation-B wire names Phỏm 2008 by the client's 8, and never reaches Sunwin's 8; Sunwin's wire never reaches 2008.</summary>
    [Fact]
    public void The_generation_b_wire_names_phom_2008_by_the_clients_8_and_sunwins_wire_never_reaches_2008()
    {
        var genB = SocketDialects.SimmsJsonTables;
        Assert.Equal(PhomVariants.RisingEatsGameId, genB.CanonicalOf(PhomWire.GameId));
        Assert.Equal(PhomWire.GameId, genB.ClientOf(PhomVariants.RisingEatsGameId));
        Assert.Null(genB.CanonicalOf(PhomVariants.RisingEatsGameId));
        Assert.Null(genB.ClientOf(PhomVariants.FlatEatsGameId));

        var sunwin = SocketDialects.SunwinTables;
        Assert.Equal(PhomVariants.FlatEatsGameId, sunwin.CanonicalOf(PhomWire.GameId));
        Assert.Null(sunwin.CanonicalOf(PhomVariants.RisingEatsGameId));
        Assert.Null(sunwin.ClientOf(PhomVariants.RisingEatsGameId));
    }

    /// <summary>D2: every 851 says <c>fP.pS</c> 4 — its page draws the card thrown and runs the next bar in that branch alone (§6).</summary>
    [Fact]
    public void A_discard_says_ps_4_in_every_851_of_the_generation_b_wire()
    {
        Assert.Equal(
            """[5,{"cmd":851,"fP":{"uid":"1001","dCs":50,"pS":4},"tP":{"uid":"1002"},"ssc":true}]""",
            FrameAssert.Json(PhomFrames.Turn(1001, card: 50, nextPlayerId: 1002, mayEat: true, GenerationB)));
        Assert.Equal(
            """[5,{"cmd":851,"fP":{"uid":"1001","dCs":50,"pS":4},"tP":{"uid":"1002"}}]""",
            FrameAssert.Json(PhomFrames.Turn(1001, card: 50, nextPlayerId: 1002, mayEat: null, GenerationB)));

        // Sunwin's wire is Sunwin's 851.
        Assert.Equal(
            FrameAssert.Json(PhomFrames.Turn(1001, card: 50, nextPlayerId: 1002, mayEat: true)),
            FrameAssert.Json(PhomFrames.Turn(1001, card: 50, nextPlayerId: 1002, mayEat: true, TableWireKind.Sunwin)));
        Assert.DoesNotContain("fP.pS", FrameAssert.Keys(PhomFrames.Turn(1001, 50, 1002, mayEat: null, TableWireKind.Sunwin)));
    }

    /// <summary>
    /// D3: an 853 shows the eater's balance as the table shows it (<c>fP.m</c>) — an eat moves no money — and flies <c>−mX</c> at the
    /// victim (<c>fP.lm</c>). Never without the balance on this wire (its page would write NaN), never with one on Sunwin's.
    /// </summary>
    [Fact]
    public void An_eat_shows_the_eaters_balance_and_its_price_taken_from_the_victim()
    {
        Assert.Equal(
            """[5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":8000,"m":300000,"lm":-8000},"cs":44,"ic":true,"sMs":[36,40,44,48,49,50,51],"sAC":[36,40,44,48,49,50,51,12,19,41]}]""",
            FrameAssert.Json(PhomFrames.Eaten(FinalEat, new PhomHints([36, 40, 44, 48, 49, 50, 51], [], [36, 40, 44, 48, 49, 50, 51, 12, 19, 41]), GenerationB, eaterBalance: 300_000)));
        Assert.Equal(
            """[5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":8000,"m":300000,"lm":-8000},"cs":44,"ic":true}]""",
            FrameAssert.Json(PhomFrames.Eaten(FinalEat, hints: null, GenerationB, eaterBalance: 300_000)));
        Assert.Equal(
            """[5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":2000,"m":0,"lm":-2000},"cs":44,"ic":false}]""",
            FrameAssert.Json(PhomFrames.Eaten(FinalEat with { Amount = 2_000, IsFinal = false }, hints: null, GenerationB, eaterBalance: 0)));

        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.Eaten(FinalEat, hints: null, GenerationB, eaterBalance: null));
        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.Eaten(FinalEat, hints: null, GenerationB, eaterBalance: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.Eaten(FinalEat, hints: null, GenerationB, eaterBalance: 9_007_199_254_740_992));

        // Sunwin's wire is Sunwin's 853, and takes no balance.
        Assert.Equal(FrameAssert.Json(PhomFrames.Eaten(FinalEat)), FrameAssert.Json(PhomFrames.Eaten(FinalEat, hints: null, TableWireKind.Sunwin, eaterBalance: null)));
        Assert.Throws<ArgumentException>(() => PhomFrames.Eaten(FinalEat, hints: null, TableWireKind.Sunwin, eaterBalance: 300_000));
    }

    /// <summary>
    /// D4: the snapshot of a running round for a seat that comes back says <c>tft</c> 20,000 beside <c>rmT</c>; the send button
    /// (<c>sAMC</c>) outside the rows; <c>pS</c> 5 where Sunwin's says 7; <c>re</c> true and <c>gS</c> 4 (the common table frame).
    /// </summary>
    [Fact]
    public void A_seat_that_comes_back_reads_the_bars_length_its_send_button_outside_the_rows_and_no_ps_7()
    {
        Assert.Equal(
            """[5,{"cmd":202,"b":2000,"gS":4,"rmT":14500,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"Avatar1","r":false,"As":{},"pi":true,"pS":4,"rmC":6,"dCs":[38,14,9],"sCs":[]},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"Avatar2","r":false,"As":{},"pi":true,"pS":5,"rmC":3,"dCs":[13,21,43],"sCs":[],"cs":[12,19,41],"sAC":[12,19,41]},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":250000,"C":false,"a":"Avatar3","r":false,"As":{},"pi":false,"pS":0}]"""
            + ""","sAMC":[12],"re":true,"cP":"1002","tft":20000,"ns":2,"mes":[{"uid":"1001","meid":1,"cs":[0,4,8]},{"uid":"1002","meid":2,"cs":[36,40,44,48]},{"uid":"1002","meid":3,"cs":[49,50,51]}]}]""",
            FrameAssert.Json(PhomFrames.ResumeSnapshot(Playing, Resume)));

        // Another seat's snapshot of the same moment: no hand, no button, the sender's row still says 5.
        var other = PhomFrames.ResumeSnapshot(Playing, Resume with { PlayerId = 1001, Hand = [1, 2, 3, 5, 6, 7], Turn = null });
        Assert.DoesNotContain("sAMC", FrameAssert.Keys(other));
        Assert.Equal(5, other[1]!["ps"]!.AsArray().Single(row => (string)row!["uid"]! == "1002")!["pS"]!.GetValue<long>());

        // Sunwin's wire keeps its snapshot: re 1, gS 3, no tft, sAMC on the row, pS 7.
        var sunwin = (JsonObject)PhomFrames.ResumeSnapshot(Playing with { Wire = TableWireKind.Sunwin }, Resume)[1]!;
        Assert.Equal((1L, 3L), (sunwin["re"]!.GetValue<long>(), sunwin["gS"]!.GetValue<long>()));
        Assert.False(sunwin.ContainsKey("tft") || sunwin.ContainsKey("sAMC"));
        var own = sunwin["ps"]!.AsArray().Single(row => (string)row!["uid"]! == "1002")!;
        Assert.Equal((7L, "[12]"), (own["pS"]!.GetValue<long>(), own["sAMC"]!.ToJsonString()));
    }

    /// <summary>D4: a seat that only watches the round reads <c>tft</c> too; no <c>re</c>, no hand.</summary>
    [Fact]
    public void A_seat_that_watches_reads_the_bars_length_too()
    {
        var watch = (JsonObject)PhomFrames.WatchSnapshot(Playing, new PhomWatch(1003, TurnPlayerId: 1002, TurnMillisecondsLeft: 9_000, StockLeft: 2, OnTheTable, Progress))[1]!;
        Assert.Equal((4L, 20_000L, 9_000L), (watch["gS"]!.GetValue<long>(), watch["tft"]!.GetValue<long>(), watch["rmT"]!.GetValue<long>()));
        Assert.False(watch.ContainsKey("re") || watch.ContainsKey("sAMC"));
        Assert.DoesNotContain(watch["ps"]!.AsArray(), row => row!.AsObject().ContainsKey("cs"));
        Assert.Equal([true, true, false], watch["ps"]!.AsArray().Select(row => row!["pi"]!.GetValue<bool>()));

        var sunwin = (JsonObject)PhomFrames.WatchSnapshot(Playing with { Wire = TableWireKind.Sunwin }, new PhomWatch(1003, 1002, 9_000, 2, OnTheTable, Progress))[1]!;
        Assert.False(sunwin.ContainsKey("tft"));
    }

    /// <summary>
    /// D4: every 202 that is not the round's own snapshot draws no row as dealt (<c>pi:false</c>) — its page reads <c>dCs</c> off a
    /// dealt row, and a plain row has none (PC:216, :267). Sunwin's plain snapshot has no <c>pi</c>.
    /// </summary>
    [Fact]
    public void A_plain_snapshot_draws_no_row_as_dealt()
    {
        var plain = (JsonObject)PhomFrames.Snapshot(Playing)[1]!;
        Assert.Equal([false, false, false], plain["ps"]!.AsArray().Select(row => row!["pi"]!.GetValue<bool>()));
        var waiting = (JsonObject)PhomFrames.Snapshot(Playing with { Phase = TablePhase.Waiting })[1]!;
        Assert.Equal([false, false, false], waiting["ps"]!.AsArray().Select(row => row!["pi"]!.GetValue<bool>()));

        // Every other byte is the common frame's; Sunwin's is the common frame itself.
        foreach (var row in plain["ps"]!.AsArray())
        {
            row!["pi"] = true;
        }

        Assert.Equal(FrameAssert.Json(TableFrames.Snapshot(Playing with { Players = [.. Playing.Players.Select(seat => seat with { Dealt = true })] })), FrameAssert.Json(new JsonArray(5, plain.DeepClone())));
        var sunwin = Playing with { Wire = TableWireKind.Sunwin };
        Assert.Equal(FrameAssert.Json(TableFrames.Snapshot(sunwin)), FrameAssert.Json(PhomFrames.Snapshot(sunwin)));
        Assert.DoesNotContain("ps.pi", FrameAssert.Keys(PhomFrames.Snapshot(sunwin)));
    }

    /// <summary>
    /// D5: no row of an 855 says <c>mes</c> — its page lays every row's melds again at the round's end, and a meld laid in the round
    /// would show twice (§10). A win by a lay or a send down to one card is <c>fP:{uid, pS:6, lCs:[]}</c>. <c>fT</c> 13 is never sent.
    /// </summary>
    [Fact]
    public void A_result_lays_no_meld_twice_and_a_win_by_one_card_left_has_no_melds_to_show()
    {
        Assert.Equal(
            """[5,{"cmd":855,"fP":{"uid":"1001","pS":4,"cs":47},"ps":[{"uid":"1001","mX":-16000,"fT":4,"m":484000,"pt":47,"cs":[27,26,29]},{"uid":"1002","mX":15680,"fT":11,"m":315680,"pt":13,"cs":[12]}]}]""",
            FrameAssert.Json(PhomFrames.LastDiscard(1001, card: 47, Rows, GenerationB)));
        Assert.Equal(
            """[5,{"cmd":855,"fP":{"uid":"1002","pS":6,"lCs":[]},"ps":[{"uid":"1001","mX":-16000,"fT":12,"m":484000,"pt":47,"cs":[27,26,29]},{"uid":"1002","mX":15680,"fT":10,"m":315680,"pt":13,"cs":[12]}]}]""",
            FrameAssert.Json(PhomFrames.Declared(1002, [], [Rows[0] with { Place = 12 }, Rows[1] with { Place = 10 }], GenerationB)));
        Assert.Equal(
            """[5,{"cmd":855,"fP":{"uid":"1002","pS":6,"lCs":[{"cs":[36,40,44,48]},{"cs":[49,50,51]}]},"ps":[{"uid":"1001","mX":-16000,"fT":0,"m":484000,"pt":47,"cs":[27,26,29]},{"uid":"1002","mX":15680,"fT":10,"m":315680,"pt":13,"cs":[12]}]}]""",
            FrameAssert.Json(PhomFrames.Declared(1002, [new PhomMeld(0, [36, 40, 44, 48]), new PhomMeld(0, [49, 50, 51])], [Rows[0] with { Place = 0 }, Rows[1] with { Place = 10 }], GenerationB)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.LastDiscard(1001, 47, [Rows[0] with { Place = 13 }, Rows[1]], GenerationB));

        // Sunwin's wire is Sunwin's 855, its melds on the rows.
        Assert.Equal(FrameAssert.Json(PhomFrames.LastDiscard(1001, 47, Rows)), FrameAssert.Json(PhomFrames.LastDiscard(1001, 47, Rows, TableWireKind.Sunwin)));
        Assert.Contains("ps.mes", FrameAssert.Keys(PhomFrames.LastDiscard(1001, 47, Rows, TableWireKind.Sunwin)));
    }
}
