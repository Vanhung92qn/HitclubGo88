using System.Text.Json.Nodes;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Cào Rùa's frames (docs/cong/go88/HOP-DONG-CAO-RUA.md §5-§9), character for character in JSON — the only codec of its generation-B
/// client. The goldens are written out from the contract, never produced by the builder under test.
/// </summary>
public sealed class CaoRuaFramesTests
{
    private const string Row1 = """{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"Avatar1","r":false,"As":{}""";
    private const string Row2 = """{"uid":"1002","sit":2,"dn":"p2","m":300000,"C":false,"a":"Avatar2","r":false,"As":{}""";
    private const string Row3 = """{"uid":"1003","sit":5,"dn":"p3","m":250000,"C":false,"a":"Avatar3","r":false,"As":{}""";
    private const string Row4 = """{"uid":"1004","sit":7,"dn":"p4","m":100000,"C":false,"a":"Avatar4","r":false,"As":{}""";

    // A nine-seat table at stake 1,000 whose seats reveal their cards: 1001, 1002 and 1003 dealt in, 1004 watching.
    private static readonly TableSnapshot Revealing = new(
        Stake: 1_000,
        TablePhase.Playing,
        Seats: 9,
        ResultMilliseconds: 5_000,
        [
            new TableSeat(1001, 0, "p1", 500_000, IsOwner: true, "Avatar1", IsReady: false, Dealt: true),
            new TableSeat(1002, 2, "p2", 300_000, IsOwner: false, "Avatar2", IsReady: false, Dealt: true),
            new TableSeat(1003, 5, "p3", 250_000, IsOwner: false, "Avatar3", IsReady: false, Dealt: true),
            new TableSeat(1004, 7, "p4", 100_000, IsOwner: false, "Avatar4", IsReady: false, Dealt: false),
        ],
        Wire: TableWireKind.GenerationB);

    // 1001: A♠ 2♣ 3♣ = 6; 1002: J♥ Q♥ K♥, Ba Tây and the bonus; 1003: 5♠ 6♠ 9♣ = 0. 1002 takes 2,000 less 40 of rake, and 3,000 of bonus.
    private static readonly CaoRuaResult Plain = new(
        [
            new CaoRuaResultRow(1001, [0, 5, 9], 6, -1_000, 499_000),
            new CaoRuaResultRow(1002, [43, 47, 51], 999, 4_960, 304_960),
            new CaoRuaResultRow(1003, [16, 20, 33], 0, -1_000, 249_000),
        ],
        []);

    // 1001 and 1002 tied at 6: both draw a card worth 0 (10♠, J♠), then 1001 an A♦ (1) and 1002 a 2♥ (2). 1002 takes 1,000 less 20.
    private static readonly CaoRuaResult Tied = new(
        [
            new CaoRuaResultRow(1001, [0, 5, 9], 6, -1_000, 499_000),
            new CaoRuaResultRow(1002, [1, 6, 10], 6, 980, 300_980),
            new CaoRuaResultRow(1003, [16, 20, 33], 0, -1_000, 249_000),
        ],
        [
            [new CaoRuaDraw(1001, 36), new CaoRuaDraw(1002, 40)],
            [new CaoRuaDraw(1001, 2), new CaoRuaDraw(1002, 7)],
        ]);

    private const string TiedJson =
        """[5,{"cmd":1502,"ps":[{"uid":"1001","cs":[0,5,9],"tp":6,"mX":-1000,"m":499000},"""
        + """{"uid":"1002","cs":[1,6,10],"tp":6,"mX":980,"m":300980},"""
        + """{"uid":"1003","cs":[16,20,33],"tp":0,"mX":-1000,"m":249000}],"acps":"""
        + """[[{"uid":"1001","cs":36},{"uid":"1002","cs":40}],[{"uid":"1001","cs":2},{"uid":"1002","cs":7}]]}]""";

    [Fact]
    public void The_countdown_to_a_deal_is_1503_of_seven_seconds()
    {
        Assert.Equal(
            """[5,{"cmd":1503,"T":7000}]""",
            FrameAssert.Json(TableFrames.Countdown(CaoRuaWire.Countdown, TimeSpan.FromMilliseconds(CaoRuaWire.CountdownMilliseconds))));
    }

