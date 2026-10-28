using Platform.Protocol.Poker;

namespace Platform.GameHost.Tests;

/// <summary>
/// Poker's golden frames of a round (docs/THIET-KE-POKER.md §7 B5; contract: docs/HOP-DONG-POKER.md §7): 750 to a seat dealt
/// in and to one that watches, 751, 753 with the move that closed a street and while the board runs out, 752 at a showdown
/// with split pots and when one seat is left — character for character in JSON and byte for byte in MessagePack, the bytes
/// written out from the MessagePack specification (computed with the e2e stubs' own codec, e2e/stub/msgpack.mjs, never with
/// the encoder under test). Cards are codes 0 to 51 (<c>(face − 1) × 4 + suit</c>): 0 A♠, 3 A♥, 2 A♦, 50 K♦, 27 7♥.
/// </summary>
public sealed class PokerFramesTests
{
    [Fact]
    public void A_deal_is_the_receivers_two_cards_who_was_dealt_in_the_dealer_the_blinds_and_who_acts_first()
    {
        FrameAssert.Golden(
            """[5,{"cmd":750,"cs":[0,3],"lpi":["1001","1002","1003"],"tP":{"uid":"1001"},"D":"1001","sb":{"uid":"1002"},"bb":{"uid":"1003"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "87-"  // map of 7
            + "A3-63-6D-64-CD-02-EE-"  // "cmd":750
            + "A2-63-73-92-00-03-"  // "cs":[0,3]
            + "A3-6C-70-69-93-A4-31-30-30-31-A4-31-30-30-32-A4-31-30-30-33-"  // "lpi":["1001","1002","1003"]
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-31-"  // "tP":{"uid":"1001"}
            + "A1-44-A4-31-30-30-31-"  // "D":"1001" — a string
            + "A2-73-62-81-A3-75-69-64-A4-31-30-30-32-"  // "sb":{"uid":"1002"} — an object
            + "A2-62-62-81-A3-75-69-64-A4-31-30-30-33",  // "bb":{"uid":"1003"}
            PokerFrames.Deal([0, 3], [1001, 1002, 1003], dealerId: 1001, smallBlindId: 1002, bigBlindId: 1003, firstPlayerId: 1001));
    }

    [Fact]
    public void A_seat_not_dealt_in_gets_the_deal_with_no_cards_and_nobody_acts_when_nobody_can()
    {
        FrameAssert.Golden(
            """[5,{"cmd":750,"cs":[],"lpi":["1001","1002"],"D":"1002","sb":{"uid":"1002"},"bb":{"uid":"1001"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "86-"  // map of 6
            + "A3-63-6D-64-CD-02-EE-"  // "cmd":750
            + "A2-63-73-90-"  // "cs":[]
            + "A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32-"  // "lpi":["1001","1002"]
            + "A1-44-A4-31-30-30-32-"  // "D":"1002"
            + "A2-73-62-81-A3-75-69-64-A4-31-30-30-32-"  // "sb":{"uid":"1002"}
            + "A2-62-62-81-A3-75-69-64-A4-31-30-30-31",  // "bb":{"uid":"1001"}
            PokerFrames.Deal([], [1001, 1002], dealerId: 1002, smallBlindId: 1002, bigBlindId: 1001, firstPlayerId: null));
    }

    [Fact]
    public void A_deal_names_two_cards_or_none_and_its_marks_among_the_players_dealt_in()
    {
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0], [1001, 1002], 1001, 1001, 1002, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 3, 2], [1001, 1002], 1001, 1001, 1002, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 0], [1001, 1002], 1001, 1001, 1002, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 52], [1001, 1002], 1001, 1001, 1002, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 3], [1001], 1001, 1001, 1001, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 3], [1001, 1001], 1001, 1001, 1001, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 3], [.. Enumerable.Range(1001, 10).Select(id => (long)id)], 1001, 1002, 1003, 1004));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 3], [1001, 1002], 1003, 1001, 1002, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 3], [1001, 1002], 1001, 1001, 1001, 1001));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Deal([0, 3], [1001, 1002], 1001, 1001, 1002, 1003));
    }

    [Fact]
    public void A_move_is_the_seats_state_its_bet_of_the_street_its_chips_who_acts_next_and_the_streets_bet()
    {
        FrameAssert.Golden(
            """[5,{"cmd":751,"fP":{"uid":"1001","pS":4,"cb":500,"m":9500},"tP":{"uid":"1002"},"mb":500}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "84-"  // map of 4
            + "A3-63-6D-64-CD-02-EF-"  // "cmd":751
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-31-A2-70-53-04-A2-63-62-CD-01-F4-A1-6D-CD-25-1C-"  // "fP":{"uid":"1001","pS":4,"cb":500,"m":9500}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32-"  // "tP":{"uid":"1002"}
            + "A2-6D-62-CD-01-F4",  // "mb":500
            PokerFrames.Acted(new PokerMove(1001, PokerSeatStatus.Raise, StreetBet: 500, Chips: 9_500), nextPlayerId: 1002, maxBet: 500));
    }

    [Theory]
    [InlineData(PokerSeatStatus.None)]
    [InlineData(PokerSeatStatus.ToAct)]
    public void A_move_is_one_of_the_five_the_client_shows(PokerSeatStatus status) =>
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Acted(new PokerMove(1001, status, 200, 9_800), 1002, 200));

    [Fact]
    public void A_moves_amounts_are_whole_numbers_a_javascript_number_holds_and_the_streets_bet_is_at_least_the_moves()
    {
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Acted(new PokerMove(1001, PokerSeatStatus.Raise, 500, 9_500), 1002, 400));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Acted(new PokerMove(1001, PokerSeatStatus.Call, -1, 9_500), 1002, 400));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Acted(new PokerMove(1001, PokerSeatStatus.Call, 200, -1), 1002, 400));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Acted(new PokerMove(1001, PokerSeatStatus.Call, 200, 9_007_199_254_740_992), 1002, 400));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Acted(new PokerMove(0, PokerSeatStatus.Call, 200, 9_800), 1002, 400));

        // A check on a new street: cb and mb 0.
        Assert.Contains("\"cb\":0", PokerFrames.Acted(new PokerMove(1001, PokerSeatStatus.Check, 0, 9_800), 1002, 0).ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_street_is_the_closing_move_every_board_card_turned_the_pots_and_who_acts_first()
    {
        FrameAssert.Golden(
            """[5,{"cmd":753,"fP":{"uid":"1003","pS":1,"cb":200,"m":2800},"tP":{"uid":"1002"},"cmc":[2,50,27],"pots":[{"id":0,"m":1200}],"mb":0}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "86-"  // map of 6
            + "A3-63-6D-64-CD-02-F1-"  // "cmd":753
            + "A2-66-50-84-A3-75-69-64-A4-31-30-30-33-A2-70-53-01-A2-63-62-CC-C8-A1-6D-CD-0A-F0-"  // "fP":{"uid":"1003","pS":1,"cb":200,"m":2800}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32-"  // "tP":{"uid":"1002"}
            + "A3-63-6D-63-93-02-32-1B-"  // "cmc":[2,50,27]
            + "A4-70-6F-74-73-91-82-A2-69-64-00-A1-6D-CD-04-B0-"  // "pots":[{"id":0,"m":1200}]
            + "A2-6D-62-00",  // "mb":0 — the client sets it to 0 itself
            PokerFrames.Street(new PokerMove(1003, PokerSeatStatus.Fold, StreetBet: 200, Chips: 2_800), nextPlayerId: 1002, [2, 50, 27], [1_200]));
    }

    [Fact]
    public void A_street_the_board_runs_out_on_has_no_move_and_nobody_to_act()
    {
        FrameAssert.Golden(
            """[5,{"cmd":753,"cmc":[5,26,32,43],"pots":[{"id":0,"m":1200},{"id":1,"m":400}],"mb":0}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "84-"  // map of 4
            + "A3-63-6D-64-CD-02-F1-"  // "cmd":753
            + "A3-63-6D-63-94-05-1A-20-2B-"  // "cmc":[5,26,32,43]
            + "A4-70-6F-74-73-92-82-A2-69-64-00-A1-6D-CD-04-B0-82-A2-69-64-01-A1-6D-CD-01-90-"  // "pots":[{"id":0,"m":1200},{"id":1,"m":400}]
            + "A2-6D-62-00",  // "mb":0
            PokerFrames.Street(closing: null, nextPlayerId: null, [5, 26, 32, 43], [1_200, 400]));
    }

    [Fact]
    public void A_street_shows_three_to_five_board_cards_once_each_and_one_pot_or_more()
    {
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Street(null, null, [5, 26], [1_200]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Street(null, null, [5, 26, 32, 43, 13, 0], [1_200]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Street(null, null, [5, 26, 26], [1_200]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Street(null, null, [5, 26, 32], []));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Street(null, null, [5, 26, 32], [0]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Street(null, null, [5, 26, 32], [.. Enumerable.Repeat(100L, 10)]));
    }

    [Fact]
    public void A_showdown_ends_with_every_shown_hand_its_five_and_pots_split_between_their_winners()
    {
        // K♠ K♥ 7♣ 7♦ 2♠ on the board: 1001 (A♣ Q♦) and 1002 (A♥ J♣) play K K 7 7 A and split both pots; 1003 (9♠ 8♠), all
        // in for 600, plays K K 7 7 9 and loses.
        var frame = PokerFrames.Finished(
            new PokerLastMove(PokerSeatStatus.Call, StreetBet: 400, new PokerSeatResult(1001, Chips: 10_294, RealMoney: 20_294, Net: 294, new PokerShownHand(2, [1, 46], [1, 48, 51, 25, 26]))),
            [
                new PokerSeatResult(1002, Chips: 5_294, RealMoney: 12_294, Net: 294, new PokerShownHand(2, [3, 41], [3, 48, 51, 25, 26])),
                new PokerSeatResult(1003, Chips: 0, RealMoney: 900, Net: -600, new PokerShownHand(2, [32, 28], [32, 48, 51, 25, 26])),
            ],
            [48, 51, 25, 26, 4],
            [new PokerPot(1_800, [1001, 1002]), new PokerPot(800, [1001, 1002])]);
        FrameAssert.Golden(
            """[5,{"cmd":752,"fP":{"uid":"1001","pS":2,"cb":400,"m":10294,"mX":294,"rM":20294,"rh":2,"cs":[1,46],"ph":[1,48,51,25,26]},"ps":"""
            + """[{"uid":"1002","m":5294,"mX":294,"rM":12294,"rh":2,"cs":[3,41],"ph":[3,48,51,25,26]},{"uid":"1003","m":0,"mX":-600,"rM":900,"rh":2,"cs":[32,28],"ph":[32,48,51,25,26]}],"cmc":"""
            + """[48,51,25,26,4],"pots":[{"id":0,"m":1800,"wns":["1001","1002"]},{"id":1,"m":800,"wns":["1001","1002"]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "85-"  // map of 5
            + "A3-63-6D-64-CD-02-F0-"  // "cmd":752
            + "A2-66-50-89-A3-75-69-64-A4-31-30-30-31-A2-70-53-02-A2-63-62-CD-01-90-A1-6D-CD-28-36-A2-6D-58-CD-01-26-A2-72-4D-CD-4F-46-"  // "fP":{"uid":"1001","pS":2,"cb":400,"m":10294,"mX":294,"rM":20294,
            + "A2-72-68-02-A2-63-73-92-01-2E-A2-70-68-95-01-30-33-19-1A-"  // "rh":2,"cs":[1,46],"ph":[1,48,51,25,26]}
            + "A2-70-73-92-"  // "ps": array of 2
            + "87-A3-75-69-64-A4-31-30-30-32-A1-6D-CD-14-AE-A2-6D-58-CD-01-26-A2-72-4D-CD-30-06-A2-72-68-02-A2-63-73-92-03-29-A2-70-68-95-03-30-33-19-1A-"  // {"uid":"1002",…}
            + "87-A3-75-69-64-A4-31-30-30-33-A1-6D-00-A2-6D-58-D1-FD-A8-A2-72-4D-CD-03-84-A2-72-68-02-A2-63-73-92-20-1C-A2-70-68-95-20-30-33-19-1A-"  // {"uid":"1003",…}
            + "A3-63-6D-63-95-30-33-19-1A-04-"  // "cmc":[48,51,25,26,4]
            + "A4-70-6F-74-73-92-"  // "pots": array of 2
            + "83-A2-69-64-00-A1-6D-CD-07-08-A3-77-6E-73-92-A4-31-30-30-31-A4-31-30-30-32-"  // {"id":0,"m":1800,"wns":["1001","1002"]}
            + "83-A2-69-64-01-A1-6D-CD-03-20-A3-77-6E-73-92-A4-31-30-30-31-A4-31-30-30-32",  // {"id":1,"m":800,"wns":["1001","1002"]}
            frame);
    }

    [Fact]
    public void A_seat_left_alone_ends_the_round_with_no_hand_shown_and_the_board_as_far_as_it_was_turned()
    {
        FrameAssert.Golden(
            """[5,{"cmd":752,"fP":{"uid":"1002","pS":1,"cb":0,"m":4500,"mX":-500,"rM":4501},"ps":[{"uid":"1001","m":10686,"mX":686,"rM":10687}],"cmc":[],"pots":[{"id":0,"m":1300,"wns":["1001"]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "85-"  // map of 5
            + "A3-63-6D-64-CD-02-F0-"  // "cmd":752
            + "A2-66-50-86-A3-75-69-64-A4-31-30-30-32-A2-70-53-01-A2-63-62-00-A1-6D-CD-11-94-A2-6D-58-D1-FE-0C-A2-72-4D-CD-11-95-"  // "fP":{"uid":"1002","pS":1,"cb":0,"m":4500,"mX":-500,"rM":4501}
            + "A2-70-73-91-84-A3-75-69-64-A4-31-30-30-31-A1-6D-CD-29-BE-A2-6D-58-CD-02-AE-A2-72-4D-CD-29-BF-"  // "ps":[{"uid":"1001","m":10686,"mX":686,"rM":10687}]
            + "A3-63-6D-63-90-"  // "cmc":[]
            + "A4-70-6F-74-73-91-83-A2-69-64-00-A1-6D-CD-05-14-A3-77-6E-73-91-A4-31-30-30-31",  // "pots":[{"id":0,"m":1300,"wns":["1001"]}]
            PokerFrames.Finished(
                new PokerLastMove(PokerSeatStatus.Fold, StreetBet: 0, new PokerSeatResult(1002, Chips: 4_500, RealMoney: 4_501, Net: -500, Shown: null)),
                [new PokerSeatResult(1001, Chips: 10_686, RealMoney: 10_687, Net: 686, Shown: null)],
                [],
                [new PokerPot(1_300, [1001])]));
    }

    [Fact]
    public void A_result_has_one_row_a_seat_pots_for_seats_dealt_in_and_a_hand_shown_only_off_the_whole_board()
    {
        var winner = new PokerSeatResult(1001, 10_686, 10_687, 686, Shown: null);
        var loser = new PokerSeatResult(1002, 4_500, 4_501, -500, Shown: null);
        var last = new PokerLastMove(PokerSeatStatus.Fold, 0, loser);
        var board = new[] { 48, 51, 25, 26, 4 };
        var hand = new PokerShownHand(2, [1, 46], [1, 48, 51, 25, 26]);

        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner, loser], board, [new PokerPot(1_300, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner], board, []));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(null, [winner], board, [new PokerPot(1_300, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner], board, [new PokerPot(0, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner], board, [new PokerPot(1_300, [])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner], board, [new PokerPot(1_300, [1001, 1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner], board, [new PokerPot(1_300, [1003])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner], [48, 51], [new PokerPot(1_300, [1001])]));

        // A shown hand: two cards off the board, a label 0 to 9, five cards of its own and the board's — at a whole board.
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner with { Shown = hand }], [48, 51, 25], [new PokerPot(1_300, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner with { Shown = hand with { Label = 10 } }], board, [new PokerPot(1_300, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner with { Shown = hand with { Hole = [1] } }], board, [new PokerPot(1_300, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner with { Shown = hand with { Hole = [1, 48] } }], board, [new PokerPot(1_300, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner with { Shown = hand with { Best = [1, 48, 51, 25] } }], board, [new PokerPot(1_300, [1001])]));
        Assert.ThrowsAny<ArgumentException>(() => PokerFrames.Finished(last, [winner with { Shown = hand with { Best = [1, 48, 51, 25, 30] } }], board, [new PokerPot(1_300, [1001])]));
        Assert.Contains("\"ph\":[1,48,51,25,26]", PokerFrames.Finished(last, [winner with { Shown = hand }], board, [new PokerPot(1_300, [1001])]).ToJsonString(), StringComparison.Ordinal);
    }
}
