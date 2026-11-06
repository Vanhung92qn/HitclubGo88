using Platform.Core.Ledger;

namespace Games.SunRong.Tests;

/// <summary>A round settles every bet against the colour the wheel stopped on, in whole coins, balancing to the coin.</summary>
public sealed class RoundRulesTests
{
    [Fact]
    public void Only_the_stop_colour_returns_and_it_returns_its_odds_times_the_stake()
    {
        foreach (var stop in Gems.All)
        {
            var bets = Gems.All.Select((gem, index) => new PlacedBet(index + 1, 10, gem, 1_000)).ToList();

            var outcome = RoundRules.Settle(bets, stop);

            Assert.Equal(stop, outcome.Stop);
            foreach (var result in outcome.Bets)
            {
                Assert.Equal(result.Gem == stop ? 1_000L * Paytable.ReturnMultiple(stop) : 0, result.Returned);
            }

            Assert.Equal(7_000, outcome.TotalStake);
            Assert.Equal(1_000L * Paytable.ReturnMultiple(stop), outcome.TotalReturned);
            Assert.Equal(outcome.TotalStake - outcome.TotalReturned, outcome.HouseNet);
        }
    }

    [Fact]
    public void Players_are_summed_and_listed_by_id()
    {
        PlacedBet[] bets =
        [
            new(1, 20, Gem.White, 10_000),
            new(2, 10, Gem.Red, 5_000),
            new(3, 20, Gem.White, 30_000),
            new(4, 20, Gem.Green, 1_000),
        ];

        var outcome = RoundRules.Settle(bets, Gem.White);

        PlayerOutcome[] players = [new(10, 5_000, 0), new(20, 41_000, 80_000)];
        Assert.Equal(players, outcome.Players);
        Assert.Equal(39_000, outcome.Players[1].Net);
        Assert.Equal(46_000 - 80_000, outcome.HouseNet);
    }

    [Fact]
    public void A_round_with_no_bets_keeps_and_pays_nothing()
    {
        var outcome = RoundRules.Settle([], Gem.Green);

        Assert.Empty(outcome.Bets);
        Assert.Empty(outcome.Players);
        Assert.Equal(0, outcome.HouseNet);
    }

    [Fact]
    public void Bets_out_of_placement_order_are_refused()
    {
        Assert.Throws<ArgumentException>(() =>
            RoundRules.Settle([new(2, 10, Gem.Red, 1_000), new(1, 10, Gem.Red, 1_000)], Gem.Red));
        Assert.Throws<ArgumentException>(() =>
            RoundRules.Settle([new(1, 10, Gem.Red, 1_000), new(1, 11, Gem.Red, 1_000)], Gem.Red));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(MoneyLimits.MaxAbsoluteAmount + 1)]
    public void An_amount_out_of_range_is_refused(long amount)
    {
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, 10, Gem.Red, amount)], Gem.Red));
    }

    [Fact]
    public void An_undefined_colour_is_refused()
    {
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, 10, (Gem)0, 1_000)], Gem.Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Settle([], (Gem)8));
    }

    [Fact]
    public void A_return_past_the_javascript_safe_range_is_refused_not_rounded()
    {
        var safe = MoneyLimits.MaxAbsoluteAmount / 2;

        Assert.Equal(safe * 2, RoundRules.Settle([new(1, 10, Gem.White, safe)], Gem.White).TotalReturned);
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, 10, Gem.White, safe + 1)], Gem.White));
    }

    [Fact]
    public void The_most_a_bet_returns_is_its_colours_odds()
    {
        Assert.Equal((Int128)36 * 100_000_000, RoundRules.MostReturned(Gem.Yellow, 100_000_000));
        Assert.Equal((Int128)2 * 5_000, RoundRules.MostReturned(Gem.White, 5_000));
    }
}
