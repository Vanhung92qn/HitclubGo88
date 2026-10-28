namespace Games.RongHo.Tests;

/// <summary>
/// A round that pops the jackpot (docs/THIET-KE-RONG-HO.md §8, the owner's Q5): a pair its side wins, drawn over every such
/// pair of the shoe, and five gems of the gate's colour — gold Rồng, purple Hổ, green Hòa; black and red never pop.
/// </summary>
public sealed class JackpotPatternTests
{
    public static TheoryData<Gate, Winner> Sides => new()
    {
        { Gate.Dragon, Winner.Dragon },
        { Gate.Tiger, Winner.Tiger },
        { Gate.Tie, Winner.Tie },
    };

    [Theory]
    [MemberData(nameof(Sides))]
    public void A_pop_deals_a_pair_its_side_wins_across_every_deal_of_that_side(Gate gate, Winner side)
    {
        var deals = gate == Gate.Tie
            ? Shoe.DealsOf(CoupKind.Tie)
            : Shoe.DealsOf(side == Winner.Dragon ? CoupKind.DragonBlack : CoupKind.TigerBlack)
              + Shoe.DealsOf(side == Winner.Dragon ? CoupKind.DragonRed : CoupKind.TigerRed);
        var checkedDraws = 0;
        for (var draw = 0; draw < deals; draw += 997)
        {
            Assert.Equal(side, JackpotPattern.DealFor(gate, new Scripted(draw)).Winner);
            checkedDraws++;
        }

        Assert.Equal(side, JackpotPattern.DealFor(gate, new Scripted(deals - 1)).Winner);
        Assert.True(checkedDraws >= 12, $"only {checkedDraws} draws checked");
    }

    /// <summary>Rồng's black and red pairs in one draw, each as often as the shoe deals it: 39,936 of each, in that order.</summary>
    [Fact]
    public void A_dragon_pop_deals_black_and_red_as_the_shoe_does()
    {
        Assert.Equal(39_936, Shoe.DealsOf(CoupKind.DragonBlack));
        Assert.Equal(CoupKind.DragonBlack, JackpotPattern.DealFor(Gate.Dragon, new Scripted(39_935)).Kind);
        Assert.Equal(CoupKind.DragonRed, JackpotPattern.DealFor(Gate.Dragon, new Scripted(39_936)).Kind);
        Assert.Equal(CoupKind.TigerRed, JackpotPattern.DealFor(Gate.Tiger, new Scripted(79_871)).Kind);
    }

    [Fact]
    public void The_gems_of_a_pop_are_five_of_its_gates_colour_and_only_the_three_sides_pop()
    {
        Assert.Equal(new SlotGems(4, 4, 4, 4, 4), JackpotPattern.GemsOf(Gate.Dragon));
        Assert.Equal(new SlotGems(3, 3, 3, 3, 3), JackpotPattern.GemsOf(Gate.Tiger));
        Assert.Equal(new SlotGems(5, 5, 5, 5, 5), JackpotPattern.GemsOf(Gate.Tie));
        Assert.All(JackpotPattern.Gates, gate => Assert.True(JackpotPattern.GemsOf(gate).AreAlike));

        foreach (var colourGate in new[] { Gate.DragonBlack, Gate.TigerBlack, Gate.DragonRed, Gate.TigerRed })
        {
            Assert.False(JackpotPattern.Pops(colourGate));
            Assert.Throws<ArgumentOutOfRangeException>(() => JackpotPattern.ColourOf(colourGate));
        }

        Assert.Equal([Gate.Dragon, Gate.Tiger, Gate.Tie], JackpotPattern.Gates);
    }
}
