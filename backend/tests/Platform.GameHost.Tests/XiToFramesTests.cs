using Platform.Protocol.XiTo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xì Tố's golden frames of a round (docs/THIET-KE-XI-TO.md §7 step 3; contract: docs/HOP-DONG-XI-TO.md §4): 801, 802 with and
/// without tP, 803 within a street and at its end, 804 — character for character in JSON and byte for byte in MessagePack,
/// the bytes computed with the e2e stubs' own codec (e2e/stub/msgpack.mjs), never with the encoder under test. Cards are
/// codes of the client's 52 (<c>(face − 1) × 4 + suit</c>): 0 A♠, 25 7♣, 44 Q♠, 48 K♠, 50 K♦, 51 K♥.
/// </summary>
public sealed class XiToFramesTests
{
    [Fact]
    public void A_deal_is_the_receivers_two_cards_and_who_was_dealt_in()
    {
        FrameAssert.Golden(
            """[5,{"cmd":801,"cs":[0,25],"lpi":["1001","1002","1003"]}]""",
            "92-05-83-A3-63-6D-64-CD-03-21-A2-63-73-92-00-19-A3-6C-70-69-93-A4-31-30-30-31-A4-31-30-30-32-A4-31-30-30-33",
            XiToFrames.Deal([0, 25], [1001, 1002, 1003]));
        FrameAssert.Golden(
            """[5,{"cmd":801,"cs":[],"lpi":["1001","1002"]}]""",
            "92-05-83-A3-63-6D-64-CD-03-21-A2-63-73-90-A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32",
            XiToFrames.Deal([], [1001, 1002]));
    }

