namespace Games.TamHoa.Tests;

/// <summary>Settlement, what a request may add, auto-lose and the rhythm (docs/cong/go88/HOP-DONG-TAM-HOA.md §2, §4, §5, §8.3).</summary>
public sealed class RoundRulesTests
{
    [Fact]
    public void A_settlement_pays_each_player_what_their_bets_on_the_result_return()
    {
        PlacedBet[] bets =
        [
            new(1, 1, 10_000), new(1, 2, 5_000),
            new(2, 2, 99_999_000), new(2, 2, 1_000),
            new(3, 3, 50_000),
        ];

        var settlement = RoundRules.Settle(2, bets);

        Assert.Equal(14_700, settlement.ReturnedByPlayer[1]);
        Assert.Equal(294_000_000, settlement.ReturnedByPlayer[2]);
        Assert.Equal(0, settlement.ReturnedByPlayer[3]);
        Assert.Equal(100_065_000, settlement.Staked);
        Assert.Equal(14_700 + 294_000_000, settlement.Paid);
        Assert.Equal(settlement.Staked - settlement.Paid, settlement.HouseNet);
    }

    [Fact]
    public void Even_stakes_on_the_three_gates_always_lose_two_in_a_hundred()
    {
        PlacedBet[] bets = [new(1, 1, 100_000), new(1, 2, 100_000), new(1, 3, 100_000)];

        Assert.All(Wheel.All, result => Assert.Equal(294_000, RoundRules.Settle(result, bets).ReturnedByPlayer[1]));
    }

    [Fact]
    public void A_settlement_with_no_bets_pays_nothing()
    {
        var settlement = RoundRules.Settle(1, []);

        Assert.Empty(settlement.ReturnedByPlayer);
        Assert.Equal((0, 0), (settlement.Staked, settlement.Paid));
    }

    [Theory]
    [InlineData(1, 1_000, null)]
    [InlineData(3, 100_000_000, null)]
    [InlineData(2, 999, BetRefusal.BelowMinimum)]
    [InlineData(2, 500, BetRefusal.BelowMinimum)]
    [InlineData(2, 1_500, BetRefusal.Malformed)]
    [InlineData(2, 10_001, BetRefusal.Malformed)]
    [InlineData(0, 1_000, BetRefusal.Malformed)]
    [InlineData(4, 1_000, BetRefusal.Malformed)]
    [InlineData(1, 0, BetRefusal.Malformed)]
    [InlineData(1, 100_001_000, BetRefusal.Malformed)]
    public void One_stake_is_taken_from_1_000_in_steps_of_1_000_on_gates_1_to_3(int gate, long amount, BetRefusal? refusal)
    {
        Assert.Equal(refusal, BetAdmission.Check([new BetStake(gate, amount)], [0, 0, 0]));
    }

    [Fact]
    public void A_gate_holds_at_most_100_million_per_player_per_round()
    {
        Assert.Null(BetAdmission.Check([new BetStake(2, 1_000)], [0, 99_999_000, 0]));
        Assert.Equal(BetRefusal.OverLimit, BetAdmission.Check([new BetStake(2, 2_000)], [0, 99_999_000, 0]));
        Assert.Null(BetAdmission.Check([new BetStake(1, 100_000_000)], [0, 100_000_000, 100_000_000]));
    }

    [Fact]
    public void A_request_of_several_gates_is_taken_or_refused_whole()
    {
        Assert.Null(BetAdmission.Check([new(1, 1_000), new(2, 5_000), new(3, 10_000)], [0, 0, 0]));
        Assert.Equal(BetRefusal.OverLimit, BetAdmission.Check([new(1, 1_000), new(3, 10_000)], [0, 0, 99_995_000]));
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([new(1, 1_000), new(1, 5_000)], [0, 0, 0]));
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([], [0, 0, 0]));
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([new(1, 1_000), new(2, 1_000), new(3, 1_000), new(1, 1_000)], [0, 0, 0]));
    }

    [Fact]
    public void Auto_lose_picks_the_results_the_house_keeps_most_on()
    {
        // 10,000 on red, 1,000 on green, nothing on blue: blue pays nothing.
        PlacedBet[] bets = [new(1, 1, 10_000), new(2, 2, 1_000)];
        Assert.Equal([3], AutoLose.Worst(bets));

        // Every gate held: the least held loses the least.
        PlacedBet[] all = [new(1, 1, 10_000), new(1, 2, 3_000), new(2, 3, 5_000)];
        Assert.Equal([2], AutoLose.Worst(all));
    }

    [Fact]
    public void Auto_lose_draws_evenly_among_results_that_keep_as_much()
    {
        // No bets: every result keeps 0; one bet on blue: red and green keep it all.
        Assert.Equal([1, 2, 3], AutoLose.Worst([]));
        PlacedBet[] blue = [new(1, 3, 1_000)];
        Assert.Equal([1, 2], AutoLose.Worst(blue));

        var source = new ScriptedSource(1);
        Assert.Equal(2, AutoLose.Worst(blue, source));
        Assert.Equal([2], source.Bounds);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void Auto_lose_strikes_when_the_roll_is_under_the_percentage(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));
    }

    [Fact]
    public void The_round_follows_the_clients_defaults_15_5_and_28_seconds()
    {
        // T053/DWController.ts:114 (timeForBet 15), :115 (timeForDeny 5), :129 (timePayOut 28).
        var schedule = RoundSchedule.Game;

        Assert.Equal(TimeSpan.FromSeconds(15), schedule.Settles);
        Assert.Equal(TimeSpan.FromSeconds(5), schedule.Denies);
        Assert.Equal(TimeSpan.FromSeconds(28), schedule.Shows);
        Assert.Equal(TimeSpan.FromSeconds(10), schedule.Closes);
        Assert.Equal(TimeSpan.FromSeconds(43), schedule.Ends);
    }

    [Fact]
    public void A_schedule_closes_settles_and_ends_in_order()
    {
        Assert.Throws<ArgumentException>(() => new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)));
        Assert.Throws<ArgumentException>(() => new RoundSchedule(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)));
        Assert.Throws<ArgumentException>(() => new RoundSchedule(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)));
    }
}
