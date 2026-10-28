namespace Games.RongHo.Tests;

/// <summary>Auto-lose picks the coup that keeps the house the most, then deals it like any other deal of its kind.</summary>
public sealed class AutoLoseTests
{
    [Fact]
    public void It_avoids_the_side_everyone_backed()
    {
        PlacedBet[] bets = [new(1, 10, (int)Gate.Dragon, 50_000), new(2, 20, (int)Gate.DragonRed, 10_000)];

        // Two kinds keep the house everything: the Tiger winning on a black card or on a red one.
        for (var draw = 0; draw < 2; draw++)
        {
            var coup = AutoLose.Worst(bets, new Scripted(draw, 0));
            Assert.Equal(Winner.Tiger, coup.Winner);
            Assert.Equal(60_000, RoundRules.Settle(bets, coup).HouseNet);
        }
    }

    [Fact]
    public void A_heavy_tie_bet_is_never_given_the_tie()
    {
        PlacedBet[] bets = [new(1, 10, (int)Gate.Tie, 1_000_000), new(2, 20, (int)Gate.Tiger, 1_000)];

        var coup = AutoLose.Worst(bets, new Scripted(0, 0));

        Assert.Equal(Winner.Dragon, coup.Winner);
        Assert.Equal(1_001_000, RoundRules.Settle(bets, coup).HouseNet);
    }

    [Fact]
    public void No_other_kind_keeps_the_house_more()
    {
        PlacedBet[] bets =
        [
            new(1, 10, (int)Gate.Dragon, 30_000),
            new(2, 11, (int)Gate.Tiger, 25_000),
            new(3, 12, (int)Gate.TigerBlack, 9_000),
            new(4, 13, (int)Gate.Tie, 2_000),
            new(5, 14, (int)Gate.DragonRed, 4_000),
        ];

        var forced = RoundRules.Settle(bets, AutoLose.Worst(bets, new CryptoRandomSource())).HouseNet;

        foreach (var (coup, _) in Deals.AllWeighted())
        {
            Assert.True(RoundRules.Settle(bets, coup).HouseNet <= forced);
        }
    }

    [Fact]
    public void Ties_between_kinds_are_broken_by_the_source_and_stay_among_the_best()
    {
        // No bets: every kind keeps the house exactly 0, so any of the five may come — whichever the source names.
        var kinds = new HashSet<CoupKind>();
        for (var draw = 0; draw < 5; draw++)
        {
            kinds.Add(AutoLose.Worst([], new Scripted(draw, 0)).Kind);
        }

        Assert.Equal(5, kinds.Count);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void Strikes_leans_by_the_percentage(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));
    }
}