    [Fact]
    public void A_deal_of_another_count_of_cards_a_card_off_the_deck_or_six_players_never_reaches_the_wire()
    {
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Deal([0], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Deal([0, 25, 48], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Deal([0, 5], [1001, 1002]));            // 5: a two of clubs
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Deal([0, 0], [1001, 1002]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Deal([0, 25], [1001]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Deal([0, 25], [1001, 1002, 1003, 1004, 1005, 1006]));
    }

    [Fact]
    public void The_cards_are_turned_at_once_each_a_number_and_the_first_bettors_last()
    {
        FrameAssert.Golden(
            """[5,{"cmd":802,"ps":[{"uid":"1001","cs":25},{"uid":"1003","cs":44}],"tP":{"uid":"1002","cs":51}}]""",
            "92-05-83-A3-63-6D-64-CD-03-22-A2-70-73-92-82-A3-75-69-64-A4-31-30-30-31-A2-63-73-19-82-A3-75-69-64-A4-31-30-30-33-A2-63-73-2C-A2-74-50-82-A3-75-69-64-A4-31-30-30-32-A2-63-73-33",
            XiToFrames.CardsRevealed([new(1001, 25), new(1003, 44)], new(1002, 51)));

        // Nobody can bet: no tP, the round ends at once.
        FrameAssert.Golden(
            """[5,{"cmd":802,"ps":[{"uid":"1001","cs":0},{"uid":"1002","cs":51}]}]""",
            "92-05-82-A3-63-6D-64-CD-03-22-A2-70-73-92-82-A3-75-69-64-A4-31-30-30-31-A2-63-73-00-82-A3-75-69-64-A4-31-30-30-32-A2-63-73-33",
            XiToFrames.CardsRevealed([new(1001, 0), new(1002, 51)], null));

        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.CardsRevealed([new(1001, 25), new(1002, 44)], new(1002, 51)));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.CardsRevealed([new(1001, 25)], null));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.CardsRevealed([new(1001, 20), new(1002, 44)], null));
    }

    [Fact]
    public void A_bet_is_told_with_the_seats_bet_in_the_street_its_chips_left_who_acts_next_and_the_streets_bet()
    {
        FrameAssert.Golden(
            """[5,{"cmd":803,"fP":{"uid":"1002","pS":4,"cb":600,"m":9300},"tP":{"uid":"1003"},"mb":600}]""",
            "92-05-84-A3-63-6D-64-CD-03-23-A2-66-50-84-A3-75-69-64-A4-31-30-30-32-A2-70-53-04-A2-63-62-CD-02-58-A1-6D-CD-24-54-A2-74-50-81-A3-75-69-64-A4-31-30-30-33-A2-6D-62-CD-02-58",
            XiToFrames.Acted(new XiToMove(1002, XiToSeatStatus.Raise, StreetBet: 600, Chips: 9_300), nextPlayerId: 1003, maxBet: 600));

        // A check in a later street: nothing in, the street's bet 0.
        FrameAssert.Golden(
            """[5,{"cmd":803,"fP":{"uid":"1002","pS":3,"cb":0,"m":9900},"tP":{"uid":"1003"},"mb":0}]""",
            "92-05-84-A3-63-6D-64-CD-03-23-A2-66-50-84-A3-75-69-64-A4-31-30-30-32-A2-70-53-03-A2-63-62-00-A1-6D-CD-26-AC-A2-74-50-81-A3-75-69-64-A4-31-30-30-33-A2-6D-62-00",
            XiToFrames.Acted(new XiToMove(1002, XiToSeatStatus.Check, StreetBet: 0, Chips: 9_900), nextPlayerId: 1003, maxBet: 0));

        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Acted(new XiToMove(1002, XiToSeatStatus.Raise, 600, 9_300), 1003, maxBet: 500));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Acted(new XiToMove(1002, XiToSeatStatus.ToAct, 600, 9_300), 1003, maxBet: 600));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Acted(new XiToMove(1002, XiToSeatStatus.Call, 600, 9_007_199_254_740_992), 1003, maxBet: 600));
    }

    [Fact]
    public void A_streets_end_carries_every_card_face_up_of_each_seat_still_in_the_pots_so_far_and_the_next_opener()
    {
        FrameAssert.Golden(
            """[5,{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":600,"m":9400},"ps":[{"uid":"1001","cs":[25,48],"cb":0,"m":9400},{"uid":"1002","cs":[51,50],"cb":0,"m":9400}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":1300}]}]""",
            "92-05-86-A3-63-6D-64-CD-03-23-A2-66-50-84-A3-75-69-64-A4-31-30-30-31-A2-70-53-02-A2-63-62-CD-02-58-A1-6D-CD-24-B8-A2-70-73-92-84-A3-75-69-64-A4-31-30-30-31-A2-63-73-92-19-30-A2-63-62-00-A1-6D-CD-24-B8-84-A3-75-69-64-A4-31-30-30-32-A2-63-73-92-33-32-A2-63-62-00-A1-6D-CD-24-B8-A2-74-50-81-A3-75-69-64-A4-31-30-30-32-A2-6D-62-00-A4-70-6F-74-73-91-82-A2-69-64-00-A1-6D-CD-05-14",
            XiToFrames.StreetDealt(
                new XiToMove(1001, XiToSeatStatus.Call, 600, 9_400),
                [new XiToUpCards(1001, [25, 48], 9_400), new XiToUpCards(1002, [51, 50], 9_400)],
                firstPlayerId: 1002,
                pots: [1_300]));

        // A street no move closed — the antes', under Hitclub's and Go88's version (2007), which bets from the third card: no fP, as an
        // 804 has none when no move ended the round. Sunwin's version closes every street with a move.
        FrameAssert.Golden(
            """[5,{"cmd":803,"ps":[{"uid":"1001","cs":[25,48],"cb":0,"m":9400},{"uid":"1002","cs":[51,50],"cb":0,"m":9400}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":1300}]}]""",
            "92-05-85-A3-63-6D-64-CD-03-23-A2-70-73-92-84-A3-75-69-64-A4-31-30-30-31-A2-63-73-92-19-30-A2-63-62-00-A1-6D-CD-24-B8-84-A3-75-69-64-A4-31-30-30-32-A2-63-73-92-33-32-A2-63-62-00-A1-6D-CD-24-B8-A2-74-50-81-A3-75-69-64-A4-31-30-30-32-A2-6D-62-00-A4-70-6F-74-73-91-82-A2-69-64-00-A1-6D-CD-05-14",
            XiToFrames.StreetDealt(
                closing: null,
                [new XiToUpCards(1001, [25, 48], 9_400), new XiToUpCards(1002, [51, 50], 9_400)],
                firstPlayerId: 1002,
                pots: [1_300]));

        // Only the new card, uneven rows, one seat, an opener not in, an empty pot: never on the wire.
        var closing = new XiToMove(1001, XiToSeatStatus.Call, 600, 9_400);
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.StreetDealt(closing, [new(1001, [48], 9_400), new(1002, [50], 9_400)], 1002, [1_300]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.StreetDealt(closing, [new(1001, [25, 48], 9_400), new(1002, [51, 50, 30], 9_400)], 1002, [1_300]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.StreetDealt(closing, [new(1001, [25, 48], 9_400)], 1001, [1_300]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.StreetDealt(closing, [new(1001, [25, 48], 9_400), new(1002, [51, 50], 9_400)], 1003, [1_300]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.StreetDealt(closing, [new(1001, [25, 48], 9_400), new(1002, [51, 50], 9_400)], 1002, [0]));
    }

    [Fact]
    public void A_round_ends_with_the_last_move_as_its_seats_row_five_cards_hole_first_for_a_hand_shown_and_the_pots()
    {
        FrameAssert.Golden(
            """[5,{"cmd":804,"fP":{"uid":"1002","pS":5,"cb":900,"m":0,"mX":-1000,"rM":50000,"rh":1,"cs":[37,51,50,30,26]},"ps":[{"uid":"1001","m":6078,"mX":1078,"rM":56078,"rh":2,"cs":[41,44,47,42,39]},{"uid":"1003","m":4900,"mX":-100,"rM":24900}],"pots":[{"id":0,"m":2100,"uid":"1001"}]}]""",
            "92-05-84-A3-63-6D-64-CD-03-24-A2-66-50-88-A3-75-69-64-A4-31-30-30-32-A2-70-53-05-A2-63-62-CD-03-84-A1-6D-00-A2-6D-58-D1-FC-18-A2-72-4D-CD-C3-50-A2-72-68-01-A2-63-73-95-25-33-32-1E-1A-A2-70-73-92-86-A3-75-69-64-A4-31-30-30-31-A1-6D-CD-17-BE-A2-6D-58-CD-04-36-A2-72-4D-CD-DB-0E-A2-72-68-02-A2-63-73-95-29-2C-2F-2A-27-84-A3-75-69-64-A4-31-30-30-33-A1-6D-CD-13-24-A2-6D-58-D0-9C-A2-72-4D-CD-61-44-A4-70-6F-74-73-91-83-A2-69-64-00-A1-6D-CD-08-34-A3-75-69-64-A4-31-30-30-31",
            XiToFrames.Finished(
                new XiToLastMove(XiToSeatStatus.AllIn, 900, new XiToSeatResult(1002, 0, 50_000, -1_000, new XiToShownHand(1, [37, 51, 50, 30, 26]))),
                [new XiToSeatResult(1001, 6_078, 56_078, 1_078, new XiToShownHand(2, [41, 44, 47, 42, 39])), new XiToSeatResult(1003, 4_900, 24_900, -100, null)],
                [new XiToPot(2_100, 1001)]));

        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Finished(null, [new(1001, 1, 1, 1, new XiToShownHand(10, [41, 44, 47, 42, 39])), new(1002, 1, 1, -1, null)], [new XiToPot(2, 1001)]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Finished(null, [new(1001, 1, 1, 1, new XiToShownHand(2, [41, 44, 47])), new(1002, 1, 1, -1, null)], [new XiToPot(2, 1001)]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Finished(null, [new(1001, 1, 1, 1, null), new(1002, 1, 1, -1, null)], [new XiToPot(2, 1009)]));
        Assert.ThrowsAny<ArgumentException>(() => XiToFrames.Finished(null, [new(1001, 1, 1, 1, null), new(1001, 1, 1, -1, null)], [new XiToPot(2, 1001)]));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    [InlineData(23)]
    [InlineData(52)]
    public void A_code_of_a_two_to_a_six_or_off_the_deck_is_no_card_of_xi_to(int code) => Assert.False(XiToWire.IsCard(code));
}
