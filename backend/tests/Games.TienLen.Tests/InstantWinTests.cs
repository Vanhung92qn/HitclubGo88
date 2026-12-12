using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// "ĂN TRẮNG: Thắng ngay khi sau khi chia bài (không cần đánh), khi người chơi có một bộ quân đặc biệt" — the eight hands
/// of the rule sheet, the two lists it puts them in, and what the round does when a seat is dealt one.
/// </summary>
public sealed class InstantWinTests
{
    // Thirteen cards that are no instant win of either list.
    private const string Plain = "3s 3c 5d 5h 8s 8c Jd Qh Ks Ac 6d 10h 7s";

    private const string FourTwos = "2s 2c 2d 2h 4s 6c 9d Jh Kd Ah 4d 6h 9s";
    private const string AllBlack = "3s 3c 4s 4c 6s 7c 8s 9c 10s Jc Qs Kc As";
    private const string AllRed = "3d 3h 4d 4h 6d 7h 8d 9h 10d Jh Qd Kh Ad";

    private static bool Holds(string hand, InstantWinKind kind) => InstantWins.Holds(Cards(hand), kind);

    /// <summary>"Tại các ván khởi đầu: Tứ quý 3. Ba Đôi Thông có 3♠." / "Tại các ván khác: Tứ quý heo. Năm Đôi Thông. Sáu Đôi Thông. Sáu đôi bất kỳ. Sảnh rồng. Đồng chất."</summary>
    [Fact]
    public void The_two_lists_are_the_rule_sheets()
    {
        Assert.Equal([InstantWinKind.FourThrees, InstantWinKind.ThreePairStraightWithThreeOfSpades], LightBombsRules.OpeningRound.InstantWins);
        Assert.Equal(
            [
                InstantWinKind.FourTwos,
                InstantWinKind.SixPairStraight,   // before five: a hand is named by the most specific kind it fits
                InstantWinKind.FivePairStraight,
                InstantWinKind.SixPairs,
                InstantWinKind.DragonStraight,
                InstantWinKind.SameColor,
            ],
            LightBombsRules.OtherRounds.InstantWins);
    }

    /// <summary>
    /// The values pick the client's banner: <c>whR</c> 1 … 10 at Sunwin's TienLenFullScreenGameView.ts:1009, and 1 … 11 in
    /// the Hitclub/Go88 client's <c>RANK</c> (subgames/tldl/scripts/T736/TLDLConstant.ts:89-114).
    /// </summary>
    [Theory]
    [InlineData(InstantWinKind.FourThrees, 1)]                          // gffx_tuquy3 · FOUR_OF_THREE
    [InlineData(InstantWinKind.FourTwos, 2)]                            // gffx_tuquy2 · FOUR_OF_TWO
    [InlineData(InstantWinKind.TwoFoursOfAKind, 3)]                     // TWO_OF_FOURS
    [InlineData(InstantWinKind.SixPairs, 4)]                            // gffx_6doi · SIX_PAIRS
    [InlineData(InstantWinKind.ThreePairStraightWithThreeOfSpades, 5)]  // gffx_3doithong3bich · THREE_CONSECUTIVE_PAIRS_HAS_THREE_ACE
    [InlineData(InstantWinKind.FourPairStraightWithThreeOfSpades, 6)]   // FOUR_CONSECUTIVE_PAIRS_HAS_THREE_ACE
    [InlineData(InstantWinKind.FivePairStraight, 7)]                    // gffx_5doithong · FIVE_CONSECUTIVE_PAIRS
    [InlineData(InstantWinKind.SixPairStraight, 8)]                     // gffx_6doithong · SIX_CONSECUTIVE_PAIRS
    [InlineData(InstantWinKind.SameColor, 9)]                           // gffx_donghoa · DONG_HOA
    [InlineData(InstantWinKind.DragonStraight, 10)]                     // gffx_sanhrong · DRAGON
    [InlineData(InstantWinKind.SameColorDragonStraight, 11)]            // DONGHOA_DRAGON
    public void A_kind_is_the_clients_code_for_it(InstantWinKind kind, int clientCode)
    {
        Assert.Equal(clientCode, (int)kind);
        Assert.Equal(11, Enum.GetValues<InstantWinKind>().Length);
    }

