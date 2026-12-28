using System.Text.Json.Nodes;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Catte's frames (docs/cong/go88/HOP-DONG-CATTE.md §5-§8), character for character in JSON — the only codec of its generation-B client.
/// The goldens are written out from the contract, never produced by the builder under test.
/// </summary>
public sealed class CatteFramesTests
{
    // A six-seat table in mid-round: 1001, 1002 and 1003 dealt in, 1004 watching.
    private static readonly TableSnapshot Playing = new(
        Stake: 2_000,
        TablePhase.Playing,
        Seats: 6,
        ResultMilliseconds: 5_000,
        [
            new TableSeat(1001, 0, "p1", 500_000, IsOwner: true, "Avatar1", IsReady: false, Dealt: true),
            new TableSeat(1002, 1, "p2", 300_000, IsOwner: false, "Avatar2", IsReady: false, Dealt: true),
            new TableSeat(1003, 3, "p3", 250_000, IsOwner: false, "Avatar3", IsReady: false, Dealt: true),
            new TableSeat(1004, 4, "p4", 100_000, IsOwner: false, "Avatar4", IsReady: false, Dealt: false),
        ],
        Wire: TableWireKind.GenerationB);

    // Round 3: 1001 and 1002 played, 1003 to play; 1002 laid two cards face down and holds three.
    private static readonly CatteResume Resume = new(
        PlayerId: 1002,
        Hand: [12, 19, 41],
        TurnPlayerId: 1003,
        TurnMillisecondsLeft: 14_500,
        [
            new CatteSeatProgress(1001, Dealt: true, [0, -1, 44]),
            new CatteSeatProgress(1002, Dealt: true, [-1, 30, -1]),
            new CatteSeatProgress(1003, Dealt: true, [-1, -1]),
            new CatteSeatProgress(1004, Dealt: false, []),
        ]);

