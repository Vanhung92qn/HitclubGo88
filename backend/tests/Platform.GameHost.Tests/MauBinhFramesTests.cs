using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Mậu Binh's golden frames (contract: docs/HOP-DONG-MAU-BINH.md): 600, 603, the refused declaration, 607 and 602,
/// character for character in JSON and byte for byte in MessagePack — the bytes written out from the MessagePack
/// specification. Cards are codes 0 to 51 (<c>(face − 1) × 4 + suit</c>), in wire order.
/// </summary>
public sealed class MauBinhFramesTests
{
    private static readonly int[] Hand = [6, 18, 34, 42, 50, 44, 45, 11, 25, 28, 0, 13, 23];
    private static readonly int[] Other = [1, 2, 3, 4, 5, 7, 8, 9, 10, 12, 14, 15, 16];

    [Fact]
    public void A_deal_is_the_receivers_thirteen_in_wire_order_and_who_was_dealt_in()
    {
        FrameAssert.Golden(
            """[5,{"cmd":600,"cs":[6,18,34,42,50,44,45,11,25,28,0,13,23],"lpi":["1001","1002"]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-02-58-"  // "cmd":600
            + "A2-63-73-9D-06-12-22-2A-32-2C-2D-0B-19-1C-00-0D-17-"  // "cs":[13 codes]
            + "A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32",  // "lpi":["1001","1002"]
            MauBinhFrames.Deal(Hand, [1001, 1002]));
    }

    [Fact]
    public void A_seat_not_dealt_in_gets_the_deal_with_no_cards()
    {
        FrameAssert.Golden(
            """[5,{"cmd":600,"cs":[],"lpi":["1001","1002"]}]""",
            "92-05-83-A3-63-6D-64-CD-02-58-"
            + "A2-63-73-90-"  // "cs":[]
            + "A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32",
            MauBinhFrames.Deal([], [1001, 1002]));
    }

    [Fact]
    public void A_deal_of_twelve_cards_a_card_twice_or_one_player_never_reaches_the_wire()
    {
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Deal(Hand[..12], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Deal([.. Hand[..12], 6], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Deal([.. Hand[..12], 52], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Deal(Hand, [1001]));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Deal(Hand, [1001, 1001]));
    }

    [Fact]
    public void Done_and_arranging_again_are_told_to_the_table_and_the_mau_binh_code_to_the_declarer_alone()
    {
        FrameAssert.Golden(
            """[5,{"cmd":603,"uid":"1001","iar":true}]""",
            "92-05-83-A3-63-6D-64-CD-02-5B-"  // "cmd":603
            + "A3-75-69-64-A4-31-30-30-31-"  // "uid":"1001"
            + "A3-69-61-72-C3",  // "iar":true
            MauBinhFrames.Arranged(1001, done: true));
        FrameAssert.Golden(
            """[5,{"cmd":603,"uid":"1001","iar":false}]""",
            "92-05-83-A3-63-6D-64-CD-02-5B-A3-75-69-64-A4-31-30-30-31-A3-69-61-72-C2",
            MauBinhFrames.Arranged(1001, done: false));
        FrameAssert.Golden(
            """[5,{"cmd":603,"uid":"1001","iar":true,"r":10}]""",
            "92-05-84-A3-63-6D-64-CD-02-5B-A3-75-69-64-A4-31-30-30-31-A3-69-61-72-C3-"
            + "A1-72-0A",  // "r":10
            MauBinhFrames.Arranged(1001, done: true, naturalCode: 10));
    }

    [Theory]
    [InlineData(1)] // "Binh Lủng": would lock the seat out of Xếp Lại before the result
    [InlineData(6)]
    [InlineData(12)]
    public void A_code_that_is_no_mau_binh_never_goes_with_603(int code) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MauBinhFrames.Arranged(1001, done: true, naturalCode: code));

    [Fact]
    public void A_code_never_goes_with_arranging_again() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MauBinhFrames.Arranged(1001, done: false, naturalCode: 10));

    [Fact]
    public void A_refused_declaration_is_cmd_1_with_c_600_and_a_countdown_is_607_with_T()
    {
        FrameAssert.Golden(
            """[5,{"cmd":1,"c":600}]""",
            "92-05-82-A3-63-6D-64-01-A1-63-CD-02-58",
            MauBinhFrames.DeclareRefused());
        FrameAssert.Golden(
            """[5,{"cmd":607,"T":7000}]""",
            "92-05-82-A3-63-6D-64-CD-02-5F-A1-54-CD-1B-58",
            MauBinhFrames.Countdown(7_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => MauBinhFrames.Countdown(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MauBinhFrames.Countdown(60_001));
    }

    /// <summary>A four-seat table in mid-round: two seats dealt in, 1001 the receiver (done, a dragon declared), 1002 arranging.</summary>
    private static readonly TableSnapshot Table = new(
        Stake: 1_000,
        TablePhase.Playing,
        Seats: 4,
        ResultMilliseconds: 7_000,
        [
            new TableSeat(1001, Seat: 0, "p1", 500_000, IsOwner: true, "/a/03.png", IsReady: false),
            new TableSeat(1002, Seat: 1, "p2", 300_000, IsOwner: false, "/a/07.png", IsReady: false),
        ]);

    private static readonly MauBinhSeatState[] States = [new(1001, Dealt: true, Done: true), new(1002, Dealt: true, Done: false)];

    [Fact]
    public void A_seat_comes_back_with_gS_4_re_true_and_its_own_rows_and_code_in_its_row_alone()
    {
        FrameAssert.Golden(
            """[5,{"cmd":202,"b":1000,"gS":4,"rmT":41500,"aid":1,"Mu":4,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"/a/03.png","r":false,"pi":true,"pS":3,"cs":[6,18,34,42,50,44,45,11,25,28,0,13,23],"rr":10},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"/a/07.png","r":false,"pi":true,"pS":2}],"re":true}]""",
            "92-05-8A-"  // array of 2, 5, map of 10
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-03-E8-"  // "b":1000
            + "A2-67-53-04-"  // "gS":4
            + "A3-72-6D-54-CD-A2-1C-"  // "rmT":41500
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-04-"  // "Mu":4
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-1B-58-"  // "tfeg":7000
            + "A2-70-73-92-"  // "ps": array of 2
            + "8B-"  // map of 11
            + "A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A2-70-31-A1-6D-CE-00-07-A1-20-A1-43-C3-"
            + "A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-"
            + "A2-70-69-C3-"  // "pi":true
            + "A2-70-53-03-"  // "pS":3
            + "A2-63-73-9D-06-12-22-2A-32-2C-2D-0B-19-1C-00-0D-17-"  // "cs"
            + "A2-72-72-0A-"  // "rr":10
            + "89-"  // map of 9
            + "A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A2-70-32-A1-6D-CE-00-04-93-E0-A1-43-C2-"
            + "A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-"
            + "A2-70-69-C3-A2-70-53-02-"
            + "A2-72-65-C3",  // "re":true
            MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(1001, Hand, NaturalCode: 10, MillisecondsLeft: 41_500, States)));
    }

    [Fact]
    public void A_resume_never_puts_a_hand_in_another_row_nor_resumes_a_seat_not_dealt_in()
    {
        var frame = MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(1002, Other, NaturalCode: null, MillisecondsLeft: 0, States));
        Assert.Equal(1, FrameAssert.Keys(frame).Count(k => k == "ps.cs"));
        Assert.DoesNotContain("ps.rr", FrameAssert.Keys(frame));
        Assert.Contains("\"uid\":\"1002\",\"sit\":1,\"dn\":\"p2\",\"m\":300000,\"C\":false,\"a\":\"/a/07.png\",\"r\":false,\"pi\":true,\"pS\":2,\"cs\":", FrameAssert.Json(frame), StringComparison.Ordinal);

        MauBinhSeatState[] viewer = [new(1001, Dealt: true, Done: true), new(1002, Dealt: false, Done: false)];
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(1002, Other, null, 0, viewer)));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(1003, Other, null, 0, States)));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(1001, Hand, NaturalCode: 1, 0, States)));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(1001, Hand, null, 60_001, States)));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(1001, Hand[..12], null, 0, States)));
    }

    private static MauBinhResultSeat Seat(long id, int[] cards, long opponent, int chi, int scoop, int total, int? code, long net, long balance) =>
        new(id, cards, [[new MauBinhCell(opponent, chi)], [new MauBinhCell(opponent, chi)], [new MauBinhCell(opponent, chi)]],
            scoop, ScoopAll: 0, Showdown: total - (3 * chi) - scoop, total, code, net, balance);

    // 1001 wins all three rows from 1002: 3 chi, sập hầm 3 — tp 6, mX 6 × 100 − 2% = 588.
    private static readonly MauBinhResult Scooped = new(AnyShowdown: false, AnyCompared: true, AnyScoop: true, AnyScoopAll: false,
    [
        Seat(1001, Hand, 1002, chi: 1, scoop: 3, total: 6, code: null, net: 588, balance: 500_588),
        Seat(1002, Other, 1001, chi: -1, scoop: -3, total: -6, code: null, net: -600, balance: 299_400),
    ]);

    // The 602 of Scooped — its body as JSON and as MessagePack (a map of 6) — for the result, and for the 202 that replays it.
    private const string ScoopedJson =
        """{"cmd":602,"hb":false,"hsc":true,"hsh":true,"hsl":false,"ps":["""
        + """{"uid":"1001","cs":[6,18,34,42,50,44,45,11,25,28,0,13,23],"gr":[[{"sc":1,"uid":"1002"}],[{"sc":1,"uid":"1002"}],[{"sc":1,"uid":"1002"}]],"psh":3,"psl":0,"rp":0,"tp":6,"mX":588,"m":500588},"""
        + """{"uid":"1002","cs":[1,2,3,4,5,7,8,9,10,12,14,15,16],"gr":[[{"sc":-1,"uid":"1001"}],[{"sc":-1,"uid":"1001"}],[{"sc":-1,"uid":"1001"}]],"psh":-3,"psl":0,"rp":0,"tp":-6,"mX":-600,"m":299400}]}""";

    private const string CellA = "91-82-A2-73-63-01-A3-75-69-64-A4-31-30-30-32-";  // [{"sc":1,"uid":"1002"}]
    private const string CellB = "91-82-A2-73-63-FF-A3-75-69-64-A4-31-30-30-31-";  // [{"sc":-1,"uid":"1001"}]

    private const string ScoopedHex =
        "86-"  // map of 6
        + "A3-63-6D-64-CD-02-5A-"  // "cmd":602
        + "A2-68-62-C2-"  // "hb":false
        + "A3-68-73-63-C3-"  // "hsc":true
        + "A3-68-73-68-C3-"  // "hsh":true
        + "A3-68-73-6C-C2-"  // "hsl":false
        + "A2-70-73-92-"  // "ps": array of 2
        + "89-"  // map of 9
        + "A3-75-69-64-A4-31-30-30-31-"  // "uid":"1001"
        + "A2-63-73-9D-06-12-22-2A-32-2C-2D-0B-19-1C-00-0D-17-"  // "cs"
        + "A2-67-72-93-" + CellA + CellA + CellA  // "gr"
        + "A3-70-73-68-03-"  // "psh":3
        + "A3-70-73-6C-00-"  // "psl":0
        + "A2-72-70-00-"  // "rp":0
        + "A2-74-70-06-"  // "tp":6
        + "A2-6D-58-CD-02-4C-"  // "mX":588
        + "A1-6D-CE-00-07-A3-6C-"  // "m":500588
        + "89-"
        + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
        + "A2-63-73-9D-01-02-03-04-05-07-08-09-0A-0C-0E-0F-10-"
        + "A2-67-72-93-" + CellB + CellB + CellB
        + "A3-70-73-68-FD-"  // "psh":-3
        + "A3-70-73-6C-00-"
        + "A2-72-70-00-"
        + "A2-74-70-FA-"  // "tp":-6
        + "A2-6D-58-D1-FD-A8-"  // "mX":-600
        + "A1-6D-CE-00-04-91-88";  // "m":299400

    [Fact]
    public void A_result_is_every_seats_cards_cells_scoops_totals_and_money() =>
        FrameAssert.Golden("[5," + ScoopedJson + "]", "92-05-" + ScoopedHex, MauBinhFrames.Finished(Scooped));

    /// <summary>The table in its result phase, as the frame tells it: waiting, the 602 it showed, 2.5 s of the phase left; 1003 sat down since.</summary>
    private static readonly TableSnapshot Showing = new(
        Stake: 1_000,
        TablePhase.Waiting,
        Seats: 4,
        ResultMilliseconds: 7_000,
        [
            new TableSeat(1001, Seat: 0, "p1", 500_000, IsOwner: true, "/a/03.png", IsReady: false, Dealt: true),
            new TableSeat(1002, Seat: 1, "p2", 300_000, IsOwner: false, "/a/07.png", IsReady: false, Dealt: true),
            new TableSeat(1003, Seat: 2, "p3", 100_000, IsOwner: false, "/a/05.png", IsReady: false),
        ],
        Result: MauBinhFrames.Finished(Scooped),
        ResultLeftMilliseconds: 2_500);

    [Fact]
    public void A_table_showing_a_result_is_gS_5_the_602_as_fi_and_the_time_left_and_every_row_says_whether_it_played()
    {
        FrameAssert.Golden(
            """[5,{"cmd":202,"b":1000,"gS":5,"rmT":2500,"aid":1,"Mu":4,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"/a/03.png","r":false,"pi":true,"pS":3},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"/a/07.png","r":false,"pi":true,"pS":3},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":100000,"C":false,"a":"/a/05.png","r":false,"pi":false,"pS":0}],"fi":"""
            + ScoopedJson + "}]",
            "92-05-8A-"  // array of 2, 5, map of 10
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-03-E8-"  // "b":1000
            + "A2-67-53-05-"  // "gS":5
            + "A3-72-6D-54-CD-09-C4-"  // "rmT":2500
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-04-"  // "Mu":4
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-1B-58-"  // "tfeg":7000
            + "A2-70-73-93-"  // "ps": array of 3
            + "89-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A2-70-31-A1-6D-CE-00-07-A1-20-A1-43-C3-"
            + "A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-"
            + "A2-70-69-C3-A2-70-53-03-"  // "pi":true,"pS":3
            + "89-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A2-70-32-A1-6D-CE-00-04-93-E0-A1-43-C2-"
            + "A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-"
            + "A2-70-69-C3-A2-70-53-03-"
            + "89-A3-75-69-64-A4-31-30-30-33-A3-73-69-74-02-A2-64-6E-A2-70-33-A1-6D-CE-00-01-86-A0-A1-43-C2-"
            + "A1-61-A9-2F-61-2F-30-35-2E-70-6E-67-A1-72-C2-"
            + "A2-70-69-C2-A2-70-53-00-"  // "pi":false,"pS":0
            + "A2-66-69-" + ScoopedHex,  // "fi": the 602's body
            MauBinhFrames.TableSnapshot(Showing));
    }

    [Fact]
    public void A_table_snapshot_is_gS_1_waiting_and_gS_4_while_a_round_is_on_with_pi_and_pS_and_no_card_nor_re()
    {
        var waiting = FrameAssert.Json(MauBinhFrames.TableSnapshot(Showing with
        {
            Result = null,
            ResultLeftMilliseconds = 0,
            CountdownMilliseconds = 4_200,
            Players = [.. Showing.Players.Select(player => player with { Dealt = false })],
        }));
        Assert.StartsWith("""[5,{"cmd":202,"b":1000,"gS":1,"rmT":4200,""", waiting, StringComparison.Ordinal);
        Assert.Equal(3, waiting.Split("\"pi\":false,\"pS\":0").Length - 1);

        // A viewer in mid-round: the rows dealt in read as arranging (the table does not say who is done), and nothing else.
        var playing = MauBinhFrames.TableSnapshot(Showing with { Phase = TablePhase.Playing, Result = null, ResultLeftMilliseconds = 0 });
        var json = FrameAssert.Json(playing);
        Assert.StartsWith("""[5,{"cmd":202,"b":1000,"gS":4,"rmT":0,""", json, StringComparison.Ordinal);
        Assert.Equal(2, json.Split("\"pi\":true,\"pS\":2}").Length - 1);
        Assert.Contains("\"uid\":\"1003\",\"sit\":2,\"dn\":\"p3\",\"m\":100000,\"C\":false,\"a\":\"/a/05.png\",\"r\":false,\"pi\":false,\"pS\":0}", json, StringComparison.Ordinal);
        var keys = FrameAssert.Keys(playing);
        Assert.DoesNotContain(keys, key => key.EndsWith("cs", StringComparison.Ordinal) || key == "re" || key == "fi");
    }

    [Fact]
    public void A_result_phase_is_told_with_the_602_it_showed_and_nothing_else()
    {
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.TableSnapshot(Showing with { Phase = TablePhase.Playing }));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.TableSnapshot(Showing with { Result = MauBinhFrames.Countdown(7_000) }));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.TableSnapshot(Showing with { ResultLeftMilliseconds = -1 }));
    }

    [Fact]
    public void Rr_goes_only_on_a_fouled_hand_or_a_mau_binh()
    {
        var showdown = new MauBinhResult(AnyShowdown: true, AnyCompared: false, AnyScoop: false, AnyScoopAll: false,
        [
            Seat(1001, Hand, 1002, chi: 0, scoop: 0, total: 6, code: null, net: 588, balance: 500_588),
            Seat(1002, Other, 1001, chi: 0, scoop: 0, total: -6, code: 1, net: -600, balance: 299_400),
        ]);
        var keys = FrameAssert.Keys(MauBinhFrames.Finished(showdown));
        Assert.Equal(1, keys.Count(k => k == "ps.rr"));
        Assert.Contains("\"rp\":-6,\"tp\":-6,\"rr\":1,\"mX\":-600", FrameAssert.Json(MauBinhFrames.Finished(showdown)), StringComparison.Ordinal);
        Assert.DoesNotContain("ps.rr", FrameAssert.Keys(MauBinhFrames.Finished(Scooped)));
    }

    [Fact]
    public void A_result_that_does_not_add_up_never_reaches_the_wire()
    {
        MauBinhResult With(params MauBinhResultSeat[] seats) => Scooped with { Seats = seats };
        var (a, b) = (Scooped.Seats[0], Scooped.Seats[1]);

        // tp is not the sum of its parts.
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Finished(With(a with { Total = 7 }, b with { Total = -7 })));
        // The totals do not sum to zero.
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Finished(With(a, b with { Scoop = -2, Total = -5 })));
        // A cell without its mirror.
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Finished(With(a with { Rows = [[new(1002, 2)], [new(1002, 1)], [new(1002, 1)]], Total = 6, Showdown = -1 }, b)));
        // A card in two hands, a cell against oneself, a code that is no Mậu Binh.
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Finished(With(a, b with { Cards = [6, .. Other[1..]] })));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Finished(With(a with { Rows = [[new(1001, 1)], [new(1002, 1)], [new(1002, 1)]] }, b)));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Finished(With(a with { Code = 7 }, b)));
        Assert.ThrowsAny<ArgumentException>(() => MauBinhFrames.Finished(With(a)));
    }
}
