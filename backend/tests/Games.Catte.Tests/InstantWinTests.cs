using static Games.Catte.Tests.TestCards;

namespace Games.Catte.Tests;

public sealed class InstantWinTests
{
    [Theory]
    [InlineData("7s 7c 7d 7h 2s 9d", InstantWinKind.FourOfAKind)]
    [InlineData("As Ac Ad Ah Ks Kd", InstantWinKind.FourOfAKind)]
    [InlineData("2h 3h 9h Jh Qh Kh", InstantWinKind.SameSuit)]
    [InlineData("2c 3c 4d 5d 3d 4s", InstantWinKind.AllBelowSix)]
    [InlineData("2c 3c 4d 5d 3d 5h", InstantWinKind.AllBelowSix)]
    public void A_dealt_hand_of_one_of_the_three_kinds_is_an_instant_win(string hand, InstantWinKind kind) =>
        Assert.Equal(kind, InstantWins.KindOf(S(hand)));

    [Theory]
    [InlineData("2c 3c 4d 5d 3d Ah")] // an ace is the highest card, not one below six
    [InlineData("2c 3c 4d 5d 3d 6h")] // a six is not below six
    [InlineData("2h 3h 9h Jh Qh Kd")]
    [InlineData("7s 7c 7d 2s 2c 9d")]
    public void Any_other_hand_is_none(string hand) => Assert.Null(InstantWins.KindOf(S(hand)));

    [Fact]
    public void A_hand_of_two_kinds_is_of_the_stronger()
    {
        // Four of a kind and six cards below six. (A suit has four cards below six: no hand is of one suit and below six.)
        Assert.Equal(InstantWinKind.FourOfAKind, InstantWins.KindOf(S("2s 2c 2d 2h 3s 4c")));
    }

    [Fact]
    public void An_instant_win_ends_the_round_at_the_deal_and_every_other_seat_pays_twelve()
    {
        var start = Round.Start(DealOf(1, new Dictionary<int, string>
        {
            [0] = "As 7s 9c 4d 8c 2c",
            [1] = "2h 3h 9h Jh Qh Kh",
            [2] = "Qs 8h Kd 5c 4s 6d",
        }));

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(start.Events)).Outcome;
        Assert.True(start.State.IsFinished);
        Assert.Null(start.State.TurnSeat);
        Assert.Equal(RoundEnding.InstantWin, outcome.Ending);
        Assert.Equal(1, outcome.WinnerSeat);
        Assert.Equal(InstantWinKind.SameSuit, outcome.WinnerKind);
        Assert.Equal([12, 0, 12], outcome.Seats.Select(seat => seat.Bill));
        Assert.All(outcome.Seats, seat => Assert.Equal(Deal.HandSize, seat.Hand.Count));
        Assert.Equal(MoveRefusal.RoundOver, Round.Check(start.State, 1, Move.Up(C("2h"))));
    }

    [Fact]
    public void Of_two_instant_wins_the_stronger_kind_wins()
    {
        // The lead's answer, Q3: four of a kind above the same suit above six cards below six.
        var start = Round.Start(DealOf(1, new Dictionary<int, string>
        {
            [0] = "7s 7c 7d 7h 2s 9d",
            [1] = "2h 3h 9h Jh Qh Kh",
            [2] = "2c 3c 4d 5d 3d 4s",
        }));
        Assert.Equal(0, start.State.Outcome!.WinnerSeat);
        Assert.Equal(InstantWinKind.FourOfAKind, start.State.Outcome.WinnerKind);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    public void Of_two_of_a_kind_the_seat_nearer_the_leader_in_the_order_of_play_wins(int firstSeat, int winner)
    {
        var start = Round.Start(DealOf(firstSeat, new Dictionary<int, string>
        {
            [0] = "2s 4s 6s 8s 10s Qs",
            [1] = "As 7c 9d 4d 8c 2c",
            [2] = "2h 3h 9h Jh Qh Kh",
        }));
        Assert.Equal(winner, start.State.Outcome!.WinnerSeat);
    }
}
