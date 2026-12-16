namespace Games.BauCua.Tests.Bonus;

/// <summary>
/// A round settled under its bonus cells (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8): each bet paid by the cell-aware paytable, the
/// round still balancing to the coin; the admin's "auto thua" choosing the dice with the cells known (§8.3); and the limits checked at
/// the version's highest return (§8.2).
/// </summary>
public sealed class BonusSettlementTests
{
    [Fact]
    public void A_bet_on_a_cell_shown_its_count_gets_back_one_plus_the_profit_times_its_stake()
    {
        var dice = new Dice(Animal.Fish, Animal.Fish, Animal.Deer);
        PlacedBet[] bets =
        [
            new(1, 100, (int)Animal.Fish, 10_000),   // the cell: 2 fish shown, ×10 ⇒ 11 × 10,000
            new(2, 100, (int)Animal.Deer, 5_000),    // classic: 1 deer ⇒ 2 × 5,000
            new(3, 200, (int)Animal.Crab, 7_000),    // lost
        ];

        var outcome = RoundRules.Settle(bets, dice, [new BonusCell(Animal.Fish, 2, 10)]);

        Assert.Equal([110_000L, 10_000L, 0L], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(22_000, outcome.TotalStake);
        Assert.Equal(120_000, outcome.TotalReturned);
        Assert.Equal(-98_000, outcome.HouseNet);
        Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(player => player.Returned));
    }

    [Fact]
    public void The_classic_settlement_is_the_settlement_without_cells()
    {
        PlacedBet[] bets = [new(1, 100, (int)Animal.Fish, 10_000), new(2, 100, (int)Animal.Deer, 5_000)];
        foreach (var dice in BonusFixtures.AllRolls())
        {
            Assert.Equal(RoundRules.Settle(bets, dice).Bets, RoundRules.Settle(bets, dice, []).Bets);
        }
    }

    [Fact]
    public void Auto_lose_with_the_cell_known_keeps_the_house_the_most_under_the_cell()
    {
        // A heavy bet on the cell's gate: under the cell, two gourds would cost the house 101 × the stake.
        PlacedBet[] bets = [new(1, 100, (int)Animal.Gourd, 1_000_000), new(2, 200, (int)Animal.Crab, 10_000)];
        BonusCell[] cells = [new(Animal.Gourd, 2, 100)];

        var dice = AutoLose.Worst(bets, cells, new Pick(0));
        var best = RoundRules.Settle(bets, dice, cells).HouseNet;

        Assert.Equal(1_010_000, best);
        foreach (var other in BonusFixtures.AllRolls())
        {
            Assert.True(RoundRules.Settle(bets, other, cells).HouseNet <= best);
        }
    }

    [Fact]
    public void Auto_lose_counts_the_cell_where_it_changes_the_choice()
    {
        // 1,000 on each gate: classically every triple keeps the house 2,000 — six results tie, the crab triple among them. A crab cell
        // of three dice at ×200 makes that one cost the house 195,000: judged under the cell, it is never chosen.
        PlacedBet[] bets = [.. Gates.All.Select((animal, i) => new PlacedBet(i + 1, 100 + i, (int)animal, 1_000))];
        BonusCell[] cells = [new(Animal.Crab, 3, 200)];
        var crabs = new Dice(Animal.Crab, Animal.Crab, Animal.Crab);

        // Without the cell the tie-break can land on the crab triple (the 5th of the six ties, Crab = 4): the cell is what avoids it.
        Assert.Equal(crabs, AutoLose.Worst(bets, new Pick(4)));
        Assert.Equal(-195_000, RoundRules.Settle(bets, crabs, cells).HouseNet);
        for (var i = 0; i < 30; i++)
        {
            var dice = AutoLose.Worst(bets, cells, new Pick(i));
            Assert.NotEqual(crabs, dice);
            Assert.Equal(2_000, RoundRules.Settle(bets, dice, cells).HouseNet);
        }
    }

    [Fact]
    public void A_limit_is_checked_at_the_versions_highest_return()
    {
        long[] hundredMillion = [.. Enumerable.Repeat(100_000_000L, Gates.Count)];
        Assert.Equal(201, new GateLimits(hundredMillion, 201).HighestReturn);
        Assert.Equal(4, GateLimits.Default.HighestReturn);

        // Safe at 4 × the limit, not at 201 ×.
        long[] large = [.. Enumerable.Repeat(100_000_000_000_000L, Gates.Count)];
        _ = new GateLimits(large);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits(large, 201));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits(hundredMillion, 3));
    }

    private sealed class Pick(int index) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => index % exclusiveMax;
    }
}
