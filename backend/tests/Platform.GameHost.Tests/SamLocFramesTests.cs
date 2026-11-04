using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sâm Lốc's golden frames (contract: docs/HOP-DONG-SAM-LOC.md §5, §3): 700, 702, 703, 701 and the resume snapshot,
/// character for character in JSON and byte for byte in MessagePack — the bytes written out from the MessagePack
/// specification, never produced by the encoder. Cards are codes 0 to 51 (<c>(face − 1) × 4 + suit</c>): 8 is 3♠, 3 A♥.
/// </summary>
public sealed class SamLocFramesTests
{
    private static readonly int[] Hand = [8, 13, 18, 23, 24, 29, 34, 39, 40, 45];

    /// <summary>A table of two in mid-round.</summary>
    private static readonly TableSnapshot Table = new(
        Stake: 1_000,
        TablePhase.Playing,
        Seats: 2,
        ResultMilliseconds: 5_000,
        [
            new TableSeat(1001, Seat: 0, "p1", 500_000, IsOwner: true, "/a/03.png", IsReady: false),
            new TableSeat(1002, Seat: 1, "p2", 300_000, IsOwner: false, "/a/07.png", IsReady: false),
        ]);

    /// <summary>
    /// A seat that only watches (the owner, 2026-11-02): the resume snapshot with every seat's backs and answers, the play on
    /// the table and the bar, and an EMPTY hand on the watcher's own row — a hand of nobody.
    /// </summary>
    [Fact]
    public void A_watchers_snapshot_is_the_resume_snapshot_with_no_hand_but_an_empty_one_in_the_watchers_own_row()
    {
        var table = Table with
        {
            Seats = 3,
            Players = [.. Table.Players, new TableSeat(1003, Seat: 2, "p3", 200_000, IsOwner: false, "/a/09.png", IsReady: false)],
        };
        SamLocSeatProgress[] seats =
        [
            new(1001, SamLocSeatStatus.Passed, CardsLeft: 6, Declined: false, Declared: true),
            new(1002, SamLocSeatStatus.ToAct, CardsLeft: 9, Declined: false, Declared: false),
            new(1003, SamLocSeatStatus.NotDealt, CardsLeft: 0, Declined: false, Declared: false),
        ];

        var frame = SamLocFrames.WatchSnapshot(table, new SamLocWatch(1003, OnTable: [20, 21], Declaring: false, MillisecondsLeft: 14_500, seats));

        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":4,"rmT":14500,"aid":1,"Mu":3,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"/a/03.png","r":false,"pS":2,"rmC":6,"ib":true},{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"/a/07.png","r":false,"pS":3,"rmC":9},{"uid":"1003","sit":2,"dn":"p3","m":200000,"C":false,"a":"/a/09.png","r":false,"pS":0,"rmC":0,"cs":[]}],"tfbs":10000,"re":1,"ldc":[20,21]}]""",
            frame.ToJsonString());