    [Fact]
    public void The_deal_carries_the_receivers_three_cards_everybody_dealt_in_and_the_time_to_reveal_them()
    {
        Assert.Equal(
            """[5,{"cmd":1500,"cs":[43,47,51],"lpi":["1001","1002","1003"],"T":15000}]""",
            FrameAssert.Json(CaoRuaFrames.Deal([43, 47, 51], [1001, 1002, 1003])));

        // A page not dealt in is told who plays and draws no hand of its own (BCC:426).
        Assert.Equal(
            """[5,{"cmd":1500,"cs":[],"lpi":["1001","1002","1003"],"T":15000}]""",
            FrameAssert.Json(CaoRuaFrames.Deal([], [1001, 1002, 1003])));

        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Deal([43, 47], [1001, 1002]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Deal([43, 43, 51], [1001, 1002]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Deal([43, 47, 52], [1001, 1002]));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Deal([], [1001]));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Deal([], [1001, 1001]));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Deal([], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]));
        Assert.Equal(9, CaoRuaFrames.Deal([], [1, 2, 3, 4, 5, 6, 7, 8, 9])[1]!["lpi"]!.AsArray().Count);
    }

    [Fact]
    public void A_seat_revealing_its_cards_tells_the_table_the_new_ones_alone()
    {
        Assert.Equal("""[5,{"cmd":1504,"uid":"1002","cs":[7]}]""", FrameAssert.Json(CaoRuaFrames.Revealed(1002, [7])));
        Assert.Equal("""[5,{"cmd":1504,"uid":"1002","cs":[12,30]}]""", FrameAssert.Json(CaoRuaFrames.Revealed(1002, [12, 30])));
        Assert.Equal("""[5,{"cmd":1504,"uid":"1002","cs":[30,7,12]}]""", FrameAssert.Json(CaoRuaFrames.Revealed(1002, [30, 7, 12])));

        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Revealed(1002, []));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Revealed(1002, [1, 2, 3, 4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Revealed(1002, [7, 7]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Revealed(1002, [-1]));
    }

    [Fact]
    public void A_result_without_a_tie_has_its_extra_draws_as_an_empty_array()
    {
        // acps is read unchecked (BCC:751, :796): always there.
        Assert.Equal(
            """[5,{"cmd":1502,"ps":[{"uid":"1001","cs":[0,5,9],"tp":6,"mX":-1000,"m":499000},"""
            + """{"uid":"1002","cs":[43,47,51],"tp":999,"mX":4960,"m":304960},"""
            + """{"uid":"1003","cs":[16,20,33],"tp":0,"mX":-1000,"m":249000}],"acps":[]}]""",
            FrameAssert.Json(CaoRuaFrames.Finished(Plain)));
    }

    [Fact]
    public void A_tied_result_gives_each_round_of_extra_draws_one_card_a_seat_as_a_number()
    {
        // acps[k][i].cs is ONE code: the page hands it to setServerCode (BCC:504-537).
        Assert.Equal(TiedJson, FrameAssert.Json(CaoRuaFrames.Finished(Tied)));
        Assert.DoesNotContain("hb", FrameAssert.Keys(CaoRuaFrames.Finished(Tied)[1]));
    }

    [Fact]
    public void A_result_refuses_draws_that_do_not_follow_the_tie()
    {
        // A tie with no draw, a draw with no tie.
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Tied with { ExtraRounds = [] }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Plain with { ExtraRounds = [[new CaoRuaDraw(1001, 36), new CaoRuaDraw(1002, 40)]] }));

        // The first round is every seat tied at the best score, in deal order; a later round only seats still tied, two or more.
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Tied with { ExtraRounds = [[new CaoRuaDraw(1001, 36)]] }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Tied with { ExtraRounds = [[new CaoRuaDraw(1002, 40), new CaoRuaDraw(1001, 36)]] }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Tied with
        {
            ExtraRounds = [[new CaoRuaDraw(1001, 36), new CaoRuaDraw(1002, 40), new CaoRuaDraw(1003, 44)]],
        }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Tied with
        {
            ExtraRounds = [[new CaoRuaDraw(1001, 36), new CaoRuaDraw(1002, 40)], [new CaoRuaDraw(1002, 7), new CaoRuaDraw(1003, 2)]],
        }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Tied with
        {
            ExtraRounds = [[new CaoRuaDraw(1001, 36), new CaoRuaDraw(1001, 40)]],
        }));

        // Three seats tied at 6 (1003: A♦ 2♠ 3♠): the first round draws for all three, a later one for those still tied.
        var threeTied = Tied with { Rows = [Tied.Rows[0], Tied.Rows[1], Tied.Rows[2] with { Cards = [2, 4, 8], Points = 6 }] };
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(threeTied with
        {
            ExtraRounds = [[new CaoRuaDraw(1001, 36), new CaoRuaDraw(1002, 40)]],
        }));
        Assert.Equal(2, CaoRuaFrames.Finished(threeTied with
        {
            ExtraRounds = [[new CaoRuaDraw(1001, 36), new CaoRuaDraw(1002, 40), new CaoRuaDraw(1003, 44)], [new CaoRuaDraw(1001, 3), new CaoRuaDraw(1003, 7)]],
        })[1]!["acps"]!.AsArray().Count);

        // A card drawn is a card nobody holds.
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(Tied with { ExtraRounds = [[new CaoRuaDraw(1001, 16), new CaoRuaDraw(1002, 40)]] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(Tied with { ExtraRounds = [[new CaoRuaDraw(1001, 52), new CaoRuaDraw(1002, 40)]] }));
    }

    [Fact]
    public void A_result_refuses_rows_the_page_cannot_draw()
    {
        CaoRuaResult With(int index, CaoRuaResultRow row) => Plain with { Rows = [.. Plain.Rows.Select((r, i) => i == index ? row : r)] };

        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(With(0, Plain.Rows[0] with { Cards = [0, 5] })));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(With(0, Plain.Rows[0] with { Cards = [0, 5, 43] })));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(With(0, Plain.Rows[0] with { Points = 10 })));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(With(0, Plain.Rows[0] with { Points = -1 })));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(With(0, Plain.Rows[0] with { Balance = -1 })));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(With(1, Plain.Rows[1] with { Net = 9_007_199_254_740_992 })));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.Finished(With(1, Plain.Rows[1] with { Balance = 9_007_199_254_740_992 })));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(With(2, Plain.Rows[2] with { PlayerId = 1001 })));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Plain with { Rows = [Plain.Rows[1]] }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Finished(Plain with
        {
            Rows = [.. Enumerable.Range(0, 10).Select(i => new CaoRuaResultRow(2000 + i, [i * 3, (i * 3) + 1, (i * 3) + 2], 0, 0, 0))],
        }));

        // Nine seats, every number at the edge of the wire, fit.
        Assert.Equal(9, CaoRuaFrames.Finished(Plain with
        {
            Rows = [.. Enumerable.Range(0, 9).Select(i => new CaoRuaResultRow(2000 + i, [i * 3, (i * 3) + 1, (i * 3) + 2], i, i == 8 ? 9_007_199_254_740_991 : -9_007_199_254_740_991, 9_007_199_254_740_991))],
        })[1]!["ps"]!.AsArray().Count);
    }

    [Fact]
    public void A_snapshot_of_a_waiting_table_says_1_and_what_is_left_of_the_countdown()
    {
        var waiting = Revealing with
        {
            Phase = TablePhase.Waiting,
            CountdownMilliseconds = 6_500,
            Players = [.. Revealing.Players.Select(player => player with { Dealt = false })],
        };
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":1,"rmT":6500,"aid":1,"Mu":9,"hpwd":false,"tfeg":5000,"ps":["""
            + Row1 + ""","pi":false,"pS":0},""" + Row2 + ""","pi":false,"pS":0},"""
            + Row3 + ""","pi":false,"pS":0},""" + Row4 + ""","pi":false,"pS":0}]}]""",
            FrameAssert.Json(CaoRuaFrames.Snapshot(waiting)));
    }

    [Fact]
    public void A_snapshot_while_the_seats_reveal_their_cards_says_4_and_shows_no_card()
    {
        // A watching page reads 4 as VIEWING and draws three backs for each row of pS 2 (BCC:285-287, :1246-1267).
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":4,"rmT":0,"aid":1,"Mu":9,"hpwd":false,"tfeg":5000,"ps":["""
            + Row1 + ""","pi":true,"pS":2},""" + Row2 + ""","pi":true,"pS":2},"""
            + Row3 + ""","pi":true,"pS":2},""" + Row4 + ""","pi":false,"pS":0}]}]""",
            FrameAssert.Json(CaoRuaFrames.Snapshot(Revealing)));
    }

    [Fact]
    public void A_snapshot_while_a_result_shows_says_5_and_replays_it_without_the_extra_draws()
    {
        var showing = Revealing with
        {
            Phase = TablePhase.Waiting,
            Result = JsonNode.Parse(TiedJson)!.AsArray(),
            ResultLeftMilliseconds = 8_200,
        };
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":5,"rmT":8200,"aid":1,"Mu":9,"hpwd":false,"tfeg":5000,"ps":["""
            + Row1 + ""","pi":true,"pS":3},""" + Row2 + ""","pi":true,"pS":3},"""
            + Row3 + ""","pi":true,"pS":3},""" + Row4 + ""","pi":false,"pS":0}],"fi":"""
            + """{"cmd":1502,"ps":[{"uid":"1001","cs":[0,5,9],"tp":6,"mX":-1000,"m":499000},"""
            + """{"uid":"1002","cs":[1,6,10],"tp":6,"mX":980,"m":300980},"""
            + """{"uid":"1003","cs":[16,20,33],"tp":0,"mX":-1000,"m":249000}],"acps":[]}}]""",
            FrameAssert.Json(CaoRuaFrames.Snapshot(showing)));

        // The 1502 the table holds is not touched.
        Assert.Equal(2, showing.Result!.AsArray()[1]!["acps"]!.AsArray().Count);

        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Snapshot(showing with { Phase = TablePhase.Playing }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Snapshot(showing with { ResultLeftMilliseconds = -1 }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Snapshot(showing with { Result = JsonNode.Parse("""[5,{"cmd":1500,"ps":[{},{}]}]""")!.AsArray() }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Snapshot(showing with { Result = JsonNode.Parse("""[5,{"cmd":1502,"ps":[{}]}]""")!.AsArray() }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.Snapshot(Revealing with { Wire = TableWireKind.Sunwin }));
    }

    [Fact]
    public void A_seat_back_in_the_round_reads_its_own_three_cards_and_the_stacks_to_draw_on_its_row_alone()
    {
        var resume = new CaoRuaResume(1002, [12, 19, 41], 9_400);
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":4,"rmT":9400,"aid":1,"Mu":9,"hpwd":false,"tfeg":5000,"ps":["""
            + Row1 + ""","pi":true,"pS":2},""" + Row2 + ""","pi":true,"pS":2,"cs":[12,19,41],"rr":3},"""
            + Row3 + ""","pi":true,"pS":2},""" + Row4 + ""","pi":false,"pS":0}],"re":true}]""",
            FrameAssert.Json(CaoRuaFrames.ResumeSnapshot(Revealing, resume)));

        // Another seat's snapshot of the same moment carries its hand and no other.
        var other = CaoRuaFrames.ResumeSnapshot(Revealing, resume with { PlayerId = 1001, Hand = [1, 2, 3] });
        Assert.Equal(["1001"], other[1]!["ps"]!.AsArray().Where(row => row!.AsObject().ContainsKey("cs")).Select(row => (string)row!["uid"]!));
        Assert.Equal(["1001"], other[1]!["ps"]!.AsArray().Where(row => row!.AsObject().ContainsKey("rr")).Select(row => (string)row!["uid"]!));

        Assert.Equal(0L, CaoRuaFrames.ResumeSnapshot(Revealing, resume with { MillisecondsLeft = 0 })[1]!["rmT"]!.GetValue<long>());
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.ResumeSnapshot(Revealing, resume with { MillisecondsLeft = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.ResumeSnapshot(Revealing, resume with { MillisecondsLeft = 15_001 }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.ResumeSnapshot(Revealing, resume with { Hand = [12, 19] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaoRuaFrames.ResumeSnapshot(Revealing, resume with { Hand = [12, 12, 41] }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.ResumeSnapshot(Revealing, resume with { PlayerId = 1004 }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.ResumeSnapshot(Revealing, resume with { PlayerId = 9999 }));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.ResumeSnapshot(Revealing with { Phase = TablePhase.Waiting }, resume));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.ResumeSnapshot(Revealing with { Wire = TableWireKind.Sunwin }, resume));
        Assert.Throws<ArgumentException>(() => CaoRuaFrames.ResumeSnapshot(
            Revealing with { Players = [.. Revealing.Players.Select(player => player with { Dealt = player.PlayerId == 1002 })] }, resume));
    }
}