    /// <summary>"Tứ quý 3."</summary>
    [Fact]
    public void The_four_threes()
    {
        Assert.True(Holds("3s 3c 3d 3h 5s 7c 9d Jh Ks Ac 2d 6h 8s", InstantWinKind.FourThrees));
        Assert.False(Holds("3s 3c 3d 4h 5s 7c 9d Jh Ks Ac 2d 6h 8s", InstantWinKind.FourThrees));
        Assert.False(Holds("4s 4c 4d 4h 5s 7c 9d Jh Ks Ac 2d 6h 8s", InstantWinKind.FourThrees));
    }

    /// <summary>"Ba Đôi Thông có 3♠": the pairs are threes, fours and fives, and the 3♠ is one of the threes.</summary>
    [Fact]
    public void Three_pair_straights_with_the_three_of_spades()
    {
        const InstantWinKind Kind = InstantWinKind.ThreePairStraightWithThreeOfSpades;

        Assert.True(Holds("3s 3c 4s 4c 5s 5c 7d 9h Js Kc Ad 8h 10s", Kind));
        Assert.True(Holds("3s 3c 3d 4s 4c 5s 5c 9h Js Kc Ad 8h 10s", Kind));    // a third three does no harm
        Assert.False(Holds("3c 3d 4s 4c 5s 5c 7d 9h Js Kc Ad 8h 10s", Kind));   // no 3♠
        Assert.False(Holds("3s 4s 4c 5s 5c 6s 6c 7d 9h Js Kc Ad 8h", Kind));    // 3♠ beside 44-55-66, not in it
        Assert.False(Holds("3s 3c 4s 5s 5c 7d 9h Js Kc Ad 8h 10s 6d", Kind));   // one four only
        Assert.False(Holds("3s 3c 4s 4c 6s 6c 7d 9h Js Kc Ad 8h 10s", Kind));   // threes, fours and sixes
    }

    /// <summary>"Tứ quý heo."</summary>
    [Fact]
    public void The_four_twos()
    {
        Assert.True(Holds(FourTwos, InstantWinKind.FourTwos));
        Assert.False(Holds("2s 2c 2d 3h 4s 6c 9d Jh Kd Ah 4d 6h 9s", InstantWinKind.FourTwos));
        Assert.False(Holds("As Ac Ad Ah 4s 6c 9d Jh Kd 3h 4d 6h 9s", InstantWinKind.FourTwos));
    }

    /// <summary>"Năm Đôi Thông. (VD: 4♠4♥5♠5♥6♠6♥7♠7♥8♠8♥)."</summary>
    [Fact]
    public void Five_pair_straights()
    {
        const InstantWinKind Kind = InstantWinKind.FivePairStraight;

        Assert.True(Holds("4s 4h 5s 5h 6s 6h 7s 7h 8s 8h Jc Kd 2s", Kind));     // the sheet's example
        Assert.True(Holds("10s 10h Js Jh Qs Qh Ks Kh As Ah 4c 6d 8c", Kind));   // up to the aces
        Assert.True(Holds("4s 4h 4d 5s 5h 6s 6h 7s 7h 8s 8h Jc Kd", Kind));     // three of a rank still give its pair
        Assert.False(Holds("4s 4h 5s 5h 6s 6h 7s 7h 9s 9h Jc Kd 2s", Kind));    // four in a row and one apart
        Assert.False(Holds("Js Jh Qs Qh Ks Kh As Ah 2s 2h 4c 6d 8c", Kind));    // never with the twos
    }

    /// <summary>"Sáu Đôi Thông. (VD: 4♠4♥5♠5♥6♠6♥7♠7♥8♠8♥9♠9♥)."</summary>
    [Fact]
    public void Six_pair_straights()
    {
        const InstantWinKind Kind = InstantWinKind.SixPairStraight;

        Assert.True(Holds("4s 4h 5s 5h 6s 6h 7s 7h 8s 8h 9s 9h Kd", Kind));     // the sheet's example
        Assert.True(Holds("9s 9h 10s 10h Js Jh Qs Qh Ks Kh As Ah 4c", Kind));
        Assert.False(Holds("4s 4h 5s 5h 6s 6h 7s 7h 8s 8h 10s 10h Kd", Kind));  // five in a row and one apart
        Assert.False(Holds("10s 10h Js Jh Qs Qh Ks Kh As Ah 2s 2h 4c", Kind));  // never with the twos
    }

