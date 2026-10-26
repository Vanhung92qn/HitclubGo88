using Platform.Protocol.Lieng;

namespace Platform.GameHost.Tests;

/// <summary>
/// Liêng's golden frames of a round (docs/THIET-KE-LIENG.md §6 V1; contract: docs/HOP-DONG-LIENG.md §7): 700, 701 with and
/// without fP, 709 and 702, character for character in JSON and byte for byte in MessagePack — the bytes written out from the
/// MessagePack specification (computed with the e2e stubs' own codec, e2e/stub/msgpack.mjs, never with the encoder under
/// test). Cards are codes 0 to 51 (<c>(face − 1) × 4 + suit</c>): 46 Q♦, 50 K♦, 2 A♦, 27 7♥.
/// </summary>
public sealed class LiengFramesTests
{
    [Fact]
    public void A_deal_is_the_receivers_three_cards_and_who_was_dealt_in()
    {
        FrameAssert.Golden(
            """[5,{"cmd":700,"cs":[46,50,2],"lpi":["1001","1002","1003"]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-02-BC-"  // "cmd":700
            + "A2-63-73-93-2E-32-02-"  // "cs":[46,50,2]
            + "A3-6C-70-69-93-A4-31-30-30-31-A4-31-30-30-32-A4-31-30-30-33",  // "lpi":["1001","1002","1003"]
            LiengFrames.Deal([46, 50, 2], [1001, 1002, 1003]));
    }

    [Fact]
    public void A_seat_not_dealt_in_gets_the_deal_with_no_cards_and_watches()
    {
        FrameAssert.Golden(
            """[5,{"cmd":700,"cs":[],"lpi":["1001","1002"]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-02-BC-"  // "cmd":700
            + "A2-63-73-90-"  // "cs":[]
            + "A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32",  // "lpi":["1001","1002"]
            LiengFrames.Deal([], [1001, 1002]));
    }

    [Fact]
    public void A_deal_of_another_count_of_cards_or_of_one_player_never_reaches_the_wire()
    {
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Deal([46, 50], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Deal([46, 50, 2], [1001]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Deal([46, 50, 2], [1001, 1001]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Deal([46, 46, 2], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Deal([46, 52, 2], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Deal([46, 50, 2], [.. Enumerable.Range(1001, 10).Select(id => (long)id)]));
    }

    [Fact]
    public void The_betting_opens_with_a_701_without_fP()
    {
        FrameAssert.Golden(
            """[5,{"cmd":701,"tP":{"uid":"1002"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-02-BD-"  // "cmd":701
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32",  // "tP":{"uid":"1002"}
            LiengFrames.BettingOpened(1002));
    }

    [Fact]
    public void A_move_is_told_with_the_seats_whole_bet_its_chips_left_who_acts_next_and_the_tables_bet()
    {
        FrameAssert.Golden(
            """[5,{"cmd":701,"fP":{"uid":"1001","pS":4,"cb":21000,"m":34000},"tP":{"uid":"1002"},"mb":21000}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "84-"  // map of 4
            + "A3-63-6D-64-CD-02-BD-"  // "cmd":701
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-31-A2-70-53-04-A2-63-62-CD-52-08-A1-6D-CD-84-D0-"  // "fP":{"uid":"1001","pS":4,"cb":21000,"m":34000}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32-"  // "tP":{"uid":"1002"}
            + "A2-6D-62-CD-52-08",  // "mb":21000
            LiengFrames.Acted(new LiengMove(1001, LiengSeatStatus.Raise, Bet: 21_000, Chips: 34_000), nextPlayerId: 1002, maxBet: 21_000));
    }

    [Theory]
    [InlineData(LiengSeatStatus.None)]
    [InlineData(LiengSeatStatus.ToAct)]
    public void A_move_is_one_of_the_five_the_client_shows(LiengSeatStatus status) =>
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Acted(new LiengMove(1001, status, 1_000, 9_000), 1002, 1_000));

    [Fact]
    public void A_move_above_the_tables_bet_or_with_an_amount_a_javascript_number_cannot_hold_never_reaches_the_wire()
    {
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Acted(new LiengMove(1001, LiengSeatStatus.Raise, 5_000, 1_000), 1002, maxBet: 4_000));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Acted(new LiengMove(1001, LiengSeatStatus.Call, 0, 1_000), 1002, maxBet: 1_000));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Acted(new LiengMove(1001, LiengSeatStatus.Call, 1_000, -1), 1002, maxBet: 1_000));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Acted(new LiengMove(1001, LiengSeatStatus.Call, 1_000, 9_007_199_254_740_992), 1002, maxBet: 1_000));
    }

    [Fact]
    public void A_show_names_the_seat_and_its_cards_one_or_two()
    {
        FrameAssert.Golden(
            """[5,{"cmd":709,"uid":"1002","cs":[27]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-02-C5-"  // "cmd":709
            + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
            + "A2-63-73-91-1B",  // "cs":[27]
            LiengFrames.Shown(1002, [27]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Shown(1002, []));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Shown(1002, [27, 28, 29]));
    }

    [Fact]
    public void A_round_ends_with_the_last_move_as_its_seats_row_the_other_rows_and_the_pots()
    {
        // 1001 called last and won with a straight; 1002 shows 3 points; 1003 folded: no rh, no cs.
        var frame = LiengFrames.Finished(
            new LiengLastMove(LiengSeatStatus.Call, Bet: 10_000, new LiengSeatResult(1001, Chips: 74_780, RealMoney: 9_974_780, Net: 10_780, new LiengShownHand(11, [44, 49, 2]))),
            [
                new LiengSeatResult(1002, Chips: 33_000, RealMoney: 1_033_000, Net: -10_000, new LiengShownHand(3, [4, 13, 27])),
                new LiengSeatResult(1003, Chips: 39_000, RealMoney: 5_039_000, Net: -1_000, Shown: null),
            ],
            [new LiengPot(21_000, 1001)]);
        FrameAssert.Golden(
            """[5,{"cmd":702,"fP":{"uid":"1001","pS":2,"cb":10000,"m":74780,"mX":10780,"rM":9974780,"rh":11,"cs":[44,49,2]},"ps":[{"uid":"1002","m":33000,"mX":-10000,"rM":1033000,"rh":3,"cs":[4,13,27]},{"uid":"1003","m":39000,"mX":-1000,"rM":5039000}],"pots":[{"id":0,"m":21000,"uid":"1001"}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "84-"  // map of 4
            + "A3-63-6D-64-CD-02-BE-"  // "cmd":702
            + "A2-66-50-88-"  // "fP": map of 8
            + "A3-75-69-64-A4-31-30-30-31-A2-70-53-02-A2-63-62-CD-27-10-A1-6D-CE-00-01-24-1C-"  // "uid":"1001","pS":2,"cb":10000,"m":74780
            + "A2-6D-58-CD-2A-1C-A2-72-4D-CE-00-98-33-FC-A2-72-68-0B-A2-63-73-93-2C-31-02-"  // "mX":10780,"rM":9974780,"rh":11,"cs":[44,49,2]
            + "A2-70-73-92-"  // "ps": array of 2
            + "86-A3-75-69-64-A4-31-30-30-32-A1-6D-CD-80-E8-A2-6D-58-D1-D8-F0-A2-72-4D-CE-00-0F-C3-28-A2-72-68-03-A2-63-73-93-04-0D-1B-"  // {"uid":"1002","m":33000,"mX":-10000,"rM":1033000,"rh":3,"cs":[4,13,27]}
            + "84-A3-75-69-64-A4-31-30-30-33-A1-6D-CD-98-58-A2-6D-58-D1-FC-18-A2-72-4D-CE-00-4C-E3-98-"  // {"uid":"1003","m":39000,"mX":-1000,"rM":5039000}
            + "A4-70-6F-74-73-91-83-A2-69-64-00-A1-6D-CD-52-08-A3-75-69-64-A4-31-30-30-31",  // "pots":[{"id":0,"m":21000,"uid":"1001"}]
            frame);
    }

    [Fact]
    public void A_round_nobody_could_bet_in_ends_without_fP()
    {
        FrameAssert.Golden(
            """[5,{"cmd":702,"ps":[{"uid":"1001","m":1980,"mX":980,"rM":2980,"rh":12,"cs":[0,1,2]},{"uid":"1002","m":0,"mX":-1000,"rM":0,"rh":1,"cs":[16,21,36]}],"pots":[{"id":0,"m":2000,"uid":"1001"}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-02-BE-"  // "cmd":702
            + "A2-70-73-92-"  // "ps": array of 2
            + "86-A3-75-69-64-A4-31-30-30-31-A1-6D-CD-07-BC-A2-6D-58-CD-03-D4-A2-72-4D-CD-0B-A4-A2-72-68-0C-A2-63-73-93-00-01-02-"  // {"uid":"1001","m":1980,"mX":980,"rM":2980,"rh":12,"cs":[0,1,2]}
            + "86-A3-75-69-64-A4-31-30-30-32-A1-6D-00-A2-6D-58-D1-FC-18-A2-72-4D-00-A2-72-68-01-A2-63-73-93-10-15-24-"  // {"uid":"1002","m":0,"mX":-1000,"rM":0,"rh":1,"cs":[16,21,36]}
            + "A4-70-6F-74-73-91-83-A2-69-64-00-A1-6D-CD-07-D0-A3-75-69-64-A4-31-30-30-31",  // "pots":[{"id":0,"m":2000,"uid":"1001"}]
            LiengFrames.Finished(
                last: null,
                [
                    new LiengSeatResult(1001, Chips: 1_980, RealMoney: 2_980, Net: 980, new LiengShownHand(12, [0, 1, 2])),
                    new LiengSeatResult(1002, Chips: 0, RealMoney: 0, Net: -1_000, new LiengShownHand(1, [16, 21, 36])),
                ],
                [new LiengPot(2_000, 1001)]));
    }

    [Fact]
    public void A_row_whose_hand_was_never_made_public_carries_no_label_and_no_cards()
    {
        var frame = LiengFrames.Finished(
            new LiengLastMove(LiengSeatStatus.Fold, Bet: 1_000, new LiengSeatResult(1002, Chips: 9_000, RealMoney: 109_000, Net: -1_000, Shown: null)),
            [new LiengSeatResult(1001, Chips: 11_000, RealMoney: 111_000, Net: 1_000, Shown: null)],
            [new LiengPot(2_000, 1001)]);

        var keys = FrameAssert.Keys(frame);
        Assert.DoesNotContain(keys, key => key.EndsWith(".cs", StringComparison.Ordinal) || key.EndsWith(".rh", StringComparison.Ordinal));
        Assert.Contains("fP.rM", keys);
    }

    [Fact]
    public void A_result_that_lists_a_seat_twice_or_pays_a_pot_to_a_stranger_never_reaches_the_wire()
    {
        var winner = new LiengSeatResult(1001, 11_000, 111_000, 1_000, Shown: null);
        var loser = new LiengSeatResult(1002, 9_000, 109_000, -1_000, Shown: null);
        var last = new LiengLastMove(LiengSeatStatus.Fold, 1_000, loser);

        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Finished(last, [winner, loser], [new LiengPot(2_000, 1001)]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Finished(last, [winner], [new LiengPot(2_000, 1003)]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Finished(last, [winner], []));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Finished(null, [winner], [new LiengPot(2_000, 1001)]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Finished(last, [winner], [new LiengPot(0, 1001)]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Finished(last, [winner with { Shown = new LiengShownHand(13, [0, 1, 2]) }], [new LiengPot(2_000, 1001)]));
        Assert.ThrowsAny<ArgumentException>(() => LiengFrames.Finished(last, [winner with { Shown = new LiengShownHand(5, [0, 1]) }], [new LiengPot(2_000, 1001)]));
    }
}
