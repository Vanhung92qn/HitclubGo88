namespace Games.BauCua.Tests;

/// <summary>Settlement against the house, to the coin.</summary>
public sealed class RoundRulesTests
{
    [Fact]
    public void A_worked_round_balances_to_the_coin()
    {
        // Deer shows twice (back 3×), crab once (back 2×), the rest lose.
        var dice = new Dice(Animal.Deer, Animal.Deer, Animal.Crab);
        var bets = new List<PlacedBet>
        {
            new(1, 100, (int)Animal.Deer, 1000),    // wins 3000
            new(2, 100, (int)Animal.Crab, 2000),    // wins 4000
            new(3, 200, (int)Animal.Gourd, 5000),   // loses
            new(4, 200, (int)Animal.Deer, 1000),    // wins 3000
        };

        var outcome = RoundRules.Settle(bets, dice);

        Assert.Equal(9000, outcome.TotalStake);
        Assert.Equal(10000, outcome.TotalReturned);
        Assert.Equal(-1000, outcome.HouseNet);
        Assert.Equal(outcome.TotalStake - outcome.TotalReturned, outcome.HouseNet);
        Assert.Equal([(int)Animal.Deer, (int)Animal.Crab], outcome.WinningGates);

        Assert.Equal(3000, outcome.Bets.Single(bet => bet.BetId == 1).Returned);
        Assert.Equal(4000, outcome.Bets.Single(bet => bet.BetId == 2).Returned);
        Assert.Equal(0, outcome.Bets.Single(bet => bet.BetId == 3).Returned);
        Assert.Equal(3000, outcome.Bets.Single(bet => bet.BetId == 4).Returned);

        var first = outcome.Players.Single(player => player.PlayerId == 100);
        Assert.Equal((3000, 7000, 4000), (first.Stake, first.Returned, first.Net));
        var second = outcome.Players.Single(player => player.PlayerId == 200);
        Assert.Equal((6000, 3000, -3000), (second.Stake, second.Returned, second.Net));
    }

    [Fact]
    public void A_round_nobody_wins_is_all_house()
    {
        var dice = new Dice(Animal.Shrimp, Animal.Shrimp, Animal.Shrimp);
        var bets = new List<PlacedBet> { new(1, 100, (int)Animal.Deer, 1000), new(2, 100, (int)Animal.Gourd, 2000) };

        var outcome = RoundRules.Settle(bets, dice);

        Assert.Equal(3000, outcome.TotalStake);
        Assert.Equal(0, outcome.TotalReturned);
        Assert.Equal(3000, outcome.HouseNet);
    }

    [Fact]
    public void An_empty_round_returns_nothing()
    {
        var outcome = RoundRules.Settle([], new Dice(Animal.Deer, Animal.Gourd, Animal.Rooster));

        Assert.Empty(outcome.Bets);
        Assert.Empty(outcome.Players);
        Assert.Equal(0, outcome.TotalStake);
        Assert.Equal(0, outcome.TotalReturned);
        Assert.Equal(0, outcome.HouseNet);
    }

    [Fact]
    public void Bets_out_of_placement_order_are_rejected()
    {
        var bets = new List<PlacedBet> { new(2, 100, (int)Animal.Deer, 1000), new(1, 100, (int)Animal.Crab, 1000) };
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(bets, new Dice(Animal.Deer, Animal.Deer, Animal.Deer)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_non_positive_amount_is_rejected(long amount)
    {
        var bets = new List<PlacedBet> { new(1, 100, (int)Animal.Deer, amount) };
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(bets, new Dice(Animal.Deer, Animal.Deer, Animal.Deer)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void A_gate_outside_zero_to_five_is_rejected(int gateId)
    {
        var bets = new List<PlacedBet> { new(1, 100, gateId, 1000) };
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(bets, new Dice(Animal.Deer, Animal.Deer, Animal.Deer)));
    }

    [Fact]
    public void MostReturned_is_four_times_the_amount()
    {
        Assert.Equal((Int128)4000, RoundRules.MostReturned((int)Animal.Deer, 1000));
    }

    [Fact]
    public void MostReturned_rejects_an_invalid_gate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.MostReturned(6, 1000));
    }
}
