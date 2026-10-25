namespace Games.BauCua.Tests;

/// <summary>
/// Admin "auto thua" for Bầu Cua (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): the forced result keeps the house the most
/// (<see cref="AutoLose.Worst"/>), so whoever staked heavily loses.
/// </summary>
public sealed class AutoLoseTests
{
    [Fact]
    public void It_avoids_the_only_gate_anyone_backed_so_the_house_keeps_everything()
    {
        var bets = new List<PlacedBet> { new(1, 100, (int)Animal.Deer, 1_000_000), new(2, 100, (int)Animal.Deer, 500_000) };

        var dice = AutoLose.Worst(bets, Pick.First);

        Assert.Equal(0, dice.CountOf(Animal.Deer));   // no deer → the deer bets lose
        var outcome = RoundRules.Settle(bets, dice);
        Assert.Equal(1_500_000, outcome.HouseNet);    // the house keeps every staked coin
        Assert.Equal(outcome.TotalStake, outcome.HouseNet);
    }

    [Fact]
    public void A_gate_nobody_backed_wins_at_no_cost_to_the_house()
    {
        var bets = new List<PlacedBet> { new(1, 100, (int)Animal.Deer, 10_000), new(2, 100, (int)Animal.Gourd, 10_000) };

        var dice = AutoLose.Worst(bets, Pick.First);

        Assert.Equal(20_000, RoundRules.Settle(bets, dice).HouseNet); // some unbacked animal wins; nobody is paid
    }

    [Fact]
    public void No_other_result_keeps_the_house_more()
    {
        var bets = new List<PlacedBet>
        {
            new(1, 100, (int)Animal.Deer, 300_000),
            new(2, 100, (int)Animal.Gourd, 100_000),
            new(3, 200, (int)Animal.Rooster, 50_000),
            new(4, 200, (int)Animal.Fish, 900_000),
            new(5, 300, (int)Animal.Crab, 20_000),
        };

        var best = RoundRules.Settle(bets, AutoLose.Worst(bets, Pick.First)).HouseNet;

        for (var a = 0; a < Gates.Count; a++)
        {
            for (var b = a; b < Gates.Count; b++)
            {
                for (var c = b; c < Gates.Count; c++)
                {
                    Assert.True(RoundRules.Settle(bets, new Dice((Animal)a, (Animal)b, (Animal)c)).HouseNet <= best);
                }
            }
        }
    }

    [Fact]
    public void The_tie_break_stays_within_the_best_results()
    {
        var bets = new List<PlacedBet> { new(1, 100, (int)Animal.Deer, 10_000) };
        var best = RoundRules.Settle(bets, AutoLose.Worst(bets, Pick.First)).HouseNet;

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(best, RoundRules.Settle(bets, AutoLose.Worst(bets, new Pick(i))).HouseNet);
        }
    }

    private sealed class Pick(int index) : IRandomSource
    {
        public static Pick First { get; } = new(0);

        public int NextBelow(int exclusiveMax) => index % exclusiveMax;
    }
}
