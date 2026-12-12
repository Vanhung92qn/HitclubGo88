using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;
using static Games.SamLoc.Tests.TestRounds;

namespace Games.SamLoc.Tests;

/// <summary>The six hands that win at the deal (the client's <c>wcr</c>, SamFullScreenGameView.ts:1112; owner, answer S9).</summary>
public sealed class InstantWinTests
{
    [Theory]
    [InlineData("3s 5s 7s 9s Js Kc 4c 6c 8c 10c", InstantWinKind.SameColor)]
    [InlineData("3h 5h 7h 9h Jh Kd 4d 6d 8d 10d", InstantWinKind.SameColor)]
    [InlineData("2s 2c 2d 2h 3s 5h 7c 9d Jh Ks", InstantWinKind.FourTwos)]
    [InlineData("3s 3c 3d 5s 5c 5h 7s 7c 7d 9h", InstantWinKind.ThreeTriples)]
    [InlineData("3s 3c 3d 3h 5s 5c 5h 7s 7c 7d", InstantWinKind.ThreeTriples)]
    [InlineData("3s 3c 5d 5h 7s 7c 9d 9h Js Jc", InstantWinKind.FivePairs)]
    [InlineData("3s 3c 3d 3h 5s 5c 7d 7h Js Jc", InstantWinKind.FivePairs)]
    [InlineData("As 2h 3c 4d 5h 6s 7c 8d 9h 10s", InstantWinKind.DragonStraight)]
    [InlineData("5s 6h 7c 8d 9h 10s Jc Qd Kh As", InstantWinKind.DragonStraight)]
    [InlineData("3s 4c 5s 6c 7s 8c 9s 10c Js Qc", InstantWinKind.SameColorDragonStraight)]
    public void A_hand_that_wins_at_the_deal_is_named_by_the_rarest_kind_it_fits(string hand, InstantWinKind kind) =>
        Assert.Equal(kind, InstantWins.Find(Cards(hand)));

    [Theory]
    [InlineData("3s 5h 7c 9d Jh Ks 4c 6d 8h 10s")]
    [InlineData("3s 3c 5d 5h 7s 7c 9d 9h Js Qc")] // four pairs
    [InlineData("3s 3c 3d 5s 5c 5h 7s 7c 9d 9h")] // two triples, two pairs
    [InlineData("2s 2c 2d 3h 5s 7h 9c Jd Ks Ah")] // three twos
    [InlineData("As 2h 3c 4d 5h 6s 7c 8d 9h Js")] // nine in a row
    public void Any_other_hand_wins_nothing(string hand) =>
        Assert.Null(InstantWins.Find(Cards(hand)));

    [Fact]
    public void When_two_seats_win_at_the_deal_the_one_that_would_play_first_wins_whatever_the_kinds()
    {
        // Seat 0 holds the four twos, seat 2 a same-colour dragon straight; seat 2 leads, so seat 2 wins, then seat 0.
        var twos = "2s 2c 2d 2h 3h 5h 7c 9d Jh Kh";
        var nothing = "3d 5d 7d 9h Jd Kd 4h 6h 8h 10s";
        var dragon = "3s 4c 5s 6c 7s 8c 9s 10c Js Qc";
        Assert.Equal(new SeatInstantWin(2, InstantWinKind.SameColorDragonStraight), InstantWins.Winner(DealOf(2, twos, nothing, dragon)));
        Assert.Equal(new SeatInstantWin(0, InstantWinKind.FourTwos), InstantWins.Winner(DealOf(0, twos, nothing, dragon)));
        Assert.Equal(new SeatInstantWin(2, InstantWinKind.SameColorDragonStraight), InstantWins.Winner(DealOf(1, twos, nothing, dragon)));
    }

    [Fact]
    public void A_round_won_at_the_deal_is_over_before_anybody_is_asked_and_tells_one_thing()
    {
        var deal = DealOf(0, "3d 5d 7d 9h Jd Kd 4h 6h 8h 10s", "2s 2c 2d 2h 3h 5h 7c 9d Jh Kh");
        var start = Round.Start(deal, FoursOnlyRules.Rules);
        var finished = Assert.IsType<RoundFinished>(Assert.Single(start.Events));
        Assert.Equal(RoundPhase.Finished, start.State.Phase);
        Assert.Equal(RoundEnding.InstantWin, finished.Outcome.Ending);
        Assert.Equal(new SeatInstantWin(1, InstantWinKind.FourTwos), finished.Outcome.InstantWin);
        Assert.Equal(1, finished.Outcome.WinnerSeat);
        Assert.Equal(deal.Hands, finished.Outcome.Hands);
        Assert.Equal(MoveRefusal.RoundFinished, Round.Answer(start.State, 0, declare: true).Refusal);
    }

    [Fact]
    public void The_filler_of_the_tests_makes_no_instant_win()
    {
        for (var seats = Deal.MinimumPlayers; seats <= Deal.MaximumPlayers; seats++)
        {
            var deal = DealWith(0, [.. Enumerable.Range(0, seats).Select(seat => (seat, ""))]);
            Assert.Null(InstantWins.Winner(deal));
        }
    }
}
