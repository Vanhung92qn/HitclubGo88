using System.Text.Json.Nodes;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tiến Lên Miền Nam's golden frames (docs/THIET-KE-P6.md V3; contract: docs/HOP-DONG-TIEN-LEN.md): 250, 251, 252 and the
/// resume snapshot, character for character in JSON and byte for byte in MessagePack. Cards are codes 0 to 51
/// (<c>(face − 1) × 4 + suit</c>): 8 is 3♠, 4 to 7 the four twos, 43 J♥.
/// </summary>
public sealed class TienLenFramesTests
{
    private static readonly int[] Hand = [8, 13, 18, 23, 24, 29, 34, 39, 40, 45, 50, 3, 4];

    /// <summary>A four-seat table in mid-round: three seats dealt in, the fourth watching.</summary>
    private static readonly TableSnapshot Table = new(
        Stake: 2_000,
        TablePhase.Playing,
        Seats: 4,
        ResultMilliseconds: 5_000,
        [
            new TableSeat(1001, Seat: 0, "player01", 500_000, IsOwner: true, "/a/03.png", IsReady: false),
            new TableSeat(1002, Seat: 1, "player02", 300_000, IsOwner: false, "/a/07.png", IsReady: false),
            new TableSeat(1003, Seat: 2, "player03", 250_000, IsOwner: false, "/a/09.png", IsReady: false),
            new TableSeat(1004, Seat: 3, "player04", 120_000, IsOwner: false, "/a/03.png", IsReady: false),
        ]);

    private static readonly TienLenSeatProgress[] Progress =
    [
        new(1001, TienLenSeatStatus.Passed, CardsLeft: 11),
        new(1002, TienLenSeatStatus.ToAct, CardsLeft: 4),
        new(1003, TienLenSeatStatus.InRound, CardsLeft: 9),
        new(1004, TienLenSeatStatus.NotDealt, CardsLeft: 0),
    ];

