using static Games.CaoRua.Tests.TestCards;

namespace Games.CaoRua.Tests;

/// <summary>
/// The money of a round (HOP-DONG-CAO-RUA.md §4.4): losers lose the stake, the winner takes their stakes less 2 %, the J♥ Q♥ K♥
/// bonus is the house's (B1) and outside the rake's base. Σ net + rake = what the house paid.
/// </summary>
public sealed class SettlementTests
{
    private const int Rake = Settlement.DefaultRakeBasisPoints;

    [Fact]
    public void The_winner_takes_every_losers_stake_less_the_rake_and_pays_the_rake()
    {
        var outcome = RoundOutcome.Of(DealOf(new Dictionary<int, string>
        {
            [0] = "2c 2d 2h", [2] = "9h 9s Ac", [5] = "3c 3d Kh", [7] = "4c 4d 4h",
        }));
        var money = Settlement.Settle(outcome, 1_000, Rake);

        Assert.Equal(3_000, money.Collected);
        Assert.Equal(60, money.Rake);
        Assert.Equal(0, money.HousePaid);
        Assert.Equal(
            [new SeatMoney(0, -1_000, 0), new SeatMoney(2, 2_940, 60), new SeatMoney(5, -1_000, 0), new SeatMoney(7, -1_000, 0)],
            money.Seats);
    }

    [Theory]
    [InlineData(100, 2)]
    [InlineData(30, 0)]
    [InlineData(149, 2)]
    [InlineData(50_000, 1_000)]
    public void The_rake_is_2_percent_of_what_the_losers_paid_rounded_down(long stake, long rake)
    {
        var outcome = RoundOutcome.Of(DealOf(new Dictionary<int, string> { [1] = "9h 9s Ac", [2] = "2c 2d 2h" }));
        var money = Settlement.Settle(outcome, stake, Rake);
        Assert.Equal(rake, money.Rake);
        Assert.Equal(stake - rake, money.Seats.Single(seat => seat.Seat == 1).Net);
    }

    [Fact]
    public void The_house_pays_three_stakes_to_the_seat_dealt_J_Q_K_of_hearts_that_wins_outside_the_rakes_base()
    {
        var outcome = RoundOutcome.Of(DealOf(new Dictionary<int, string> { [0] = "Jh Qh Kh", [1] = "9h 9s Ac", [2] = "2c 2d 2h" }));
        var money = Settlement.Settle(outcome, 1_000, Rake);

        Assert.Equal(2_000, money.Collected);
        Assert.Equal(40, money.Rake);
        Assert.Equal(3_000, money.HousePaid);
        Assert.Equal(new SeatMoney(0, 1_960 + 3_000, 40), money.Seats[0]);
        Assert.Equal(money.HousePaid, money.Seats.Sum(seat => seat.Net) + money.Rake);
    }

    [Fact]
    public void A_seat_dealt_J_Q_K_of_hearts_that_loses_the_draw_still_gets_three_stakes_and_ends_two_stakes_up()
    {
        var outcome = RoundOutcome.Of(DealOf(new Dictionary<int, string> { [3] = "Jh Qh Kh", [5] = "Js Qs Ks" }, stockFirst: "Kd 9s"));
        var money = Settlement.Settle(outcome, 500, Rake);

        Assert.Equal(1_500, money.HousePaid);
        Assert.Equal(new SeatMoney(3, -500 + 1_500, 0), money.Seats.Single(seat => seat.Seat == 3));
        Assert.Equal(new SeatMoney(5, 500 - 10, 10), money.Seats.Single(seat => seat.Seat == 5));
        Assert.Equal(money.HousePaid, money.Seats.Sum(seat => seat.Net) + money.Rake);
    }

    [Fact]
    public void Seats_that_share_the_pot_take_equal_shares_the_odd_coins_and_the_rake_on_the_first_in_the_deals_order()
    {
        // Seats 0 and 1 share seat 2's stake of 101: rake 2, pot 99 — 50 to seat 0 (the odd coin), 49 to seat 1.
        var outcome = RoundOutcome.Of(TiedToTheEnd());
        var money = Settlement.Settle(outcome, 101, Rake);

        Assert.Equal(101, money.Collected);
        Assert.Equal(2, money.Rake);
        Assert.Equal([new SeatMoney(0, 50, 2), new SeatMoney(1, 49, 0), new SeatMoney(2, -101, 0)], money.Seats);
        Assert.Equal(0, money.Seats.Sum(seat => seat.Net) + money.Rake);
    }

    [Fact]
    public void A_seat_loses_its_stake_at_the_most()
    {
        Assert.Equal(1_000, Settlement.MaximumLoss(1_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.MaximumLoss(0));
    }
}
