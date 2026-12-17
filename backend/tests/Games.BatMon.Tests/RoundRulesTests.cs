namespace Games.BatMon.Tests;

/// <summary>Settlement, bet admission, the auto-lose lever and the round's rhythm (docs/cong/go88/HOP-DONG-BAT-MON.md §4, §5, §8).</summary>
public sealed class RoundRulesTests
{
    [Fact]
    public void A_settlement_returns_each_stake_times_its_multiplier_and_lists_every_bettor()
    {
        var outcome = Outcome.Of([2, 2, 5, 0]);
        var bonus = BonusCells.Of([2, 3, 5, 1]);
        PlacedBet[] bets =
        [
            new(10, 2, 1_000),   // two wheels, one on its X2: 1 + 2 + 1 = 4
            new(10, 7, 5_000),   // nothing
            new(20, 5, 10_000),  // one wheel on its X2: 1 + 2 = 3
            new(30, 6, 50_000),  // nothing: an entry of 0
        ];

        var settlement = RoundRules.Settle(outcome, bonus, bets);

        Assert.Equal(4_000, settlement.ReturnedByPlayer[10]);
        Assert.Equal(30_000, settlement.ReturnedByPlayer[20]);
        Assert.Equal(0, settlement.ReturnedByPlayer[30]);
        Assert.Equal(66_000, settlement.Staked);
        Assert.Equal(34_000, settlement.Paid);
        Assert.Equal(32_000, settlement.HouseNet);
    }

    [Theory]
    [InlineData(0, 999, BetRefusal.BelowMinimum)]
    [InlineData(0, 1_000, null)]
    [InlineData(0, 100_000_000, null)]
    [InlineData(0, 100_000_001, BetRefusal.Malformed)]
    [InlineData(8, 1_000, BetRefusal.Malformed)]
    [InlineData(-1, 1_000, BetRefusal.Malformed)]
    [InlineData(0, 0, BetRefusal.Malformed)]
    public void One_stake_is_taken_from_the_least_chip_to_the_gate_limit(int gate, long amount, BetRefusal? expected)
    {
        Assert.Equal(expected, BetAdmission.Check([new BetStake(gate, amount)], new long[8]));
    }

    [Fact]
    public void A_request_is_refused_whole_when_one_gate_would_go_over_its_limit_or_a_gate_is_named_twice()
    {
        var holding = new long[8];
        holding[3] = 99_999_000;

        Assert.Null(BetAdmission.Check([new BetStake(3, 1_000), new BetStake(4, 1_000)], holding));
        Assert.Equal(BetRefusal.OverLimit, BetAdmission.Check([new BetStake(4, 1_000), new BetStake(3, 2_000)], holding));
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([new BetStake(4, 1_000), new BetStake(4, 1_000)], holding));
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([], holding));
        Assert.Equal(BetRefusal.BelowMinimum, BetAdmission.Check([new BetStake(4, 1_000), new BetStake(5, 500)], holding));
    }

    [Fact]
    public void Auto_lose_keeps_the_most_for_the_house_given_the_X2_cells_over_every_fair_outcome()
    {
        var bonus = BonusCells.Of([0, 1, 2, 3]);
        PlacedBet[] bets = [new(1, 0, 50_000), new(2, 1, 20_000), new(3, 2, 1_000), new(3, 7, 1_000)];

        var worst = AutoLose.Worst(bets, bonus);

        // Scored apart, by the settlement itself, over the fair outcomes.
        var best = Outcome.Normal.Max(outcome => RoundRules.Settle(outcome, bonus, bets).HouseNet);
        var expected = Outcome.Normal.Where(outcome => RoundRules.Settle(outcome, bonus, bets).HouseNet == best).ToList();
        Assert.Equal(expected, worst);
        Assert.All(worst, outcome => Assert.False(outcome.IsJackpotPattern));
        Assert.All(worst, outcome => Assert.Equal(0, outcome.HitsOn(0)));
    }

    [Fact]
    public void Auto_lose_draws_evenly_among_the_outcomes_that_tie()
    {
        var bonus = BonusCells.Of([0, 0, 0, 0]);

        // No bet: every fair outcome keeps the same, so the lever is as fair as a fair round.
        Assert.Equal(Outcome.NormalCount, AutoLose.Worst([], bonus).Count);

        var tied = AutoLose.Worst([new PlacedBet(1, 0, 1_000)], bonus);
        Assert.Equal(7 * 7 * 7 * 7 - 7, tied.Count);
        var source = new ScriptedSource(tied.Count - 1);
        Assert.Equal(tied[^1], AutoLose.Worst([new PlacedBet(1, 0, 1_000)], bonus, source));
        Assert.Equal(1, source.Asked);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void Auto_lose_strikes_on_a_roll_below_the_percentage(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));
    }

    [Fact]
    public void The_round_closes_at_22_s_settles_at_25_s_and_ends_at_43_s_a_pop_adding_5_s()
    {
        var schedule = RoundSchedule.Game;

        Assert.Equal(TimeSpan.FromSeconds(22), schedule.Closes);
        Assert.Equal(TimeSpan.FromSeconds(25), schedule.Settles);
        Assert.Equal(TimeSpan.FromSeconds(43), schedule.Ends);
        Assert.Equal(TimeSpan.FromSeconds(18), schedule.Shows);
        Assert.Equal(TimeSpan.FromSeconds(5), schedule.JackpotExtra);
        Assert.Throws<ArgumentException>(() => new RoundSchedule(TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(43), TimeSpan.Zero));
    }
}