    [Fact]
    public void A_deal_is_one_hand_of_thirteen_who_plays_first_and_who_was_dealt_in()
    {
        FrameAssert.Golden(
            """[5,{"cmd":250,"cs":[8,13,18,23,24,29,34,39,40,45,50,3,4],"tP":{"uid":"1002"},"lpi":["1001","1002"]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "84-"  // map of 4
            + "A3-63-6D-64-CC-FA-"  // "cmd":250
            + "A2-63-73-9D-08-0D-12-17-18-1D-22-27-28-2D-32-03-04-"  // "cs":[8,13,18,23,24,29,34,39,40,45,50,3,4]
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32-"  // "tP":{"uid":"1002"}
            + "A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32",  // "lpi":["1001","1002"]
            TienLenFrames.Deal(new TienLenDeal(Hand, FirstPlayerId: 1002, DealtPlayerIds: [1001, 1002])));
    }

    [Fact]
    public void A_deal_of_twelve_cards_never_reaches_the_wire_nor_one_whose_first_player_was_not_dealt_in()
    {
        // Fewer than 13: the client's first turn never starts (TienLenFullScreenGameView.ts:1205-1207).
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Deal(new TienLenDeal(Hand[..12], 1002, [1001, 1002])));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Deal(new TienLenDeal(Hand, 1003, [1001, 1002])));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Deal(new TienLenDeal(Hand, 1001, [1001])));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    [InlineData(8)]
    public void A_code_that_is_no_card_or_a_card_given_twice_never_reaches_the_wire(int code) =>
        // 8 is in the hand already.
        Assert.Throws<ArgumentOutOfRangeException>(() => TienLenFrames.Deal(new TienLenDeal([.. Hand[..12], code], 1002, [1001, 1002])));

    [Fact]
    public void A_play_names_its_cards_and_a_pass_has_no_cards_at_all()
    {
        FrameAssert.Golden(
            """[5,{"cmd":251,"fP":{"uid":"1001","pS":1,"dCs":[20,21]},"tP":{"uid":"1002"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-FB-"  // "cmd":251
            + "A2-66-50-83-A3-75-69-64-A4-31-30-30-31-A2-70-53-01-A3-64-43-73-92-14-15-"  // "fP":{"uid":"1001","pS":1,"dCs":[20,21]}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32",  // "tP":{"uid":"1002"}
            TienLenFrames.Played(1001, [20, 21], nextPlayerId: 1002));
        FrameAssert.Golden(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1001"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-FB-"  // "cmd":251
            + "A2-66-50-82-A3-75-69-64-A4-31-30-30-32-A2-70-53-02-"  // "fP":{"uid":"1002","pS":2}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-31",  // "tP":{"uid":"1001"}
            TienLenFrames.Passed(1002, nextPlayerId: 1001));
        // A pass told as "a play of no cards" greys the client's whole hand and breaks its count of passes.
        Assert.DoesNotContain("fP.dCs", FrameAssert.Keys(TienLenFrames.Passed(1002, 1001)));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Played(1001, [], 1002));
    }

    [Fact]
    public void A_play_carries_no_chop_amount_until_one_is_given()
    {
        // A chop pays (the owner, 2026-10-10: every chop is its own bill, paid in the settlement at the end). The key is
        // there on a chop and ONLY on a chop, and nothing but an amount above 0 puts it there - on any other play an mX
        // would paint "-amount" on whoever played last (TienLenFullScreenGameView.ts:1100-1114). The amount below is a
        // real one: four 5s played on a red 2 at a table of 1,000 - the price of a red 2, 6 cards.
        Assert.DoesNotContain("fP.mX", FrameAssert.Keys(TienLenFrames.Played(1003, [16, 17, 18, 19], 1001)));
        FrameAssert.Golden(
            """[5,{"cmd":251,"fP":{"uid":"1003","pS":1,"dCs":[16,17,18,19],"mX":6000},"tP":{"uid":"1001"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-FB-"  // "cmd":251
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-33-A2-70-53-01-A3-64-43-73-94-10-11-12-13-A2-6D-58-CD-17-70-"  // "fP":{"uid":"1003","pS":1,"dCs":[16,17,18,19],"mX":6000}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-31",  // "tP":{"uid":"1001"}
            TienLenFrames.Played(1003, [16, 17, 18, 19], nextPlayerId: 1001, chopAmount: 6_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => TienLenFrames.Played(1003, [16, 17, 18, 19], 1001, chopAmount: 0));
    }

    [Fact]
    public void A_played_round_ends_on_the_last_play_as_fP_and_a_row_for_every_other_seat()
    {
        // Stake 1,000, two seats: 1001 keeps seven cards and pays 7,000; 2% of it, 140, is the rake; 1002 receives 6,860.
        FrameAssert.Golden(
            """[5,{"cmd":252,"fP":{"uid":"1002","dCs":[43],"m":306860,"mX":6860},"ps":[{"uid":"1001","m":493000,"mX":-7000,"cs":[8,12,17,22,27,32,37]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-FC-"  // "cmd":252
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-32-A3-64-43-73-91-2B-A1-6D-CE-00-04-AE-AC-A2-6D-58-CD-1A-CC-"  // "fP":{"uid":"1002","dCs":[43],"m":306860,"mX":6860}
            + "A2-70-73-91-"  // "ps": array of 1
            + "84-A3-75-69-64-A4-31-30-30-31-A1-6D-CE-00-07-85-C8-A2-6D-58-D1-E4-A8-A2-63-73-97-08-0C-11-16-1B-20-25",  // {"uid":"1001","m":493000,"mX":-7000,"cs":[8,12,17,22,27,32,37]}
            TienLenFrames.Finished(new TienLenFinisher(1002, FinishingPlay: [43], Balance: 306_860, Net: 6_860), [new TienLenSeatResult(1001, Balance: 493_000, Net: -7_000, CardsLeft: [8, 12, 17, 22, 27, 32, 37])]));
        // Four seats: 26,000 + 3,000 + 5,000 collected, 680 of rake.
        FrameAssert.Golden(
            """[5,{"cmd":252,"fP":{"uid":"1003","dCs":[48,49],"m":1033320,"mX":33320},"ps":[{"uid":"1001","m":474000,"mX":-26000,"cs":[8,9,13,18,23,24,29,34,39,40,45,50,3]},{"uid":"1002","m":297000,"mX":-3000,"cs":[12,20,32]},{"uid":"1004","m":95000,"mX":-5000,"cs":[16,25,30,36,43]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-FC-"  // "cmd":252
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-33-A3-64-43-73-92-30-31-A1-6D-CE-00-0F-C4-68-A2-6D-58-CD-82-28-"  // "fP":{"uid":"1003","dCs":[48,49],"m":1033320,"mX":33320}
            + "A2-70-73-93-"  // "ps": array of 3
            + "84-A3-75-69-64-A4-31-30-30-31-A1-6D-CE-00-07-3B-90-A2-6D-58-D1-9A-70-A2-63-73-9D-08-09-0D-12-17-18-1D-22-27-28-2D-32-03-"  // {"uid":"1001","m":474000,"mX":-26000,"cs":[8,9,13,18,23,24,29,34,39,40,45,50,3]}
            + "84-A3-75-69-64-A4-31-30-30-32-A1-6D-CE-00-04-88-28-A2-6D-58-D1-F4-48-A2-63-73-93-0C-14-20-"  // {"uid":"1002","m":297000,"mX":-3000,"cs":[12,20,32]}
            + "84-A3-75-69-64-A4-31-30-30-34-A1-6D-CE-00-01-73-18-A2-6D-58-D1-EC-78-A2-63-73-95-10-19-1E-24-2B",  // {"uid":"1004","m":95000,"mX":-5000,"cs":[16,25,30,36,43]}
            TienLenFrames.Finished(new TienLenFinisher(1003, [48, 49], Balance: 1_033_320, Net: 33_320), [new TienLenSeatResult(1001, 474_000, -26_000, [8, 9, 13, 18, 23, 24, 29, 34, 39, 40, 45, 50, 3]), new TienLenSeatResult(1002, 297_000, -3_000, [12, 20, 32]), new TienLenSeatResult(1004, 95_000, -5_000, [16, 25, 30, 36, 43])]));
    }

    [Fact]
    public void A_played_round_never_ends_without_its_last_play_or_with_a_seat_twice()
    {
        var loser = new TienLenSeatResult(1001, 493_000, -7_000, [8, 12, 17]);

        // Without fP the client reads an instant win and deals again (TienLenFullScreenGameView.ts:773-789).
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Finished(new TienLenFinisher(1002, [], 306_860, 6_860), [loser]));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Finished(new TienLenFinisher(1002, [43], 306_860, 6_860), []));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Finished(new TienLenFinisher(1001, [43], 306_860, 6_860), [loser]));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Finished(new TienLenFinisher(1002, [43], 306_860, 6_860), [loser, loser]));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.Finished(new TienLenFinisher(1002, [43], 306_860, 6_860), [loser with { CardsLeft = [] }]));
    }

    [Fact]
    public void A_result_row_carries_the_seats_net_of_either_sign_whichever_seat_went_out()
    {
        // The rows of a round with a chain of chops, as the owner decided it (docs/soat/p6/tien-chat.md section 4.4, option A, stake 1,000):
        // 1003 chopped and is above 0 without going out; the bills are 3,000 + 2,000 + 4,000, the rake 180.
        FrameAssert.Golden(
            """[5,{"cmd":252,"fP":{"uid":"1004","dCs":[51],"m":128820,"mX":8820},"ps":[{"uid":"1001","m":491000,"mX":-9000,"cs":[8,13,18]},{"uid":"1002","m":298000,"mX":-2000,"cs":[12,22]},{"uid":"1003","m":252000,"mX":2000,"cs":[16,25,30,36]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-FC-"  // "cmd":252
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-34-A3-64-43-73-91-33-A1-6D-CE-00-01-F7-34-A2-6D-58-CD-22-74-"  // "fP":{"uid":"1004","dCs":[51],"m":128820,"mX":8820}
            + "A2-70-73-93-"  // "ps": array of 3
            + "84-A3-75-69-64-A4-31-30-30-31-A1-6D-CE-00-07-7D-F8-A2-6D-58-D1-DC-D8-A2-63-73-93-08-0D-12-"  // {"uid":"1001","m":491000,"mX":-9000,"cs":[8,13,18]}
            + "84-A3-75-69-64-A4-31-30-30-32-A1-6D-CE-00-04-8C-10-A2-6D-58-D1-F8-30-A2-63-73-92-0C-16-"  // {"uid":"1002","m":298000,"mX":-2000,"cs":[12,22]}
            + "84-A3-75-69-64-A4-31-30-30-33-A1-6D-CE-00-03-D8-60-A2-6D-58-CD-07-D0-A2-63-73-94-10-19-1E-24",  // {"uid":"1003","m":252000,"mX":2000,"cs":[16,25,30,36]}
            TienLenFrames.Finished(new TienLenFinisher(1004, FinishingPlay: [51], Balance: 128_820, Net: 8_820), [new TienLenSeatResult(1001, 491_000, -9_000, [8, 13, 18]), new TienLenSeatResult(1002, 298_000, -2_000, [12, 22]), new TienLenSeatResult(1003, 252_000, 2_000, [16, 25, 30, 36])]));
        // And the seat that went out below 0: it collects 5,000 less 100 of rake and owes a chop of 6,000.
        FrameAssert.Golden(
            """[5,{"cmd":252,"fP":{"uid":"1002","dCs":[43],"m":298900,"mX":-1100},"ps":[{"uid":"1001","m":501000,"mX":1000,"cs":[8,12,17,22,27]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-FC-"  // "cmd":252
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-32-A3-64-43-73-91-2B-A1-6D-CE-00-04-8F-94-A2-6D-58-D1-FB-B4-"  // "fP":{"uid":"1002","dCs":[43],"m":298900,"mX":-1100}
            + "A2-70-73-91-"  // "ps": array of 1
            + "84-A3-75-69-64-A4-31-30-30-31-A1-6D-CE-00-07-A5-08-A2-6D-58-CD-03-E8-A2-63-73-95-08-0C-11-16-1B",  // {"uid":"1001","m":501000,"mX":1000,"cs":[8,12,17,22,27]}
            TienLenFrames.Finished(new TienLenFinisher(1002, FinishingPlay: [43], Balance: 298_900, Net: -1_100), [new TienLenSeatResult(1001, Balance: 501_000, Net: 1_000, CardsLeft: [8, 12, 17, 22, 27])]));
    }

    [Fact]
    public void No_frame_of_a_round_carries_the_refund_the_second_amount_or_the_sum_the_client_also_reads()
    {
        // rfu: fP.rfu makes the client read a top-level rfu, and its refund draws nothing (TienLenFullScreenGameView.ts
        // :758-763, 1174-1176). lm: read, never used (:758). sm: on a row it stands in for mX (:897-898), top-level it replays
        // a chop effect the result replaces at once (:779).
        JsonArray[] frames =
        [
            TienLenFrames.Played(1003, [16, 17, 18, 19], 1001, chopAmount: 6_000),
            TienLenFrames.Passed(1002, 1001),
            TienLenFrames.Finished(new TienLenFinisher(1002, [43], 306_860, 6_860), [new TienLenSeatResult(1001, 493_000, -7_000, [8, 12, 17])]),
            TienLenFrames.InstantWin([new TienLenInstantWinRow(1001, 0, -26_000, Hand, null), new TienLenInstantWinRow(1002, 0, 25_480, [12, 17, 22, 27, 28, 33, 38, 43, 44, 5, 6, 7, 9], 2)]),
        ];

        foreach (var frame in frames)
        {
            Assert.DoesNotContain(FrameAssert.Keys(frame), key => key.EndsWith("rfu", StringComparison.Ordinal) || key.EndsWith("lm", StringComparison.Ordinal) || key.EndsWith("sm", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void An_instant_win_has_no_fP_and_a_row_with_thirteen_cards_for_every_seat_the_winners_with_whR()
    {
        // Four twos (whR 2) at stake 1,000: the loser pays 26,000, 520 of rake, the winner receives 25,480.
        FrameAssert.Golden(
            """[5,{"cmd":252,"ps":[{"uid":"1001","m":474000,"mX":-26000,"cs":[8,13,18,23,24,29,34,39,40,45,50,0,1]},{"uid":"1002","m":325480,"mX":25480,"cs":[12,17,22,27,28,33,38,43,44,4,5,6,7],"whR":2}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CC-FC-"  // "cmd":252
            + "A2-70-73-92-"  // "ps": array of 2
            + "84-A3-75-69-64-A4-31-30-30-31-A1-6D-CE-00-07-3B-90-A2-6D-58-D1-9A-70-A2-63-73-9D-08-0D-12-17-18-1D-22-27-28-2D-32-00-01-"  // {"uid":"1001","m":474000,"mX":-26000,"cs":[8,13,18,23,24,29,34,39,40,45,50,0,1]}
            + "85-A3-75-69-64-A4-31-30-30-32-A1-6D-CE-00-04-F7-68-A2-6D-58-CD-63-88-A2-63-73-9D-0C-11-16-1B-1C-21-26-2B-2C-04-05-06-07-A3-77-68-52-02",  // {"uid":"1002","m":325480,"mX":25480,"cs":[12,17,22,27,28,33,38,43,44,4,5,6,7],"whR":2}
            TienLenFrames.InstantWin([new TienLenInstantWinRow(1001, Balance: 474_000, Net: -26_000, [8, 13, 18, 23, 24, 29, 34, 39, 40, 45, 50, 0, 1], InstantWinCode: null), new TienLenInstantWinRow(1002, Balance: 325_480, Net: 25_480, [12, 17, 22, 27, 28, 33, 38, 43, 44, 4, 5, 6, 7], InstantWinCode: 2)]));
    }

    [Fact]
    public void An_instant_win_needs_every_hand_whole_and_exactly_one_winner()
    {
        int[] other = [12, 17, 22, 27, 28, 33, 38, 43, 44, 4, 5, 6, 7];
        TienLenInstantWinRow Row(long playerId, int[] hand, int? code) => new(playerId, 0, 0, hand, code);

        // My own row without thirteen cards: the client's deal never ends and no result shows.
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.InstantWin([Row(1001, Hand[..12], null), Row(1002, other, 2)]));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.InstantWin([Row(1001, Hand, null), Row(1002, other, null)]));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.InstantWin([Row(1001, Hand, 1), Row(1002, other, 2)]));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.InstantWin([Row(1001, Hand, null), Row(1002, other, 12)]));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.InstantWin([Row(1002, other, 2)]));
    }

    [Fact]
    public void A_resume_snapshot_adds_the_turn_the_table_and_every_seats_status_and_count_and_one_hand()
    {
        var frame = TienLenFrames.ResumeSnapshot(Table, new TienLenResume(1002, Hand: [9, 30, 43, 5], OnTable: [20, 21], TurnMillisecondsLeft: 14_500, Progress));

        FrameAssert.Golden(
            """[5,{"cmd":202,"b":2000,"gS":3,"rmT":14500,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false,"pS":2,"rmC":11},{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false,"pS":3,"rmC":4,"cs":[9,30,43,5]},{"uid":"1003","sit":2,"dn":"player03","m":250000,"C":false,"a":"/a/09.png","r":false,"pS":1,"rmC":9},{"uid":"1004","sit":3,"dn":"player04","m":120000,"C":false,"a":"/a/03.png","r":false,"pS":0,"rmC":0}],"re":1,"ldc":[20,21]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "8B-"  // map of 11
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-07-D0-"  // "b":2000
            + "A2-67-53-03-"  // "gS":3
            + "A3-72-6D-54-CD-38-A4-"  // "rmT":14500
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-04-"  // "Mu":4
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-94-"  // "ps": array of 4
            + "89-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A8-70-6C-61-79-65-72-30-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-A2-70-53-02-A3-72-6D-43-0B-"  // {"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false,"pS":2,"r...
            + "8A-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A8-70-6C-61-79-65-72-30-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-A2-70-53-03-A3-72-6D-43-04-A2-63-73-94-09-1E-2B-05-"  // {"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false,"pS":3,"...
            + "89-A3-75-69-64-A4-31-30-30-33-A3-73-69-74-02-A2-64-6E-A8-70-6C-61-79-65-72-30-33-A1-6D-CE-00-03-D0-90-A1-43-C2-A1-61-A9-2F-61-2F-30-39-2E-70-6E-67-A1-72-C2-A2-70-53-01-A3-72-6D-43-09-"  // {"uid":"1003","sit":2,"dn":"player03","m":250000,"C":false,"a":"/a/09.png","r":false,"pS":1,"...
            + "89-A3-75-69-64-A4-31-30-30-34-A3-73-69-74-03-A2-64-6E-A8-70-6C-61-79-65-72-30-34-A1-6D-CE-00-01-D4-C0-A1-43-C2-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-A2-70-53-00-A3-72-6D-43-00-"  // {"uid":"1004","sit":3,"dn":"player04","m":120000,"C":false,"a":"/a/03.png","r":false,"pS":0,"...
            + "A2-72-65-01-"  // "re":1
            + "A3-6C-64-63-92-14-15",  // "ldc":[20,21]
            frame);
    }

    /// <summary>
    /// A seat that only watches (the owner, 2026-11-02): the resume snapshot's every field, no hand of anybody, and the
    /// watcher's own row an EMPTY one — the client draws every seat's backs and the table, and stays "viewing" (patch #20).
    /// </summary>
    [Fact]
    public void A_watchers_snapshot_is_the_resume_snapshot_with_no_hand_but_an_empty_one_in_the_watchers_own_row()
    {
        var frame = TienLenFrames.WatchSnapshot(Table, new TienLenWatch(1004, OnTable: [20, 21], TurnMillisecondsLeft: 14_500, Progress));

        FrameAssert.Golden(
            """[5,{"cmd":202,"b":2000,"gS":3,"rmT":14500,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false,"pS":2,"rmC":11},{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false,"pS":3,"rmC":4},{"uid":"1003","sit":2,"dn":"player03","m":250000,"C":false,"a":"/a/09.png","r":false,"pS":1,"rmC":9},{"uid":"1004","sit":3,"dn":"player04","m":120000,"C":false,"a":"/a/03.png","r":false,"pS":0,"rmC":0,"cs":[]}],"re":1,"ldc":[20,21]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "8B-"  // map of 11
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-07-D0-"  // "b":2000
            + "A2-67-53-03-"  // "gS":3
            + "A3-72-6D-54-CD-38-A4-"  // "rmT":14500
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-04-"  // "Mu":4
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-94-"  // "ps": array of 4
            + "89-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A8-70-6C-61-79-65-72-30-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-A2-70-53-02-A3-72-6D-43-0B-"  // 1001: pS 2, rmC 11
            + "89-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A8-70-6C-61-79-65-72-30-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-A2-70-53-03-A3-72-6D-43-04-"  // 1002: pS 3, rmC 4, no hand
            + "89-A3-75-69-64-A4-31-30-30-33-A3-73-69-74-02-A2-64-6E-A8-70-6C-61-79-65-72-30-33-A1-6D-CE-00-03-D0-90-A1-43-C2-A1-61-A9-2F-61-2F-30-39-2E-70-6E-67-A1-72-C2-A2-70-53-01-A3-72-6D-43-09-"  // 1003: pS 1, rmC 9
            + "8A-A3-75-69-64-A4-31-30-30-34-A3-73-69-74-03-A2-64-6E-A8-70-6C-61-79-65-72-30-34-A1-6D-CE-00-01-D4-C0-A1-43-C2-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-A2-70-53-00-A3-72-6D-43-00-A2-63-73-90-"  // 1004, the watcher: "cs":[]
            + "A2-72-65-01-"  // "re":1
            + "A3-6C-64-63-92-14-15",  // "ldc":[20,21]
            frame);
    }

    [Fact]
    public void A_watchers_snapshot_is_refused_for_a_watcher_dealt_in_or_not_at_the_table_and_for_a_round_with_nobody_to_act()
    {
        TienLenWatch For(long watcherId, IReadOnlyList<TienLenSeatProgress>? seats = null) => new(watcherId, [20, 21], 14_500, seats ?? Progress);

        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.WatchSnapshot(Table, For(1002)));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.WatchSnapshot(Table, For(1009)));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.WatchSnapshot(Table with { Phase = TablePhase.Waiting }, For(1004)));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.WatchSnapshot(Table, For(1004, [Progress[0], Progress[1] with { Status = TienLenSeatStatus.InRound }, Progress[2], Progress[3]])));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.WatchSnapshot(Table, For(1004, [.. Progress.Select(seat => seat with { CardsLeft = 0 })])));
        Assert.Equal("[]", TienLenFrames.WatchSnapshot(Table, For(1004))[1]!["ps"]![3]!["cs"]!.ToJsonString());
    }

    [Fact]
    public void A_resume_snapshot_has_cards_in_the_row_of_the_player_it_is_for_and_in_no_other()
    {
        foreach (var player in Table.Players.Take(3))
        {
            var frame = TienLenFrames.ResumeSnapshot(Table, new TienLenResume(player.PlayerId, [9, 30, 43, 5], [], 0, Progress));
            var rows = frame[1]!["ps"]!.AsArray();

            Assert.Equal(
                [player.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                rows.Where(row => row!.AsObject().ContainsKey("cs")).Select(row => (string?)row!["uid"]));
            // The seat to act leads: ldc is there, empty - the client reads its length.
            Assert.Equal("[]", frame[1]!["ldc"]!.ToJsonString());
        }
    }

    [Fact]
    public void A_resume_snapshot_is_refused_for_a_table_that_is_not_playing_a_player_not_at_it_or_a_seat_left_out()
    {
        TienLenResume For(long playerId, long left = 0, IReadOnlyList<TienLenSeatProgress>? seats = null) =>
            new(playerId, [9, 30, 43, 5], [], left, seats ?? Progress);

        // re: 1 on a waiting table - or during a result - leaves the client "playing" with no 252 to come.
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.ResumeSnapshot(Table with { Phase = TablePhase.Waiting }, For(1002)));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.ResumeSnapshot(Table, For(1009)));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.ResumeSnapshot(Table, For(1002, seats: Progress[..3])));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.ResumeSnapshot(Table, For(1002, seats: [.. Progress[..3], Progress[0]])));
        Assert.ThrowsAny<ArgumentException>(() => TienLenFrames.ResumeSnapshot(Table, For(1002, seats: [.. Progress[..3], new(1004, (TienLenSeatStatus)4, 0)])));
        // The client's bar is 20 s and a turn on the server is longer (its margin; the dealing animation on top of the first
        // one; the quiet after a snapshot): what is left of it may be above 20,000 - the frame says 20,000 then, never
        // more. Below 0 is a clock that was never there.
        foreach (var (left, told) in new[] { (20_000L, 20_000L), (20_001L, 20_000L), (24_100L, 20_000L), (19_999L, 19_999L), (0L, 0L) })
        {
            Assert.Equal(told, (long)TienLenFrames.ResumeSnapshot(Table, For(1002, left: left))[1]!["rmT"]!);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => TienLenFrames.ResumeSnapshot(Table, For(1002, left: -1)));
    }

    [Fact]
    public void The_seat_status_codes_are_the_two_the_client_reads_and_the_two_this_server_defines()
    {
        // 3 and 2 are read by the client on a resume (TienLenFullScreenGameView.ts:843-845, 877-880); 0 and 1 are ours.
        Assert.Equal(3, (int)TienLenSeatStatus.ToAct);
        Assert.Equal(2, (int)TienLenSeatStatus.Passed);
        Assert.Equal(1, (int)TienLenSeatStatus.InRound);
        Assert.Equal(0, (int)TienLenSeatStatus.NotDealt);
        Assert.Equal(1, (int)TablePhase.Waiting);
        Assert.Equal(3, (int)TablePhase.Playing);
    }
}
