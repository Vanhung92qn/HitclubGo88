using Games.XiTo;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xì Tố's frames on the generation-B wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-XI-TO.md §4-§9), character for character in JSON — the
/// only codec of its client —, beside Sunwin's of the same round: an 803 and an 804 that always have <c>fP</c> (<c>{uid:""}</c> where no
/// move is to tell), the pots counted from 1, each result row marked won or lost (<c>iw</c>) and a hand labelled 9 sent as 8; a 202 of a
/// running round with <c>cs</c> on every row, <c>fc:-1</c> on the receiver's own row before it chose, and no avatar. Every other byte is
/// Sunwin's, and the overloads without a wire are Sunwin's (XiToFramesTests pins those in both codecs).
/// </summary>
public sealed class XiToGenerationBFramesTests
{
    private const TableWireKind GenerationB = TableWireKind.GenerationB;

    private static readonly TableSnapshot Playing = new(
        Stake: 100,
        TablePhase.Playing,
        Seats: 5,
        ResultMilliseconds: 7_000,
        [
            new TableSeat(1001, 0, "p1", 990_000, IsOwner: true, "/a/1.png", IsReady: false, 10_000, Dealt: true),
            new TableSeat(1002, 1, "p2", 995_000, IsOwner: false, "/a/2.png", IsReady: false, 5_000, Dealt: true),
            new TableSeat(1003, 2, "p3", 1_000_000, IsOwner: false, "/a/3.png", IsReady: true, 0, Dealt: false),
        ]);

    // While the cards are chosen: the antes are each seat's bet and the street's (docs/cong/go88/HOP-DONG-XI-TO.md §13), no card face up, no pot.
    private static readonly XiToRoundOnTable Choosing = new(
        MaxBet: 100,
        [new XiToSeatInRound(1001, XiToSeatStatus.None, 100, 9_900, []), new XiToSeatInRound(1002, XiToSeatStatus.None, 100, 4_900, [])],
        Pots: []);

    // The fourth card dealt: 1001 checked, 1002 is to act; the antes and the third card's street are the pots.
    private static readonly XiToRoundOnTable Betting = new(
        MaxBet: 0,
        [new XiToSeatInRound(1001, XiToSeatStatus.Check, 0, 9_300, [25, 48, 34]), new XiToSeatInRound(1002, XiToSeatStatus.ToAct, 0, 4_300, [51, 50, 30])],
        Pots: [200, 1_200]);

    /// <summary>
    /// D6: the generation-B wire names Xì Tố 2007 — three streets from the third card, no cap — by the client's 7, and never reaches
    /// Sunwin's 7; Sunwin's wire names its own 7 and never reaches 2007.
    /// </summary>
    [Fact]
    public void The_generation_b_wire_names_xi_to_2007_by_the_clients_7_and_sunwins_wire_never_reaches_2007()
    {
        var genB = SocketDialects.SimmsJsonTables;
        Assert.Equal(XiToVariants.UncappedThreeStreetsGameId, genB.CanonicalOf(XiToWire.GameId));
        Assert.Equal(XiToWire.GameId, genB.ClientOf(XiToVariants.UncappedThreeStreetsGameId));
        Assert.Null(genB.CanonicalOf(XiToVariants.UncappedThreeStreetsGameId));
        Assert.Null(genB.ClientOf(XiToVariants.CappedFourStreetsGameId));

        var sunwin = SocketDialects.SunwinTables;
        Assert.Equal(XiToVariants.CappedFourStreetsGameId, sunwin.CanonicalOf(XiToWire.GameId));
        Assert.Null(sunwin.CanonicalOf(XiToVariants.UncappedThreeStreetsGameId));
        Assert.Null(sunwin.ClientOf(XiToVariants.UncappedThreeStreetsGameId));
    }

