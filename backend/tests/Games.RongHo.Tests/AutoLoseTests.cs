namespace Games.RongHo.Tests;

/// <summary>Auto-lose picks the coup that keeps the house the most, then deals it like any other deal of its kind.</summary>
public sealed class AutoLoseTests
{
    [Fact]
    public void It_avoids_the_side_everyone_backed()
    {
        PlacedBet[] bets = [new(1, 10, (int)Gate.Dragon, 50_000), new(2, 20, (int)Gate.DragonRed, 10_000)];

        // Two kinds keep the house everything: the Tiger winning on a black card or on a red one — 79,872 deals between them.
        foreach (var draw in new[] { 0, 39_935, 39_936, 79_871 })
        {
            var coup = AutoLose.Worst(bets, new Scripted(draw));
            Assert.Equal(Winner.Tiger, coup.Winner);
            Assert.Equal(60_000, RoundRules.Settle(bets, coup).HouseNet);
        }
    }

    [Fact]
    public void A_heavy_tie_bet_is_never_given_the_tie()
    {
        PlacedBet[] bets = [new(1, 10, (int)Gate.Tie, 1_000_000), new(2, 20, (int)Gate.Tiger, 1_000)];

        var coup = AutoLose.Worst(bets, new Scripted(0));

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

    /// <summary>
    /// No bets: every kind keeps the house exactly 0, and the forced deal is one draw over EVERY deal of the shoe — each kind as
    /// wide as the shoe deals it: the tie only its 12,896 of the 172,640, as a plain deal (not one kind in five).
    /// </summary>
    [Fact]
    public void Ties_between_kinds_draw_over_every_deal_of_them_each_kind_as_often_as_the_shoe_deals_it()
    {
        Assert.Equal(CoupKind.DragonBlack, AutoLose.Worst([], new Scripted(0)).Kind);
        Assert.Equal(CoupKind.DragonRed, AutoLose.Worst([], new Scripted(39_936)).Kind);
        Assert.Equal(CoupKind.TigerRed, AutoLose.Worst([], new Scripted(172_640 - 12_896 - 1)).Kind);
        Assert.Equal(CoupKind.Tie, AutoLose.Worst([], new Scripted(172_640 - 12_896)).Kind);
        Assert.Equal(CoupKind.Tie, AutoLose.Worst([], new Scripted(172_640 - 1)).Kind);
        Assert.Throws<InvalidOperationException>(() => AutoLose.Worst([], new Scripted(172_640)));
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