    /// <summary>
    /// "Sáu đôi bất kỳ. (VD: 4♠4♥5♠5♥7♠7♥8♠8♥J♠J♥Q♠Q♥A♠A♥)" — the sheet's example is seven pairs, fourteen cards; its first
    /// six pairs and an ace are a hand. Four cards of a rank are two pairs; three are one.
    /// </summary>
    [Fact]
    public void Any_six_pairs()
    {
        const InstantWinKind Kind = InstantWinKind.SixPairs;

        Assert.True(Holds("4s 4h 5s 5h 7s 7h 8s 8h Js Jh Qs Qh As", Kind));
        Assert.True(Holds("2s 2h 5s 5h 7s 7h 8s 8h Js Jh Qs Qh As", Kind));     // a pair of twos is a pair
        Assert.True(Holds("4s 4c 4d 4h 5s 5h 7s 7h 8s 8h Js Jh As", Kind));     // a four of a kind is two pairs
        Assert.False(Holds("4s 4h 5s 5h 7s 7h 8s 8h Js Jh Qs Kh As", Kind));    // five pairs
        Assert.False(Holds("4s 4c 4d 5s 5h 7s 7h 8s 8h Js Jh Qs As", Kind));    // a triple is one pair: five
    }

    /// <summary>"Sảnh rồng. (Từ 3 đến A)": twelve ranks; the thirteenth card is anything.</summary>
    [Fact]
    public void The_dragon_straight()
    {
        const InstantWinKind Kind = InstantWinKind.DragonStraight;

        Assert.True(Holds("3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah 2s", Kind));
        Assert.True(Holds("3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah 3h", Kind));
        Assert.False(Holds("3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd 2h 2s", Kind));   // no ace
        Assert.False(Holds("4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah 2h 2s", Kind));   // no three
        Assert.False(Holds("3s 4c 5d 6h 7s 8c 8d 10h Js Qc Kd Ah 2s", Kind));   // no nine
    }

    /// <summary>"Đồng chất (đồng hoa): 13 lá bài cùng màu ♠♣ hoặc ♥♦."</summary>
    [Fact]
    public void Thirteen_cards_of_one_colour()
    {
        Assert.True(Holds(AllBlack, InstantWinKind.SameColor));
        Assert.True(Holds(AllRed, InstantWinKind.SameColor));
        Assert.False(Holds("3s 3c 4s 4c 6s 7c 8s 9c 10s Jc Qs Kc Ad", InstantWinKind.SameColor));   // twelve black cards and a diamond
        Assert.False(Holds("3d 3h 4d 4h 6d 7h 8d 9h 10d Jh Qd Kh As", InstantWinKind.SameColor));   // twelve red cards and a spade
    }

    [Fact]
    public void An_instant_win_is_judged_on_thirteen_cards_and_a_known_kind()
    {
        Assert.Throws<ArgumentException>(() => Holds("2s 2c 2d 2h", InstantWinKind.FourTwos));
        Assert.Throws<ArgumentOutOfRangeException>(() => Holds(Plain, (InstantWinKind)12));
    }

    [Fact]
    public void A_hand_is_named_by_the_first_kind_of_the_list_it_fits()
    {
        var sixInARow = Cards("4s 4h 5s 5h 6s 6h 7s 7h 8s 8h 9s 9h Kd");   // six pair-straights, five pair-straights and six pairs at once

        Assert.Equal(InstantWinKind.SixPairStraight, InstantWins.Find(sixInARow, LightBombsRules.OtherRounds.InstantWins));
        Assert.Equal(InstantWinKind.SixPairs, InstantWins.Find(sixInARow, [InstantWinKind.SixPairs, InstantWinKind.SixPairStraight]));
        Assert.Null(InstantWins.Find(sixInARow, LightBombsRules.OpeningRound.InstantWins));
        Assert.Null(InstantWins.Find(sixInARow, []));
        Assert.Null(InstantWins.Find(Cards(Plain), LightBombsRules.OtherRounds.InstantWins));
        Assert.Null(InstantWins.Find(Cards(Plain), LightBombsRules.OpeningRound.InstantWins));
    }

    /// <summary>The sheet's split: the four twos win at the deal in "các ván khác" only, the four threes in "các ván khởi đầu" only.</summary>
    [Fact]
    public void Which_hands_win_at_the_deal_depends_on_the_list_in_force()
    {
        var fourThrees = Cards("3s 3c 3d 3h 5s 7c 9d Jh Ks Ac 2d 6h 8s");

        Assert.Equal(InstantWinKind.FourTwos, InstantWins.Find(Cards(FourTwos), LightBombsRules.OtherRounds.InstantWins));
        Assert.Null(InstantWins.Find(Cards(FourTwos), LightBombsRules.OpeningRound.InstantWins));
        Assert.Equal(InstantWinKind.FourThrees, InstantWins.Find(fourThrees, LightBombsRules.OpeningRound.InstantWins));
        Assert.Null(InstantWins.Find(fourThrees, LightBombsRules.OtherRounds.InstantWins));
    }

