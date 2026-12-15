using Games.Lieng;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Liêng's frames on the generation-B wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-LIENG.md §4-§9), character for character in JSON — the
/// only codec of its client —, beside Sunwin's of the same round: a 700 with a row of each seat dealt in and nothing that moves chips; the
/// bare 701 of a round nobody bet in; a 702 that always has <c>fP</c> and marks each row won or lost (<c>iw</c>); a 202 with <c>cs</c> on
/// every row, <c>re</c> true and no avatar. Every other byte is Sunwin's, and the overloads without a wire are Sunwin's (LiengFramesTests
/// pins those in both codecs).
/// </summary>
public sealed class LiengGenerationBFramesTests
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

    // 1001 raised to 300; 1002 is to act, and turned 19 up.
    private static readonly LiengRoundOnTable Round = new(
        MaxBet: 300,
        [new LiengSeatInRound(1001, LiengSeatStatus.Raise, 300, 9_700, []), new LiengSeatInRound(1002, LiengSeatStatus.ToAct, 100, 4_900, [19])]);

    /// <summary>
    /// D6: the generation-B wire names Liêng 2005 — three full betting rounds — by the client's 5, and never reaches Sunwin's 5; Sunwin's
    /// wire names its own 5 and never reaches 2005.
    /// </summary>
    [Fact]
    public void The_generation_b_wire_names_lieng_2005_by_the_clients_5_and_sunwins_wire_never_reaches_2005()
    {
        var genB = SocketDialects.SimmsJsonTables;
        Assert.Equal(LiengVariants.ThreeBettingRoundsGameId, genB.CanonicalOf(LiengWire.GameId));
        Assert.Equal(LiengWire.GameId, genB.ClientOf(LiengVariants.ThreeBettingRoundsGameId));
        Assert.Null(genB.CanonicalOf(LiengVariants.ThreeBettingRoundsGameId));
        Assert.Null(genB.ClientOf(LiengVariants.OneBettingRoundGameId));

        var sunwin = SocketDialects.SunwinTables;
        Assert.Equal(LiengVariants.OneBettingRoundGameId, sunwin.CanonicalOf(LiengWire.GameId));
        Assert.Null(sunwin.CanonicalOf(LiengVariants.ThreeBettingRoundsGameId));
        Assert.Null(sunwin.ClientOf(LiengVariants.ThreeBettingRoundsGameId));
    }

    [Fact]
    public void A_deal_adds_a_row_of_each_seat_dealt_in_with_nothing_that_moves_chips()
    {
        // ps in lpi's order, each {uid, pi:true}: no cb — the page takes the ante off each seat itself, as Sunwin's does — and no pS.
        Assert.Equal(
            """[5,{"cmd":700,"cs":[46,50,2],"lpi":["1001","1002","1003"],"ps":[{"uid":"1001","pi":true},{"uid":"1002","pi":true},{"uid":"1003","pi":true}]}]""",
            LiengFrames.Deal([46, 50, 2], [1001, 1002, 1003], GenerationB).ToJsonString());

        // A seat not dealt in reads the same rows and no card.
        Assert.Equal(
            """[5,{"cmd":700,"cs":[],"lpi":["1002","1001"],"ps":[{"uid":"1002","pi":true},{"uid":"1001","pi":true}]}]""",
            LiengFrames.Deal([], [1002, 1001], GenerationB).ToJsonString());

        // Sunwin's has no ps, and the overload without a wire is Sunwin's.
        Assert.Equal(
            """[5,{"cmd":700,"cs":[46,50,2],"lpi":["1001","1002","1003"]}]""",
            LiengFrames.Deal([46, 50, 2], [1001, 1002, 1003], TableWireKind.Sunwin).ToJsonString());
        Assert.Equal(LiengFrames.Deal([46, 50, 2], [1001, 1002, 1003]).ToJsonString(), LiengFrames.Deal([46, 50, 2], [1001, 1002, 1003], TableWireKind.Sunwin).ToJsonString());
    }

    [Fact]
    public void A_round_nobody_bet_in_is_told_a_701_with_neither_fP_nor_tP() =>
        Assert.Equal("""[5,{"cmd":701}]""", LiengFrames.NobodyBets().ToJsonString());

    [Fact]
    public void A_result_marks_each_row_won_when_its_net_is_above_0_and_is_otherwise_sunwins()
    {
        var last = new LiengLastMove(LiengSeatStatus.Call, Bet: 10_000, new LiengSeatResult(1001, Chips: 74_780, RealMoney: 9_974_780, Net: 10_780, new LiengShownHand(11, [44, 49, 2])));
        LiengSeatResult[] others = [new(1002, 33_000, 1_033_000, -10_000, new LiengShownHand(3, [4, 13, 27])), new(1003, 39_000, 5_039_000, 0, Shown: null)];
        LiengPot[] pots = [new(21_000, 1001)];

        // A net of 0 is no win. The pots count from 0, as Sunwin's: the page reads no id.
        var generationB = LiengFrames.Finished(last, others, pots, GenerationB).ToJsonString();
        Assert.Equal(
            """[5,{"cmd":702,"fP":{"uid":"1001","pS":2,"cb":10000,"m":74780,"mX":10780,"iw":true,"rM":9974780,"rh":11,"cs":[44,49,2]},"ps":["""
            + """{"uid":"1002","m":33000,"mX":-10000,"iw":false,"rM":1033000,"rh":3,"cs":[4,13,27]},{"uid":"1003","m":39000,"mX":0,"iw":false,"rM":5039000}],"pots":"""
            + """[{"id":0,"m":21000,"uid":"1001"}]}]""",
            generationB);
        Assert.Equal(
            LiengFrames.Finished(last, others, pots).ToJsonString(),
            generationB.Replace(",\"iw\":true", "", StringComparison.Ordinal).Replace(",\"iw\":false", "", StringComparison.Ordinal));
    }

    [Fact]
    public void A_result_on_the_generation_B_wire_always_has_fP()
    {
        LiengSeatResult[] rows = [new(1001, 1_980, 2_980, 980, new LiengShownHand(12, [0, 1, 2])), new(1002, 0, 0, -1_000, new LiengShownHand(1, [16, 21, 36]))];
        LiengPot[] pots = [new(2_000, 1001)];

        // Its page reads fP.uid unchecked: a 702 without it never reaches that wire. Sunwin's has none when nobody bet.
        Assert.Throws<ArgumentNullException>(() => LiengFrames.Finished(last: null, rows, pots, GenerationB));
        Assert.DoesNotContain("\"fP\"", LiengFrames.Finished(last: null, rows, pots, TableWireKind.Sunwin).ToJsonString(), StringComparison.Ordinal);

        // A round nobody bet in: the game names the first seat of lpi, a check with the bet it has (L-L2) — and no other row of it.
        Assert.Equal(
            """[5,{"cmd":702,"fP":{"uid":"1001","pS":3,"cb":1000,"m":1980,"mX":980,"iw":true,"rM":2980,"rh":12,"cs":[0,1,2]},"ps":["""
            + """{"uid":"1002","m":0,"mX":-1000,"iw":false,"rM":0,"rh":1,"cs":[16,21,36]}],"pots":[{"id":0,"m":2000,"uid":"1001"}]}]""",
            LiengFrames.Finished(new LiengLastMove(LiengSeatStatus.Check, 1_000, rows[0]), [rows[1]], pots, GenerationB).ToJsonString());
    }

    [Fact]
    public void A_202_of_a_waiting_table_has_an_empty_cs_on_every_row_and_no_avatar()
    {
        var waiting = Playing with { Phase = TablePhase.Waiting, Players = [.. Playing.Players.Select(player => player with { Dealt = false })] };
        var generationB = LiengFrames.Snapshot(waiting with { Wire = GenerationB }, 1_000, 10_000, round: null).ToJsonString();
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":1,"rmT":0,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":10000,"C":true,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false,"cs":[]},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":5000,"C":false,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false,"cs":[]},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":0,"C":false,"a":"","r":true,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false,"cs":[]}]"""
            + ""","mMBI":1000,"MMBI":10000}]""",
            generationB);
        Assert.Equal(
            NoAvatar(LiengFrames.Snapshot(waiting, 1_000, 10_000, round: null).ToJsonString()).Replace("\"pi\":false}", "\"pi\":false,\"cs\":[]}", StringComparison.Ordinal),
            generationB);
    }

    [Fact]
    public void A_resume_has_re_true_the_receivers_own_cards_and_an_empty_cs_on_every_other_row()
    {
        var resume = new LiengResume(1002, [24, 25, 27], 15_000);
        var generationB = LiengFrames.ResumeSnapshot(Playing with { Wire = GenerationB }, 1_000, 10_000, Round, resume).ToJsonString();
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":4,"rmT":15000,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":9700,"C":true,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":4,"cb":300,"pi":true,"cs":[]},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":4900,"C":false,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":6,"cb":100,"pi":true,"fc":[19],"cs":[24,25,27]},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":0,"C":false,"a":"","r":true,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false,"cs":[]}]"""
            + ""","mMBI":1000,"MMBI":10000,"mb":300,"pots":[],"re":true}]""",
            generationB);

        // Sunwin's: re 1, the avatars, and cs on the receiver's row alone.
        var sunwin = LiengFrames.ResumeSnapshot(Playing, 1_000, 10_000, Round, resume).ToJsonString();
        Assert.Equal(
            NoAvatar(sunwin).Replace("\"pi\":true}", "\"pi\":true,\"cs\":[]}", StringComparison.Ordinal).Replace("\"pi\":false}", "\"pi\":false,\"cs\":[]}", StringComparison.Ordinal)
                .Replace("\"re\":1}", "\"re\":true}", StringComparison.Ordinal),
            generationB);
    }

    [Fact]
    public void A_202_for_a_page_that_watches_has_an_empty_cs_on_every_row_and_no_re()
    {
        var generationB = LiengFrames.WatchSnapshot(Playing with { Wire = GenerationB }, 1_000, 10_000, Round, 15_000)[1]!;
        Assert.Null(generationB["re"]);
        Assert.All(generationB["ps"]!.AsArray(), row => Assert.Equal(("[]", ""), (row!["cs"]!.ToJsonString(), (string)row["a"]!)));

        // The plain 202 of a running round, its rows dealt in as they were dealt: the same.
        var plain = LiengFrames.Snapshot(Playing with { Wire = GenerationB }, 1_000, 10_000, Round)[1]!;
        Assert.All(plain["ps"]!.AsArray(), row => Assert.Equal("[]", row!["cs"]!.ToJsonString()));
        Assert.Equal(4L, (long)plain["gS"]!);
    }

    [Fact]
    public void A_wire_that_is_neither_is_no_frame()
    {
        const TableWireKind Neither = (TableWireKind)7;
        LiengSeatResult[] rows = [new(1001, 1, 1, 0, null), new(1002, 1, 1, 0, null)];
        Assert.Throws<ArgumentOutOfRangeException>(() => LiengFrames.Deal([], [1001, 1002], Neither));
        Assert.Throws<ArgumentOutOfRangeException>(() => LiengFrames.Finished(null, rows, [new LiengPot(2, 1001)], Neither));
        Assert.Throws<ArgumentOutOfRangeException>(() => LiengFrames.Snapshot(Playing with { Wire = Neither }, 1_000, 10_000, Round));
        Assert.Throws<ArgumentOutOfRangeException>(() => LiengFrames.WatchSnapshot(Playing with { Wire = Neither }, 1_000, 10_000, Round, 0));
    }

    private static string NoAvatar(string frame) =>
        frame.Replace("\"/a/1.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/2.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/3.png\"", "\"\"", StringComparison.Ordinal);
}