    [Fact]
    public void The_street_of_the_antes_no_move_closed_has_fP_of_nobody_and_the_pots_count_from_1()
    {
        XiToUpCards[] seats = [new(1001, [25, 48], 9_900), new(1002, [51, 50], 4_900)];

        // 1002's kings bet first; the antes are pot 1 (L-X1).
        var generationB = XiToFrames.StreetDealt(closing: null, seats, 1002, [200], GenerationB).ToJsonString();
        Assert.Equal(
            """[5,{"cmd":803,"fP":{"uid":""},"ps":[{"uid":"1001","cs":[25,48],"cb":0,"m":9900},{"uid":"1002","cs":[51,50],"cb":0,"m":4900}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":1,"m":200}]}]""",
            generationB);

        // Sunwin's has no fP there and counts from 0; the overload without a wire is Sunwin's.
        var sunwin = XiToFrames.StreetDealt(closing: null, seats, 1002, [200], TableWireKind.Sunwin).ToJsonString();
        Assert.Equal(XiToFrames.StreetDealt(closing: null, seats, 1002, [200]).ToJsonString(), sunwin);
        Assert.Equal(sunwin, generationB.Replace("\"fP\":{\"uid\":\"\"},", "", StringComparison.Ordinal).Replace("\"id\":1", "\"id\":0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_street_a_move_closed_is_sunwins_with_the_pots_counted_from_1()
    {
        var closing = new XiToMove(1001, XiToSeatStatus.Call, 600, 9_300);
        XiToUpCards[] seats = [new(1001, [25, 48, 34], 9_300), new(1002, [51, 50, 30], 4_300)];

        var generationB = XiToFrames.StreetDealt(closing, seats, 1002, [200, 1_200], GenerationB).ToJsonString();
        Assert.Equal(
            """[5,{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":600,"m":9300},"ps":[{"uid":"1001","cs":[25,48,34],"cb":0,"m":9300},{"uid":"1002","cs":[51,50,30],"cb":0,"m":4300}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":1,"m":200},{"id":2,"m":1200}]}]""",
            generationB);
        Assert.Equal(
            XiToFrames.StreetDealt(closing, seats, 1002, [200, 1_200]).ToJsonString(),
            generationB.Replace("\"id\":1,", "\"id\":0,", StringComparison.Ordinal).Replace("\"id\":2,", "\"id\":1,", StringComparison.Ordinal));
    }

    [Fact]
    public void A_result_marks_each_row_won_when_its_net_is_above_0_labels_a_9_as_8_and_counts_the_pots_from_1()
    {
        // 1002's T♠ J♠ Q♠ K♠ A♠ is Sunwin's 9, "TPS Thượng": the generation-B page has no label for it and is sent 8 (L-X2).
        var last = new XiToLastMove(XiToSeatStatus.Call, 600, new XiToSeatResult(1001, 9_500, 999_500, -500, new XiToShownHand(0, [25, 34, 43, 50, 31])));
        XiToSeatResult[] others = [new(1002, 5_588, 1_000_588, 588, new XiToShownHand(9, [36, 40, 44, 48, 0])), new(1003, 300, 1_000_300, 0, Shown: null)];
        XiToPot[] pots = [new(1_300, 1002), new(400, 1002)];

        var generationB = XiToFrames.Finished(last, others, pots, GenerationB).ToJsonString();
        Assert.Equal(
            """[5,{"cmd":804,"fP":{"uid":"1001","pS":2,"cb":600,"m":9500,"mX":-500,"iw":false,"rM":999500,"rh":0,"cs":[25,34,43,50,31]},"ps":["""
            + """{"uid":"1002","m":5588,"mX":588,"iw":true,"rM":1000588,"rh":8,"cs":[36,40,44,48,0]},{"uid":"1003","m":300,"mX":0,"iw":false,"rM":1000300}],"pots":"""
            + """[{"id":1,"m":1300,"uid":"1002"},{"id":2,"m":400,"uid":"1002"}]}]""",
            generationB);

        // A net of 0 is no win. Every other byte is Sunwin's, whose 9 stays 9.
        Assert.Equal(
            XiToFrames.Finished(last, others, pots).ToJsonString(),
            generationB.Replace(",\"iw\":true", "", StringComparison.Ordinal).Replace(",\"iw\":false", "", StringComparison.Ordinal)
                .Replace("\"rh\":8", "\"rh\":9", StringComparison.Ordinal)
                .Replace("\"id\":1,", "\"id\":0,", StringComparison.Ordinal).Replace("\"id\":2,", "\"id\":1,", StringComparison.Ordinal));
        Assert.Equal(XiToFrames.Finished(last, others, pots).ToJsonString(), XiToFrames.Finished(last, others, pots, TableWireKind.Sunwin).ToJsonString());

        // A label of 8 or below is the same on both wires.
        Assert.Contains("\"rh\":8", XiToFrames.Finished(last, [others[0] with { Shown = new XiToShownHand(8, [36, 40, 44, 48, 32]) }, others[1]], pots).ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_round_nobody_could_bet_in_ends_with_fP_of_nobody_and_every_seat_in_ps()
    {
        XiToSeatResult[] rows = [new(1001, 196, 196, 96, new XiToShownHand(1, [51, 50, 25, 34, 43])), new(1002, 0, 0, -100, new XiToShownHand(0, [0, 30, 31, 40, 44]))];
        XiToPot[] pots = [new(200, 1001)];

        // Its page applies fP and reads fP.uid unchecked (XiToController.ts:330-333 at Go88), and passes over a row of nobody (:1093).
        Assert.Equal(
            """[5,{"cmd":804,"fP":{"uid":""},"ps":[{"uid":"1001","m":196,"mX":96,"iw":true,"rM":196,"rh":1,"cs":[51,50,25,34,43]},"""
            + """{"uid":"1002","m":0,"mX":-100,"iw":false,"rM":0,"rh":0,"cs":[0,30,31,40,44]}],"pots":[{"id":1,"m":200,"uid":"1001"}]}]""",
            XiToFrames.Finished(last: null, rows, pots, GenerationB).ToJsonString());
        Assert.DoesNotContain("\"fP\"", XiToFrames.Finished(last: null, rows, pots, TableWireKind.Sunwin).ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_seat_that_comes_back_before_it_chose_reads_fc_minus_1_and_every_other_row_an_empty_cs()
    {
        var resume = new XiToResume(1002, [51, 37], Hole: null, TurnMilliseconds: 0);
        var generationB = XiToFrames.ResumeSnapshot(Playing with { Wire = GenerationB }, 1_000, 10_000, Choosing, resume).ToJsonString();
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":4,"rmT":0,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":9900,"C":true,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":100,"pi":true,"cs":[]},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":4900,"C":false,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":100,"pi":true,"cs":[51,37],"fc":-1},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":0,"C":false,"a":"","r":true,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false,"cs":[]}]"""
            + ""","mMBI":1000,"MMBI":10000,"mb":100,"pots":[],"re":1}]""",
            generationB);

        // Sunwin's: the avatars, no fc before the choice, cs on the receiver's row alone; re 1 on both.
        Assert.Equal(
            NoAvatar(XiToFrames.ResumeSnapshot(Playing, 1_000, 10_000, Choosing, resume).ToJsonString())
                .Replace("\"pi\":true}", "\"pi\":true,\"cs\":[]}", StringComparison.Ordinal).Replace("\"pi\":false}", "\"pi\":false,\"cs\":[]}", StringComparison.Ordinal)
                .Replace("\"cs\":[51,37]}", "\"cs\":[51,37],\"fc\":-1}", StringComparison.Ordinal),
            generationB);
    }

    [Fact]
    public void A_seat_that_comes_back_after_it_chose_reads_its_hole_card_first_named_in_fc_and_the_pots_from_1()
    {
        var resume = new XiToResume(1002, [37, 51, 50, 30], Hole: 37, TurnMilliseconds: 15_000);
        var body = XiToFrames.ResumeSnapshot(Playing with { Wire = GenerationB }, 1_000, 10_000, Betting, resume)[1]!;
        var rows = body["ps"]!.AsArray();
        Assert.Equal(("[25,48,34]", (string?)null), (rows[0]!["cs"]!.ToJsonString(), rows[0]!["fc"]?.ToJsonString()));
        Assert.Equal(("[37,51,50,30]", "37"), (rows[1]!["cs"]!.ToJsonString(), rows[1]!["fc"]!.ToJsonString()));
        Assert.Equal(("[]", (string?)null), (rows[2]!["cs"]!.ToJsonString(), rows[2]!["fc"]?.ToJsonString()));
        Assert.Equal("""[{"id":1,"m":200},{"id":2,"m":1200}]""", body["pots"]!.ToJsonString());
        Assert.Equal((15_000L, 1L), ((long)body["rmT"]!, (long)body["re"]!));
    }

    [Fact]
    public void A_202_for_a_page_that_watches_has_a_cs_on_every_row_no_fc_and_no_re()
    {
        var generationB = XiToFrames.WatchSnapshot(Playing with { Wire = GenerationB }, 1_000, 10_000, Betting, 15_000)[1]!;
        Assert.Null(generationB["re"]);
        Assert.Equal(["[25,48,34]", "[51,50,30]", "[]"], generationB["ps"]!.AsArray().Select(row => row!["cs"]!.ToJsonString()));
        Assert.All(generationB["ps"]!.AsArray(), row => Assert.Equal(((string?)null, ""), (row!["fc"]?.ToJsonString(), (string)row["a"]!)));
        Assert.Equal("""[{"id":1,"m":200},{"id":2,"m":1200}]""", generationB["pots"]!.ToJsonString());

        // While the cards are chosen nobody has a card face up: an empty cs on every row.
        var choosing = XiToFrames.WatchSnapshot(Playing with { Wire = GenerationB }, 1_000, 10_000, Choosing, 0)[1]!;
        Assert.All(choosing["ps"]!.AsArray(), row => Assert.Equal("[]", row!["cs"]!.ToJsonString()));
    }

    [Fact]
    public void A_202_of_a_waiting_table_has_no_cs_and_no_avatar()
    {
        var waiting = Playing with { Phase = TablePhase.Waiting, Players = [.. Playing.Players.Select(player => player with { Dealt = false })] };

        // Its page reads cs only while it views a round (XiToController.ts:258-268 at Go88).
        var generationB = XiToFrames.Snapshot(waiting with { Wire = GenerationB }, 1_000, 10_000, round: null).ToJsonString();
        Assert.Equal(NoAvatar(XiToFrames.Snapshot(waiting, 1_000, 10_000, round: null).ToJsonString()), generationB);
        Assert.DoesNotContain("\"cs\"", generationB, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wire_that_is_neither_is_no_frame()
    {
        const TableWireKind Neither = (TableWireKind)7;
        XiToSeatResult[] rows = [new(1001, 1, 1, 0, null), new(1002, 1, 1, 0, null)];
        Assert.Throws<ArgumentOutOfRangeException>(() => XiToFrames.StreetDealt(null, [new(1001, [25, 48], 1), new(1002, [51, 50], 1)], 1002, [200], Neither));
        Assert.Throws<ArgumentOutOfRangeException>(() => XiToFrames.Finished(null, rows, [new XiToPot(2, 1001)], Neither));
        Assert.Throws<ArgumentOutOfRangeException>(() => XiToFrames.Snapshot(Playing with { Wire = Neither }, 1_000, 10_000, Choosing));
        Assert.Throws<ArgumentOutOfRangeException>(() => XiToFrames.WatchSnapshot(Playing with { Wire = Neither }, 1_000, 10_000, Choosing, 0));
    }

    private static string NoAvatar(string frame) =>
        frame.Replace("\"/a/1.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/2.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/3.png\"", "\"\"", StringComparison.Ordinal);
}
