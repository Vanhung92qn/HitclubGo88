using static Games.Catte.Tests.TestCards;

namespace Games.Catte.Tests;

/// <summary>
/// What the table holds of every seat dealt in (<see cref="Settlement.MaximumLoss"/>) is the most a round takes from it: a
/// seat reaches it, and none goes past it (RoundPropertyTests).
/// </summary>
public sealed class MaximumLossTests
{
    [Fact]
    public void The_hold_is_twelve_stakes()
    {
        Assert.Equal(12 * 1_000, Settlement.MaximumLoss(1_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.MaximumLoss(0));
        Assert.Throws<OverflowException>(() => Settlement.MaximumLoss(long.MaxValue / 2));
    }

    [Fact]
    public void A_seat_shut_out_with_two_aces_in_hand_loses_exactly_the_hold()
    {
        // The lead's answer, Q1: 8 for a seat shut out and 2 for each ace still held after round 4 — 12 with two.
        var state = Started(DealOf(0, new Dictionary<int, string>
        {
            [0] = "Ks Qs Js 10s 9h 8h",
            [3] = "Ah Ad 2s 3s 4c 5c",
        })).Up(0, "Ks").Down(3, "4c").Up(0, "Qs").Down(3, "5c").Up(0, "Js").Down(3, "2s").Up(0, "10s").Down(3, "3s");

        const long stake = 2_500;
        var money = Settlement.Settle(state.Outcome!, stake, Settlement.DefaultRakeBasisPoints);
        Assert.Equal(-Settlement.MaximumLoss(stake), money.Seats.Single(seat => seat.Seat == 3).Net);
    }

    [Fact]
    public void A_seat_that_loses_to_an_instant_win_loses_exactly_the_hold()
    {
        var outcome = Round.Start(DealOf(1, new Dictionary<int, string>
        {
            [0] = "As 7s 9c 4d 8c 2c",
            [1] = "2h 3h 9h Jh Qh Kh",
        })).State.Outcome!;
        const long stake = 300;
        Assert.Equal(-Settlement.MaximumLoss(stake), Settlement.Settle(outcome, stake, 200).Seats.Single(seat => seat.Seat == 0).Net);
    }
}