        // A watcher dealt in, one not at the table, a round with nobody to act once the play is open: never on the wire.
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.WatchSnapshot(table, new SamLocWatch(1002, [20, 21], false, 14_500, seats)));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.WatchSnapshot(table, new SamLocWatch(1009, [20, 21], false, 14_500, seats)));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.WatchSnapshot(table, new SamLocWatch(1003, [20, 21], false, 14_500, [seats[0], seats[1] with { Status = SamLocSeatStatus.InRound }, seats[2]])));
    }

    [Fact]
    public void A_deal_is_one_hand_of_ten_and_who_was_dealt_in_and_says_nobody_leads()
    {
        FrameAssert.Golden(
            """[5,{"cmd":700,"cs":[8,13,18,23,24,29,34,39,40,45],"lpi":["1001","1002"]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-02-BC-"  // "cmd":700
            + "A2-63-73-9A-08-0D-12-17-18-1D-22-27-28-2D-"  // "cs":[8,13,18,23,24,29,34,39,40,45]
            + "A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32",  // "lpi":["1001","1002"]
            SamLocFrames.Deal(new SamLocDeal(Hand, [1001, 1002])));
    }

    [Fact]
    public void A_deal_of_nine_cards_a_card_twice_or_six_players_never_reaches_the_wire()
    {
        // Fewer than ten: the client never starts the asking (SamFullScreenGameView.ts:1310).
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Deal(new SamLocDeal(Hand[..9], [1001, 1002])));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Deal(new SamLocDeal([.. Hand[..9], 8], [1001, 1002])));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Deal(new SamLocDeal(Hand, [1001])));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Deal(new SamLocDeal(Hand, [1001, 1002, 1003, 1004, 1005, 1006])));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Deal(new SamLocDeal(Hand, [1001, 1001])));
    }

    [Fact]
    public void A_seat_that_declines_is_told_by_its_uid()
    {
        FrameAssert.Golden(
            """[5,{"cmd":702,"uid":"1002"}]""",
            "92-05-82-"
            + "A3-63-6D-64-CD-02-BE-"  // "cmd":702
            + "A3-75-69-64-A4-31-30-30-32",  // "uid":"1002"
            SamLocFrames.Declined(1002));
    }

    [Fact]
    public void The_play_opens_without_fP_and_ib_is_there_only_for_a_declarer()
    {
        FrameAssert.Golden(
            """[5,{"cmd":703,"tP":{"uid":"1002"}}]""",
            "92-05-82-"
            + "A3-63-6D-64-CD-02-BF-"  // "cmd":703
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32",  // "tP":{"uid":"1002"}
            SamLocFrames.Opened(1002, declared: false));
        FrameAssert.Golden(
            """[5,{"cmd":703,"tP":{"uid":"1001","ib":true}}]""",
            "92-05-82-"
            + "A3-63-6D-64-CD-02-BF-"  // "cmd":703
            + "A2-74-50-82-A3-75-69-64-A4-31-30-30-31-A2-69-62-C3",  // "tP":{"uid":"1001","ib":true}
            SamLocFrames.Opened(1001, declared: true));
    }

    [Fact]
    public void A_play_names_its_cards_a_chop_its_amount_and_a_pass_has_no_cards_at_all()
    {
        FrameAssert.Golden(
            """[5,{"cmd":703,"fP":{"uid":"1001","pS":1,"dCs":[20,21]},"tP":{"uid":"1002"}}]""",
            "92-05-83-"
            + "A3-63-6D-64-CD-02-BF-"  // "cmd":703
            + "A2-66-50-83-A3-75-69-64-A4-31-30-30-31-A2-70-53-01-A3-64-43-73-92-14-15-"  // "fP":{"uid":"1001","pS":1,"dCs":[20,21]}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32",  // "tP":{"uid":"1002"}
            SamLocFrames.Played(1001, [20, 21], nextPlayerId: 1002));
        FrameAssert.Golden(
            """[5,{"cmd":703,"fP":{"uid":"1003","pS":1,"dCs":[36,37,38,39],"mX":10000},"tP":{"uid":"1001"}}]""",
            "92-05-83-"
            + "A3-63-6D-64-CD-02-BF-"  // "cmd":703
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-33-A2-70-53-01-A3-64-43-73-94-24-25-26-27-A2-6D-58-CD-27-10-"  // "fP":{…,"mX":10000}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-31",  // "tP":{"uid":"1001"}
            SamLocFrames.Played(1003, [36, 37, 38, 39], nextPlayerId: 1001, chopAmount: 10_000));
        FrameAssert.Golden(
            """[5,{"cmd":703,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1003"}}]""",
            "92-05-83-"
            + "A3-63-6D-64-CD-02-BF-"  // "cmd":703
            + "A2-66-50-82-A3-75-69-64-A4-31-30-30-32-A2-70-53-02-"  // "fP":{"uid":"1002","pS":2}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-33",  // "tP":{"uid":"1003"}
            SamLocFrames.Passed(1002, 1003));

        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Played(1001, [], 1002));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Played(1001, [20], 1002, chopAmount: 0));
    }

    [Fact]
    public void A_played_round_ends_with_the_seat_whose_play_ended_it_as_fP_and_a_row_for_every_other_seat()
    {
        // The blocker of a declaration: it played the ace of hearts and still holds cards; the declarer was caught.
        FrameAssert.Golden(
            """[5,{"cmd":701,"fP":{"uid":"1002","dCs":[3],"m":1019600,"mX":19600,"lt":6,"cs":[8,13]},"ps":[{"uid":"1001","m":980000,"mX":-20000,"cs":[9,14],"lt":1}]}]""",
            "92-05-83-"
            + "A3-63-6D-64-CD-02-BD-"  // "cmd":701
            + "A2-66-50-86-A3-75-69-64-A4-31-30-30-32-A3-64-43-73-91-03-A1-6D-CE-00-0F-8E-D0-A2-6D-58-CD-4C-90-A2-6C-74-06-A2-63-73-92-08-0D-"  // "fP":{…}
            + "A2-70-73-91-85-A3-75-69-64-A4-31-30-30-31-A1-6D-CE-00-0E-F4-20-A2-6D-58-D1-B1-E0-A2-63-73-92-09-0E-A2-6C-74-01",  // "ps":[{…}]
            SamLocFrames.Finished(new SamLocFinisher(1002, [3], [8, 13], 1_019_600, 19_600, Mark: 6), [new SamLocSeatResult(1001, 980_000, -20_000, [9, 14], Mark: 1)]));
    }

    [Fact]
    public void A_seat_that_went_out_has_no_cs_and_a_701_is_refused_for_a_mark_or_a_seat_that_is_no_seat()
    {
        var frame = SamLocFrames.Finished(new SamLocFinisher(1002, [3], [], 1_019_600, 19_600, Mark: 0), [new SamLocSeatResult(1001, 980_000, -20_000, [9, 14], Mark: 4)]);
        Assert.DoesNotContain("fP.cs", FrameAssert.Keys(frame[1]));

        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Finished(new SamLocFinisher(1002, [], [], 0, 0, 0), [new SamLocSeatResult(1001, 0, 0, [9], 0)]));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Finished(new SamLocFinisher(1002, [3], [], 0, 0, 7), [new SamLocSeatResult(1001, 0, 0, [9], 0)]));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Finished(new SamLocFinisher(1002, [3], [], 0, 0, 0), [new SamLocSeatResult(1001, 0, 0, [9], -1)]));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Finished(new SamLocFinisher(1002, [3], [], 0, 0, 0), [new SamLocSeatResult(1002, 0, 0, [9], 0)]));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Finished(new SamLocFinisher(1002, [3], [], 0, 0, 0), [new SamLocSeatResult(1001, 0, 0, [], 0)]));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.Finished(new SamLocFinisher(1002, [3], [], 0, 0, 0), []));
    }

    [Fact]
    public void A_win_at_the_deal_has_no_fP_and_every_seat_with_its_ten_cards_the_winner_with_wcr()
    {
        FrameAssert.Golden(
            """[5,{"cmd":701,"ps":[{"uid":"1001","m":980000,"mX":-20000,"cs":[8,13,18,23,24,29,34,39,40,45]},{"uid":"1002","m":1019600,"mX":19600,"cs":[9,14,19,20,25,30,35,36,41,46],"wcr":2}]}]""",
            "92-05-82-"
            + "A3-63-6D-64-CD-02-BD-"  // "cmd":701
            + "A2-70-73-92-"  // "ps": array of 2
            + "84-A3-75-69-64-A4-31-30-30-31-A1-6D-CE-00-0E-F4-20-A2-6D-58-D1-B1-E0-A2-63-73-9A-08-0D-12-17-18-1D-22-27-28-2D-"
            + "85-A3-75-69-64-A4-31-30-30-32-A1-6D-CE-00-0F-8E-D0-A2-6D-58-CD-4C-90-A2-63-73-9A-09-0E-13-14-19-1E-23-24-29-2E-A3-77-63-72-02",
            SamLocFrames.InstantWin(
            [
                new SamLocInstantWinRow(1001, 980_000, -20_000, Hand, InstantWinCode: null),
                new SamLocInstantWinRow(1002, 1_019_600, 19_600, [9, 14, 19, 20, 25, 30, 35, 36, 41, 46], InstantWinCode: 2),
            ]));

        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.InstantWin([new(1001, 0, 0, Hand, 2), new(1002, 0, 0, [9, 14, 19, 20, 25, 30, 35, 36, 41, 46], 2)]));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.InstantWin([new(1001, 0, 0, Hand, null), new(1002, 0, 0, [9, 14, 19, 20, 25, 30, 35, 36, 41, 46], 7)]));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.InstantWin([new(1001, 0, 0, Hand[..9], null), new(1002, 0, 0, [9, 14, 19, 20, 25, 30, 35, 36, 41, 46], 2)]));
    }

    [Fact]
    public void A_seat_that_comes_back_while_the_seats_are_asked_gets_gS_3_the_bar_left_and_icbs_on_a_row_that_declined()
    {
        var frame = SamLocFrames.ResumeSnapshot(Table, new SamLocResume(
            1002, Hand: [8, 13, 18], OnTable: [], Declaring: true, MillisecondsLeft: 12_000,
            [new(1001, SamLocSeatStatus.InRound, 10, Declined: true, Declared: false), new(1002, SamLocSeatStatus.InRound, 10, Declined: false, Declared: false)]));

        FrameAssert.Golden(
            """[5,{"cmd":202,"b":1000,"gS":3,"rmT":10000,"aid":1,"Mu":2,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"/a/03.png","r":false,"pS":1,"rmC":10,"icbs":true},{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"/a/07.png","r":false,"pS":1,"rmC":10,"cs":[8,13,18]}],"tfbs":10000,"re":1,"ldc":[]}]""",
            "92-05-8C-"
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-03-E8-"  // "b":1000
            + "A2-67-53-03-"  // "gS":3
            + "A3-72-6D-54-CD-27-10-"  // "rmT":10000 — the bar's length at the most
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-02-"  // "Mu":2
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-92-"  // "ps": array of 2
            + "8A-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A2-70-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-A2-70-53-01-A3-72-6D-43-0A-A4-69-63-62-73-C3-"
            + "8A-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A2-70-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-A2-70-53-01-A3-72-6D-43-0A-A2-63-73-93-08-0D-12-"
            + "A4-74-66-62-73-CD-27-10-"  // "tfbs":10000
            + "A2-72-65-01-"  // "re":1
            + "A3-6C-64-63-90",  // "ldc":[]
            frame);
    }

    [Fact]
    public void A_seat_that_comes_back_while_the_seats_play_gets_gS_4_the_turn_left_and_ib_on_the_declarers_row()
    {
        var frame = SamLocFrames.ResumeSnapshot(Table, new SamLocResume(
            1001, Hand: [9, 14], OnTable: [20, 21], Declaring: false, MillisecondsLeft: 24_100,
            [new(1001, SamLocSeatStatus.ToAct, 2, Declined: false, Declared: false), new(1002, SamLocSeatStatus.InRound, 8, Declined: false, Declared: true)]));

        FrameAssert.Golden(
            """[5,{"cmd":202,"b":1000,"gS":4,"rmT":20000,"aid":1,"Mu":2,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"/a/03.png","r":false,"pS":3,"rmC":2,"cs":[9,14]},{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"/a/07.png","r":false,"pS":1,"rmC":8,"ib":true}],"tfbs":10000,"re":1,"ldc":[20,21]}]""",
            "92-05-8C-"
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-03-E8-"  // "b":1000
            + "A2-67-53-04-"  // "gS":4
            + "A3-72-6D-54-CD-4E-20-"  // "rmT":20000 — the turn bar's length at the most
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-02-"  // "Mu":2
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-92-"  // "ps": array of 2
            + "8A-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A2-70-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-A2-70-53-03-A3-72-6D-43-02-A2-63-73-92-09-0E-"
            + "8A-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A2-70-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-A2-70-53-01-A3-72-6D-43-08-A2-69-62-C3-"
            + "A4-74-66-62-73-CD-27-10-"  // "tfbs":10000
            + "A2-72-65-01-"  // "re":1
            + "A3-6C-64-63-92-14-15",  // "ldc":[20,21]
            frame);
    }

    [Fact]
    public void A_resume_snapshot_has_cards_in_the_row_of_the_player_it_is_for_and_in_no_other()
    {
        SamLocSeatProgress[] seats = [new(1001, SamLocSeatStatus.InRound, 10, false, false), new(1002, SamLocSeatStatus.InRound, 10, false, false)];
        foreach (var player in Table.Players)
        {
            var frame = SamLocFrames.ResumeSnapshot(Table, new SamLocResume(player.PlayerId, Hand, [], Declaring: true, 5_000, seats));
            var rows = frame[1]!["ps"]!.AsArray();
            Assert.Equal(
                [player.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                rows.Where(row => row!.AsObject().ContainsKey("cs")).Select(row => (string?)row!["uid"]));
        }
    }

    [Fact]
    public void A_resume_snapshot_is_refused_for_what_a_round_never_is()
    {
        SamLocResume For(bool declaring, IReadOnlyList<int>? onTable = null, params SamLocSeatProgress[] seats) =>
            new(1002, Hand, onTable ?? [], declaring, 5_000, seats.Length > 0 ? seats : [new(1001, SamLocSeatStatus.InRound, 10, false, false), new(1002, SamLocSeatStatus.InRound, 10, false, false)]);

        // re: 1 on a waiting table leaves the client "playing" with no 701 to come.
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table with { Phase = TablePhase.Waiting }, For(true)));
        // Nothing lies on the table while the seats are asked; nobody acts or has passed then.
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(true, [20])));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(true, null, new(1001, SamLocSeatStatus.ToAct, 10, false, false), new(1002, SamLocSeatStatus.InRound, 10, false, false))));
        // icbs only while asked; ib only in play; one declarer at most.
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(false, null, new(1001, SamLocSeatStatus.InRound, 10, true, false), new(1002, SamLocSeatStatus.ToAct, 10, false, false))));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(true, null, new(1001, SamLocSeatStatus.InRound, 10, false, true), new(1002, SamLocSeatStatus.InRound, 10, false, false))));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(false, null, new(1001, SamLocSeatStatus.InRound, 10, false, true), new(1002, SamLocSeatStatus.ToAct, 10, false, true))));
        // A seat left out, or a player not at the table.
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(true, null, new SamLocSeatProgress(1001, SamLocSeatStatus.InRound, 10, false, false))));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(true) with { PlayerId = 1009 }));
        Assert.ThrowsAny<ArgumentException>(() => SamLocFrames.ResumeSnapshot(Table, For(true) with { MillisecondsLeft = -1 }));
    }
}
