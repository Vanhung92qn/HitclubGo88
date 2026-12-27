namespace Games.RussianRoulette.Tests;

/// <summary>
/// Settling a round, what a bet request may hold, the admin's auto-lose and the rhythm the client's animation forces
/// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §2, §4, §8.3).
/// </summary>
public sealed class RoundRulesTests
{
    [Fact]
    public void A_round_pays_the_surviving_colour_and_the_live_chamber_and_nothing_else()
    {
        var outcome = Outcome.Of(Entries.Green, 3);
        Assert.Equal(Entries.Red, outcome.Winner);

        var settlement = RoundRules.Settle(
            outcome,
            [
                new PlacedBet(1, Entries.Red, 10_000),
                new PlacedBet(1, 3, 1_000),
                new PlacedBet(2, Entries.Green, 50_000),
                new PlacedBet(3, 4, 5_000),
            ]);

        Assert.Equal(20_000 + 6_000, settlement.ReturnedByPlayer[1]);
        Assert.Equal(0, settlement.ReturnedByPlayer[2]);
        Assert.Equal(0, settlement.ReturnedByPlayer[3]);
        Assert.Equal(66_000, settlement.Staked);
        Assert.Equal(26_000, settlement.Paid);
        Assert.Equal(40_000, settlement.HouseNet);
    }

    [Fact]
    public void Every_bettor_has_a_line_even_when_the_whole_table_loses()
    {
        var outcome = Outcome.Of(Entries.Red, 1);

        var settlement = RoundRules.Settle(outcome, [new PlacedBet(7, Entries.Red, 500), new PlacedBet(8, 1, 500)]);

        Assert.Equal(Entries.Green, outcome.Winner);
        Assert.Equal(0, settlement.ReturnedByPlayer[7]);
        Assert.Equal(3_000, settlement.ReturnedByPlayer[8]);
        Assert.Equal(1_000, settlement.Staked);
    }

    [Fact]
    public void A_round_with_no_bets_settles_to_nothing()
    {
        var settlement = RoundRules.Settle(Outcome.Of(Entries.Green, 6), []);

        Assert.Empty(settlement.ReturnedByPlayer);
        Assert.Equal(0, settlement.Staked);
        Assert.Equal(0, settlement.Paid);
        Assert.Equal(0, settlement.HouseNet);
    }

    [Fact]
    public void The_totals_by_gate_pay_the_same_as_the_bets_themselves()
    {
        List<PlacedBet> bets =
        [
            new PlacedBet(1, Entries.Green, 1_000),
            new PlacedBet(2, Entries.Green, 2_500),
            new PlacedBet(1, 5, 500),
            new PlacedBet(3, 2, 100_000),
        ];
        var totals = RoundRules.TotalsByEntry(bets);

        Assert.Equal(3_500, totals[Entries.IndexOf(Entries.Green)]);
        Assert.Equal(0, totals[Entries.IndexOf(Entries.Red)]);
        Assert.Equal(100_000, totals[Entries.IndexOf(2)]);
        foreach (var outcome in Outcome.All)
        {
            Assert.Equal(RoundRules.Settle(outcome, bets).Paid, RoundRules.PaidOn(totals, outcome));
        }
    }