    [Fact]
    public void The_deal_carries_the_receivers_six_cards_and_everybody_dealt_in()
    {
        Assert.Equal(
            """[5,{"cmd":1800,"cs":[0,9,14,22,37,51],"lpi":["1001","1002","1003"]}]""",
            FrameAssert.Json(CatteFrames.Deal([0, 9, 14, 22, 37, 51], [1001, 1002, 1003])));

        // A page not dealt in is told who plays and draws no hand (CC:136-142).
        Assert.Equal(
            """[5,{"cmd":1800,"cs":[],"lpi":["1001","1002","1003"]}]""",
            FrameAssert.Json(CatteFrames.Deal([], [1001, 1002, 1003])));

        Assert.Throws<ArgumentException>(() => CatteFrames.Deal([0, 9, 14, 22, 37], [1001, 1002]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.Deal([0, 0, 14, 22, 37, 51], [1001, 1002]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.Deal([0, 9, 14, 22, 37, 52], [1001, 1002]));
        Assert.Throws<ArgumentException>(() => CatteFrames.Deal([], [1001]));
        Assert.Throws<ArgumentException>(() => CatteFrames.Deal([], [1001, 1001]));
        Assert.Throws<ArgumentException>(() => CatteFrames.Deal([], [1, 2, 3, 4, 5, 6, 7]));
    }

    [Fact]
    public void The_first_turn_names_the_seat_that_leads_in_round_0()
    {
        Assert.Equal("""[5,{"cmd":1802,"tP":{"uid":"1001","r":0}}]""", FrameAssert.Json(CatteFrames.FirstTurn(1001)));
    }

    [Fact]
    public void A_card_names_its_round_from_1_and_the_next_seats_round_from_0()
    {
        // In a round: fP.r 2, tP.r 1 — the page waits half a second (CC:184-188).
        Assert.Equal(
            """[5,{"cmd":1802,"fP":{"uid":"1001","r":2,"c":37},"tP":{"uid":"1002","r":1}}]""",
            FrameAssert.Json(CatteFrames.Turn(new CattePlay(1001, 2, 37, 1002, 2, []))));

        // The last card of round 3: the winner leads round 4, tP.r 3 = fP.r — the page clears the round and waits 2 s.
        Assert.Equal(
            """[5,{"cmd":1802,"fP":{"uid":"1001","r":3,"c":50},"tP":{"uid":"1003","r":3}}]""",
            FrameAssert.Json(CatteFrames.Turn(new CattePlay(1001, 3, 50, 1003, 4, []))));

        // The last card of round 5: nobody plays round 6; 1801 follows.
        Assert.Equal("""[5,{"cmd":1802,"fP":{"uid":"1001","r":5,"c":8}}]""", FrameAssert.Json(CatteFrames.Turn(new CattePlay(1001, 5, 8, null, null, []))));
    }

    [Fact]
    public void A_card_face_down_is_minus_1_to_the_table_and_its_code_to_its_seat_alone()
    {
        var play = new CattePlay(1002, 2, Card: null, 1003, 2, []);
        Assert.Equal(
            """[5,{"cmd":1802,"fP":{"uid":"1002","r":2,"c":-1},"tP":{"uid":"1003","r":1}}]""",
            FrameAssert.Json(CatteFrames.Turn(play)));
        Assert.Equal(
            """[5,{"cmd":1802,"fP":{"uid":"1002","r":2,"c":-1,"iGC":41},"tP":{"uid":"1003","r":1}}]""",
            FrameAssert.Json(CatteFrames.TurnToFolder(play, 41)));
        Assert.DoesNotContain("fP.iGC", FrameAssert.Keys(CatteFrames.Turn(play)));

        // iGC is only ever the card of a seat that laid it face down.
        Assert.Throws<ArgumentException>(() => CatteFrames.TurnToFolder(play with { Card = 41 }, 41));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.TurnToFolder(play, 52));
    }

    [Fact]
    public void The_card_that_ends_round_4_names_the_seats_shut_out()
    {
        Assert.Equal(
            """[5,{"cmd":1802,"fP":{"uid":"1001","r":4,"c":-1},"tP":{"uid":"1003","r":4},"iDTA":["1002"]}]""",
            FrameAssert.Json(CatteFrames.Turn(new CattePlay(1001, 4, null, 1003, 5, [1002]))));

        // One seat left: no turn, the result follows.
        Assert.Equal(
            """[5,{"cmd":1802,"fP":{"uid":"1002","r":4,"c":-1},"iDTA":["1002","1003"]}]""",
            FrameAssert.Json(CatteFrames.Turn(new CattePlay(1002, 4, null, null, null, [1002, 1003]))));
    }

    [Fact]
    public void A_card_the_rules_do_not_make_is_no_frame()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.Turn(new CattePlay(1001, 0, 3, 1002, 1, [])));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.Turn(new CattePlay(1001, 6, 3, null, null, [])));
        Assert.Throws<ArgumentException>(() => CatteFrames.Turn(new CattePlay(1001, 1, 3, 1002, 3, [])));
        Assert.Throws<ArgumentException>(() => CatteFrames.Turn(new CattePlay(1001, 2, 3, 1002, 1, [])));
        Assert.Throws<ArgumentException>(() => CatteFrames.Turn(new CattePlay(1001, 5, 3, 1002, 6, [])));
        Assert.Throws<ArgumentException>(() => CatteFrames.Turn(new CattePlay(1001, 1, 3, 1002, null, [])));
        Assert.Throws<ArgumentException>(() => CatteFrames.Turn(new CattePlay(1001, 3, 3, 1002, 4, [1003])));
        Assert.Throws<ArgumentException>(() => CatteFrames.Turn(new CattePlay(1001, 4, 3, 1002, 4, [1003])));
        Assert.Throws<ArgumentException>(() => CatteFrames.Turn(new CattePlay(1001, 5, null, 1002, 5, [])));
    }

    [Fact]
    public void A_showdown_names_the_seat_that_showed_first_once_and_every_other_seat_in_the_rows()
    {
        var leader = new CatteResultRow(1003, Net: -4_000, Balance: 246_000, LastCard: 21, ShutOut: false);
        CatteResultRow[] others =
        [
            new(1001, Net: 11_760, Balance: 511_760, LastCard: 25, ShutOut: false),
            new(1002, Net: -8_000, Balance: 292_000, LastCard: null, ShutOut: true),
        ];
        Assert.Equal(
            """[5,{"cmd":1801,"fP":{"uid":"1003","c":21,"mX":-4000,"m":246000},"ps":[{"uid":"1001","c":25,"mX":11760,"m":511760},{"uid":"1002","lt":2,"mX":-8000,"m":292000}]}]""",
            FrameAssert.Json(CatteFrames.Showdown(leader, others)));

        // The leader in the rows too would be paid twice; a seat of round 6 without its card, or one shut out with a card, is no row.
        Assert.Throws<ArgumentException>(() => CatteFrames.Showdown(leader, [.. others, leader]));
        Assert.Throws<ArgumentException>(() => CatteFrames.Showdown(leader, [others[0] with { LastCard = null }, others[1]]));
        Assert.Throws<ArgumentException>(() => CatteFrames.Showdown(leader, [others[0], others[1] with { LastCard = 3 }]));
        Assert.Throws<ArgumentException>(() => CatteFrames.Showdown(leader with { LastCard = null }, others));
        Assert.Throws<ArgumentException>(() => CatteFrames.Showdown(leader, [others[1]]));
    }

    [Fact]
    public void An_early_end_names_the_winner_without_a_card_and_every_seat_shut_out()
    {
        Assert.Equal(
            """[5,{"cmd":1801,"fP":{"uid":"1001","mX":7840,"m":507840},"ps":[{"uid":"1002","lt":2,"mX":-8000,"m":292000}]}]""",
            FrameAssert.Json(CatteFrames.LastStanding(new CatteResultRow(1001, 7_840, 507_840, null, false), [new CatteResultRow(1002, -8_000, 292_000, null, true)])));

        Assert.Throws<ArgumentException>(() => CatteFrames.LastStanding(new CatteResultRow(1001, 7_840, 507_840, 3, false), [new CatteResultRow(1002, -8_000, 292_000, null, true)]));
        Assert.Throws<ArgumentException>(() => CatteFrames.LastStanding(new CatteResultRow(1001, 7_840, 507_840, null, false), [new CatteResultRow(1002, -8_000, 292_000, 4, false)]));
    }

    [Fact]
    public void An_instant_win_shows_every_hand_with_no_fp_the_winners_kind_and_lt_1_for_the_others()
    {
        Assert.Equal(
            """[5,{"cmd":1801,"ps":[{"uid":"1001","cs":[3,7,11,15,19,23],"wcr":2,"mX":11760,"m":511760},{"uid":"1002","cs":[0,5,10,13,18,31],"lt":1,"mX":-12000,"m":288000}]}]""",
            FrameAssert.Json(CatteFrames.InstantWin(
            [
                new CatteInstantRow(1001, [3, 7, 11, 15, 19, 23], Kind: 2, 11_760, 511_760),
                new CatteInstantRow(1002, [0, 5, 10, 13, 18, 31], Kind: null, -12_000, 288_000),
            ])));

        Assert.Throws<ArgumentException>(() => CatteFrames.InstantWin([new CatteInstantRow(1001, [3, 7, 11, 15, 19, 23], 4, 11_760, 0), new CatteInstantRow(1002, [0, 5, 10, 13, 18, 31], null, -12_000, 0)]));
        Assert.Throws<ArgumentException>(() => CatteFrames.InstantWin([new CatteInstantRow(1001, [3, 7, 11, 15, 19, 23], 1, 11_760, 0), new CatteInstantRow(1002, [0, 5, 10, 13, 18, 31], 2, -12_000, 0)]));
        Assert.Throws<ArgumentException>(() => CatteFrames.InstantWin([new CatteInstantRow(1001, [3, 7, 11, 15, 19, 23], 1, 11_760, 0), new CatteInstantRow(1002, [0, 5, 10, 13, 18], null, -12_000, 0)]));
    }

    [Fact]
    public void A_result_pays_one_winner_above_zero_and_every_number_fits_the_wire()
    {
        var winner = new CatteResultRow(1001, 7_840, 507_840, null, false);
        var loser = new CatteResultRow(1002, -8_000, 292_000, null, true);
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.LastStanding(winner, [loser with { Net = 8_000 }]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.LastStanding(winner, [loser with { Net = 0 }]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.LastStanding(winner with { Net = -1 }, [loser]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.LastStanding(winner, [loser with { Balance = -1 }]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.LastStanding(winner with { Balance = 9_007_199_254_740_992 }, [loser]));
        Assert.Throws<ArgumentException>(() => CatteFrames.LastStanding(winner, [loser with { PlayerId = 1001 }]));
    }

    [Fact]
    public void Every_snapshot_says_how_long_a_showdown_result_shows()
    {
        var waiting = Playing with { Phase = TablePhase.Waiting };
        Assert.Equal(
            """[5,{"cmd":202,"b":2000,"gS":1,"rmT":0,"aid":1,"Mu":6,"hpwd":false,"tfeg":5000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"Avatar1","r":false,"As":{},"pi":true},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"Avatar2","r":false,"As":{},"pi":true},"""
            + """{"uid":"1003","sit":3,"dn":"p3","m":250000,"C":false,"a":"Avatar3","r":false,"As":{},"pi":true},"""
            + """{"uid":"1004","sit":4,"dn":"p4","m":100000,"C":false,"a":"Avatar4","r":false,"As":{},"pi":false}],"tfegTb":9000}]""",
            FrameAssert.Json(CatteFrames.Snapshot(waiting)));
        Assert.Equal(4L, CatteFrames.Snapshot(Playing)[1]!["gS"]!.GetValue<long>());
        Assert.False(((JsonObject)CatteFrames.Snapshot(Playing)[1]!).ContainsKey("re"));
    }

    [Fact]
    public void A_seat_back_in_the_round_reads_every_card_played_as_its_page_showed_it_and_its_own_hand_alone()
    {
        Assert.Equal(
            """[5,{"cmd":202,"b":2000,"gS":4,"rmT":11500,"aid":1,"Mu":6,"hpwd":false,"tfeg":5000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"Avatar1","r":false,"As":{},"pi":true,"dCs":[0,-1,44]},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"Avatar2","r":false,"As":{},"pi":true,"dCs":[-1,30,-1],"cs":[12,19,41]},"""
            + """{"uid":"1003","sit":3,"dn":"p3","m":250000,"C":false,"a":"Avatar3","r":false,"As":{},"pi":true,"dCs":[-1,-1],"iTn":true},"""
            + """{"uid":"1004","sit":4,"dn":"p4","m":100000,"C":false,"a":"Avatar4","r":false,"As":{},"pi":false}],"tfegTb":9000,"re":true}]""",
            FrameAssert.Json(CatteFrames.ResumeSnapshot(Playing, Resume)));

        // Another seat's snapshot of the same moment carries its hand and no other.
        var other = CatteFrames.ResumeSnapshot(Playing, Resume with { PlayerId = 1001, Hand = [1, 2, 3] });
        Assert.Equal(["1001"], other[1]!["ps"]!.AsArray().Where(row => row!.AsObject().ContainsKey("cs")).Select(row => (string)row!["uid"]!));
    }

    [Fact]
    public void The_turns_time_left_on_a_resume_is_the_servers_less_the_margin_and_never_below_zero()
    {
        Assert.Equal(0L, CatteFrames.ResumeSnapshot(Playing, Resume with { TurnMillisecondsLeft = 2_000 })[1]!["rmT"]!.GetValue<long>());
        Assert.Equal(20_000L, CatteFrames.ResumeSnapshot(Playing, Resume with { TurnMillisecondsLeft = 23_000 })[1]!["rmT"]!.GetValue<long>());
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.ResumeSnapshot(Playing, Resume with { TurnMillisecondsLeft = -1 }));
    }

    [Fact]
    public void A_resume_that_does_not_add_up_is_no_frame()
    {
        Assert.Throws<ArgumentException>(() => CatteFrames.ResumeSnapshot(Playing with { Phase = TablePhase.Waiting }, Resume));
        Assert.Throws<ArgumentException>(() => CatteFrames.ResumeSnapshot(Playing with { Wire = TableWireKind.Sunwin }, Resume));
        Assert.Throws<ArgumentException>(() => CatteFrames.ResumeSnapshot(Playing, Resume with { Hand = [12, 19] }));
        Assert.Throws<ArgumentException>(() => CatteFrames.ResumeSnapshot(Playing, Resume with { PlayerId = 1004, Hand = [] }));
        Assert.Throws<ArgumentException>(() => CatteFrames.ResumeSnapshot(Playing, Resume with { TurnPlayerId = 1004 }));
        Assert.Throws<ArgumentException>(() => CatteFrames.ResumeSnapshot(Playing, Resume with { Seats = Resume.Seats.Take(3).ToList() }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CatteFrames.ResumeSnapshot(Playing, Resume with { Seats = [.. Resume.Seats.Take(3), new CatteSeatProgress(1004, true, [-2])] }));
    }
}
