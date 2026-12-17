using static Games.Catte.Tests.TestCards;

namespace Games.Catte.Tests;

public sealed class SettlementTests
{
    private static RoundOutcome Showdown()
    {
        var state = Started(DealOf(0, new Dictionary<int, string>
        {
            [0] = "As 7s 9h 4d 8c 2c",
            [1] = "Ks 10h Jd 6c 3s 5h",
            [2] = "Qs 8h Kd 5c 4s 6d",
        }))
            .Up(0, "As").Down(1, "3s").Down(2, "4s")
            .Up(0, "9h").Up(1, "10h").Down(2, "5c")
            .Up(1, "Jd").Up(2, "Kd").Down(0, "2c")
            .Up(2, "6d").Down(0, "8c").Down(1, "6c")
            .Up(2, "8h").Up(0, "4d").Up(1, "5h");
        return state.Outcome!;
    }

    [Fact]
    public void Every_loser_pays_the_winner_its_bill_and_the_house_takes_its_rake_from_the_winner()
    {
        var money = Settlement.Settle(Showdown(), stake: 1_000, Settlement.DefaultRakeBasisPoints);

        // Seat 0 pays 5 stakes, seat 2 4; seat 1 collects 9 000 and pays 2 % of it.
        Assert.Equal(9_000, money.Collected);
        Assert.Equal(180, money.Rake);
        Assert.Equal([new SeatMoney(0, -5_000, 0), new SeatMoney(1, 8_820, 180), new SeatMoney(2, -4_000, 0)], money.Seats);
        Assert.Equal(0, money.Seats.Sum(seat => seat.Net) + money.Rake);
    }

    [Fact]
    public void The_rake_is_rounded_down()
    {
        // 9 × 7 = 63 collected; 2 % is 1.26: the house takes 1.
        var money = Settlement.Settle(Showdown(), stake: 7, Settlement.DefaultRakeBasisPoints);
        Assert.Equal(63, money.Collected);
        Assert.Equal(1, money.Rake);
        Assert.Equal(62, money.Seats.Single(seat => seat.Seat == 1).Net);
        Assert.Equal(0, money.Seats.Sum(seat => seat.Net) + money.Rake);
    }

    [Fact]
    public void An_instant_win_takes_twelve_stakes_of_every_other_seat()
    {
        var outcome = Round.Start(DealOf(0, new Dictionary<int, string>
        {
            [0] = "2s 4s 6s 8s 10s Qs",
            [1] = "As 7c 9h 4d 8c 2c",
            [2] = "Ah 3h 9d Jh Qh Kh",
        })).State.Outcome!;
        var money = Settlement.Settle(outcome, stake: 500, rakeBasisPoints: 0);
        Assert.Equal(12_000, money.Collected);
        Assert.Equal([12_000, -6_000, -6_000], money.Seats.Select(seat => seat.Net));
    }

    [Fact]
    public void The_settlement_refuses_what_is_no_money()
    {
        var outcome = Showdown();
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.Settle(outcome, 0, 200));
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.Settle(outcome, 1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.Settle(outcome, 1, 10_001));
        Assert.Throws<OverflowException>(() => Settlement.Settle(outcome, long.MaxValue / 2, 200));
    }

    [Fact]
    public void A_bill_outside_one_to_twelve_stakes_is_a_fault_of_the_rules_and_pays_nothing()
    {
        var seats = Showdown().Seats;
        var overdrawn = new RoundOutcome(RoundEnding.Showdown, 1, 2, null, seats.SetItem(0, seats[0] with { Bill = 13 }));
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(overdrawn, 1, 200));
        var free = new RoundOutcome(RoundEnding.Showdown, 1, 2, null, seats.SetItem(0, seats[0] with { Bill = 0 }));
        Assert.Throws<InvalidOperationException>(() => Settlement.Settle(free, 1, 200));
    }
}