    [Fact]
    public void A_stake_outside_the_gate_limit_is_not_settled_silently()
    {
        var outcome = Outcome.Of(Entries.Green, 2);

        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.ReturnOf(new PlacedBet(1, Entries.Green, 0), outcome));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RoundRules.ReturnOf(new PlacedBet(1, Entries.Green, BetAdmission.MostPerGate + BetAdmission.Step), outcome));
    }

    [Fact]
    public void A_request_goes_in_when_every_stake_is_a_whole_chip_within_the_gates_limit()
    {
        var empty = new long[Entries.All.Count];

        Assert.Null(BetAdmission.Check([new BetStake(Entries.Green, 500)], empty));
        Assert.Null(BetAdmission.Check([new BetStake(Entries.Green, 500), new BetStake(6, 100_000_000)], empty));
        Assert.Null(BetAdmission.Check([.. Entries.All.Select(entry => new BetStake(entry, 1_000))], empty));
    }

    [Fact]
    public void A_stake_under_the_smallest_chip_is_refused()
    {
        var empty = new long[Entries.All.Count];

        Assert.Equal(BetRefusal.BelowMinimum, BetAdmission.Check([new BetStake(Entries.Red, 100)], empty));
        Assert.Equal(BetRefusal.BelowMinimum, BetAdmission.Check([new BetStake(Entries.Red, 499)], empty));
    }

    [Fact]
    public void A_gate_already_at_its_limit_takes_no_more()
    {
        var holding = new long[Entries.All.Count];
        holding[Entries.IndexOf(3)] = BetAdmission.MostPerGate - 500;

        Assert.Null(BetAdmission.Check([new BetStake(3, 500)], holding));
        Assert.Equal(BetRefusal.OverLimit, BetAdmission.Check([new BetStake(3, 1_000)], holding));
        Assert.Null(BetAdmission.Check([new BetStake(3, 500), new BetStake(4, 100_000_000)], holding));
        Assert.Equal(BetRefusal.OverLimit, BetAdmission.Check([new BetStake(3, 1_000), new BetStake(4, 500)], holding));
    }

    [Theory]
    [InlineData(0, 500)]
    [InlineData(7, 500)]
    [InlineData(Entries.Green, 750)]
    [InlineData(Entries.Green, 100_000_500)]
    public void A_request_the_clients_chips_could_not_have_sent_is_refused_as_malformed(int entry, long amount)
    {
        var empty = new long[Entries.All.Count];

        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([new BetStake(entry, amount)], empty));
    }

    [Fact]
    public void An_empty_request_or_one_naming_a_gate_twice_is_refused_as_malformed()
    {
        var empty = new long[Entries.All.Count];

        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([], empty));
        Assert.Equal(
            BetRefusal.Malformed,
            BetAdmission.Check([new BetStake(Entries.Green, 500), new BetStake(Entries.Green, 500)], empty));
    }

    [Fact]
    public void Auto_lose_picks_an_outcome_that_pays_the_least()
    {
        // Red and chamber 3 are loaded; the house keeps most where neither wins.
        List<PlacedBet> bets = [new PlacedBet(1, Entries.Red, 1_000_000), new PlacedBet(2, 3, 1_000_000)];

        var worst = AutoLose.Worst(bets);

        Assert.All(worst, outcome => Assert.Equal(Entries.Green, outcome.Winner));
        Assert.All(worst, outcome => Assert.NotEqual(3, outcome.Chamber));
        Assert.Equal(0, RoundRules.PaidOn(RoundRules.TotalsByEntry(bets), worst[0]));
    }

    [Fact]
    public void Auto_lose_lists_every_tie_and_draws_one_of_them()
    {
        // Nothing on the table: all twelve outcomes pay nothing, so none of them is forced.
        var worst = AutoLose.Worst([]);
        Assert.Equal(Outcome.All.Count, worst.Count);

        var source = new ScriptedSource(0, 11);
        Assert.Equal(worst[0], AutoLose.Worst([], source));
        Assert.Equal(worst[11], AutoLose.Worst([], source));
        Assert.All(source.Bounds, bound => Assert.Equal(12, bound));
    }

    [Fact]
    public void Auto_lose_still_has_to_pay_when_every_outcome_pays()
    {
        // One coin on each gate: whatever happens, a colour and a chamber win, so the least is not zero.
        List<PlacedBet> bets = [.. Entries.All.Select(entry => new PlacedBet(1, entry, 500))];

        var worst = AutoLose.Worst(bets);

        Assert.Equal(Outcome.All.Count, worst.Count);
        Assert.Equal(4_000, RoundRules.PaidOn(RoundRules.TotalsByEntry(bets), worst[0]));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void Auto_lose_strikes_on_the_standing_percentage(int percent, int roll, bool expected)
    {
        Assert.Equal(expected, AutoLose.Strikes(percent, roll));
    }

    [Fact]
    public void The_round_takes_bets_for_seventeen_seconds_and_settles_at_twenty()
    {
        var schedule = RoundSchedule.Game;

        Assert.Equal(TimeSpan.FromSeconds(17), schedule.Closes);
        Assert.Equal(TimeSpan.FromSeconds(20), schedule.Settles);
        Assert.Equal(TimeSpan.FromSeconds(3), schedule.Denies);
    }

    [Theory]
    [InlineData(1, 28_000, 35_000)]
    [InlineData(2, 32_000, 39_000)]
    [InlineData(3, 36_000, 43_000)]
    [InlineData(4, 40_000, 47_000)]
    [InlineData(5, 44_500, 51_500)]
    [InlineData(6, 48_500, 55_500)]
    public void The_show_lasts_exactly_as_long_as_the_clients_animation(int chamber, int plain, int popped)
    {
        // T661/RRConfig.ts:27-28: a player who subscribes mid-show works out where it is from these, so the server may not round
        // them off.
        Assert.Equal(TimeSpan.FromMilliseconds(plain), RoundSchedule.ShowsFor(chamber, jackpot: false));
        Assert.Equal(TimeSpan.FromMilliseconds(popped), RoundSchedule.ShowsFor(chamber, jackpot: true));
        Assert.Equal(TimeSpan.FromMilliseconds(popped - plain), TimeSpan.FromSeconds(7));
        Assert.Equal(
            RoundSchedule.Game.Settles + TimeSpan.FromMilliseconds(plain),
            RoundSchedule.Game.EndsFor(chamber, jackpot: false));
    }

    [Fact]
    public void A_round_runs_between_48_and_75_and_a_half_seconds()
    {
        var lengths = Outcome.All
            .SelectMany(outcome => new[] { RoundSchedule.Game.EndsFor(outcome.Chamber, false), RoundSchedule.Game.EndsFor(outcome.Chamber, true) })
            .ToList();

        Assert.Equal(TimeSpan.FromSeconds(48), lengths.Min());
        Assert.Equal(TimeSpan.FromSeconds(75.5), lengths.Max());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(10)]
    public void A_show_for_something_that_is_not_a_chamber_is_refused(int chamber)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundSchedule.ShowsFor(chamber, jackpot: false));
    }

    [Fact]
    public void A_schedule_that_settles_before_it_closes_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new RoundSchedule(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(17)));
        Assert.Throws<ArgumentException>(() => new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(20)));
    }
}