    [Fact]
    public void A_seat_dealt_an_instant_win_ends_the_round_before_any_play()
    {
        var deal = DealOf(firstSeat: 0, Plain, FourTwos);

        var start = Round.Start(deal, LightBombsRules.OtherRounds);

        Assert.True(start.State.IsFinished);
        Assert.Null(start.State.TurnSeat);
        Assert.Null(start.State.OnTable);
        // One event, and no "round started": the client is told an instant win by the finish alone
        // (TienLenFullScreenGameView.ts:782-789).
        var finished = Assert.IsType<RoundFinished>(Assert.Single(start.Events));
        Assert.Same(start.State.Outcome, finished.Outcome);
        Assert.Equal(1, finished.Outcome.WinnerSeat);
        Assert.Equal(InstantWinKind.FourTwos, finished.Outcome.InstantWin);
        Assert.Null(finished.Outcome.FinishingPlay);
        Assert.False(finished.Outcome.ThreeOfSpadesFinish);
        Assert.Equal(deal.Hands, finished.Outcome.Hands);
        Assert.Equal(MoveRefusal.RoundFinished, start.State.Move(0, "3s").Refusal);
    }

    [Fact]
    public void The_same_deal_is_played_when_its_instant_win_is_not_in_force()
    {
        var deal = DealOf(firstSeat: 0, Plain, FourTwos);

        Assert.False(Round.Start(deal, LightBombsRules.OpeningRound).State.IsFinished);
        Assert.False(Round.Start(deal, TestRounds.NoInstantWins).State.IsFinished);
        Assert.IsType<RoundStarted>(Assert.Single(Round.Start(deal, LightBombsRules.OpeningRound).Events));
        Assert.Null(InstantWins.Winner(deal, LightBombsRules.OpeningRound.InstantWins));
    }

    /// <summary>The sheet is silent; the default: the kind that comes first in the list in force wins, whoever would have played first.</summary>
    [Fact]
    public void Between_two_instant_wins_the_kind_that_comes_first_in_the_list_wins()
    {
        const string FourTwosAndReds = "2s 2c 2d 2h 5d 5h 6d 7h 8d 9h 10d Jh Qd";
        var deal = DealOf(firstSeat: 0, AllBlack, FourTwosAndReds);

        Assert.Equal(new SeatInstantWin(1, InstantWinKind.FourTwos), InstantWins.Winner(deal, LightBombsRules.OtherRounds.InstantWins));
        Assert.Equal(
            new SeatInstantWin(0, InstantWinKind.SameColor),
            InstantWins.Winner(deal, [InstantWinKind.SameColor, InstantWinKind.FourTwos]));
    }

    /// <summary>The sheet is silent; the default: the seat that would have played first — the first seat, then ascending and round.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]   // seat 2 holds none: after it comes seat 0, not seat 1
    public void Between_two_seats_with_the_same_kind_the_one_that_would_have_played_first_wins(int firstSeat, int winner)
    {
        // Seats 0 and 1 hold six pairs each; seat 2 holds three triples.
        var deal = DealOf(
            firstSeat,
            "3s 3c 4s 4c 5s 5c 7s 7c 8s 8c 9s 9c Jd",
            "3d 3h 4d 4h 5d 5h 7d 7h 8d 8h 9d 9h Js",
            "6s 6c 6d 10s 10c 10d Qs Qc Qd Ks As 2s Jc");

        Assert.Equal(new SeatInstantWin(winner, InstantWinKind.SixPairs), InstantWins.Winner(deal, LightBombsRules.OtherRounds.InstantWins));
        Assert.Equal(winner, Round.Start(deal, LightBombsRules.OtherRounds).State.Outcome!.WinnerSeat);
    }

    [Fact]
    public void Two_players_dealt_one_colour_each_are_decided_by_the_first_seat()
    {
        Assert.Equal(0, InstantWins.Winner(DealOf(0, AllBlack, AllRed), LightBombsRules.OtherRounds.InstantWins)!.Value.Seat);
        Assert.Equal(1, InstantWins.Winner(DealOf(1, AllBlack, AllRed), LightBombsRules.OtherRounds.InstantWins)!.Value.Seat);
    }
}
