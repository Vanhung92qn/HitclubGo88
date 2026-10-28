namespace Games.RongHo.Tests;

/// <summary>Settling a round against the house, to the coin.</summary>
public sealed class RoundRulesTests
{
    [Fact]
    public void A_worked_round_balances_to_the_coin()
    {
        // The Dragon wins on a black king.
        var coup = new Coup(Card.FromWire("ks"), Card.FromWire("9h"));
        PlacedBet[] bets =
        [
            new(1, 10, (int)Gate.Dragon, 5_000),       // wins 2x: 10,000
            new(2, 10, (int)Gate.DragonBlack, 1_000),  // wins 4x: 4,000
            new(3, 20, (int)Gate.Tiger, 50_000),       // loses
            new(4, 20, (int)Gate.Tie, 10_000),         // loses
            new(5, 30, (int)Gate.DragonRed, 2_000),    // loses: the Dragon's card is black
        ];

        var outcome = RoundRules.Settle(bets, coup);

        Assert.Equal([1, 4], outcome.WinningGates);
        Assert.Equal([10_000L, 4_000L, 0L, 0L, 0L], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(68_000, outcome.TotalStake);
        Assert.Equal(14_000, outcome.TotalReturned);
        Assert.Equal(54_000, outcome.HouseNet);
        Assert.Equal(
            [new PlayerOutcome(10, 6_000, 14_000), new PlayerOutcome(20, 60_000, 0), new PlayerOutcome(30, 2_000, 0)],
            outcome.Players);
        Assert.Equal(outcome.HouseNet, -outcome.Players.Sum(player => player.Net));
    }

    [Fact]
    public void A_tie_refunds_every_other_gate_and_pays_the_tie_tenfold()
    {
        var coup = new Coup(Card.FromWire("qd"), Card.FromWire("qc"));
        PlacedBet[] bets =
        [
            new(1, 10, (int)Gate.Dragon, 5_000),
            new(2, 10, (int)Gate.TigerRed, 3_000),
            new(3, 20, (int)Gate.Tie, 1_000),
        ];

        var outcome = RoundRules.Settle(bets, coup);

        Assert.Equal([3], outcome.WinningGates);
        Assert.Equal([5_000L, 3_000L, 10_000L], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(-9_000, outcome.HouseNet);
        Assert.Equal([new PlayerOutcome(10, 8_000, 8_000), new PlayerOutcome(20, 1_000, 10_000)], outcome.Players);
    }

    [Fact]
    public void An_empty_round_returns_nothing()
    {
        var outcome = RoundRules.Settle([], new Coup(Card.FromWire("as"), Card.FromWire("2s")));
        Assert.Empty(outcome.Bets);
        Assert.Empty(outcome.Players);
        Assert.Equal(0, outcome.HouseNet);
        Assert.Equal([2, 5], outcome.WinningGates);
    }

    [Fact]
    public void Bets_out_of_placement_order_are_rejected()
    {
        var coup = new Coup(Card.FromWire("as"), Card.FromWire("2s"));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(2, 10, 1, 1_000), new(1, 10, 1, 1_000)], coup));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, 10, 1, 1_000), new(1, 10, 2, 1_000)], coup));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    public void A_non_positive_amount_is_rejected(long amount)
    {
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, 10, 1, amount)], new Coup(Card.FromWire("as"), Card.FromWire("2s"))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void A_gate_outside_one_to_seven_is_rejected(int gateId)
    {
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, 10, gateId, 1_000)], new Coup(Card.FromWire("as"), Card.FromWire("2s"))));
    }

    [Fact]
    public void MostReturned_is_the_gates_best_odds_times_the_amount()
    {
        Assert.Equal((Int128)20_000, RoundRules.MostReturned((int)Gate.Dragon, 10_000));
        Assert.Equal((Int128)20_000, RoundRules.MostReturned((int)Gate.Tiger, 10_000));
        Assert.Equal((Int128)100_000, RoundRules.MostReturned((int)Gate.Tie, 10_000));
        foreach (var colour in new[] { Gate.DragonBlack, Gate.TigerBlack, Gate.DragonRed, Gate.TigerRed })
        {
            Assert.Equal((Int128)40_000, RoundRules.MostReturned((int)colour, 10_000));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.MostReturned(0, 10_000));
    }

    /// <summary>MostReturned is a true bound: no coup returns more on any gate.</summary>
    [Fact]
    public void No_coup_returns_more_than_MostReturned()
    {
        foreach (var (coup, _) in Deals.AllWeighted())
        {
            foreach (var gate in Gates.All)
            {
                Assert.True(Paytable.ReturnMultiple(gate, coup) <= RoundRules.MostReturned((int)gate, 1));
            }
        }
    }
}
