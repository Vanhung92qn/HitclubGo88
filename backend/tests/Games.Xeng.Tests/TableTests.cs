namespace Games.Xeng.Tests;

/// <summary>The ring, the gates and the paytable against the client (docs/HOP-DONG-XENG.md §9–§10; tools/xeng-diff for the scene).</summary>
public sealed class TableTests
{
    [Fact]
    public void The_ring_is_the_scenes_default_board()
    {
        // R3985L.scene symbol1..symbol24 (docs/HOP-DONG-XENG.md §10): cell -> MAP_RESULT_BOX type.
        int[] scene = [3, 8, 9, 13, 12, 11, 1, 14, 7, 6, 19, 3, 5, 4, 14, 17, 16, 1, 10, 7, 15, 5, 18, 2];
        Assert.Equal(scene, Ring.Kinds.Select(kind => (int)kind));
        Assert.Equal(11, Ring.LuckyCell);
        Assert.Equal(23, Ring.JackpotCell);
        Assert.Equal(22, Ring.OrdinaryCells.Count);
        Assert.Equal(17, Ring.OrdinaryKinds.Count);
    }

    [Fact]
    public void Every_fruit_has_two_cells_and_one_small_picture_but_the_bell_and_the_777_one_and_one()
    {
        foreach (var kind in new[] { SymbolKind.Mango, SymbolKind.Watermelon, SymbolKind.Apple, SymbolKind.Orange, SymbolKind.Star })
        {
            Assert.Equal(2, Ring.CellsOf(kind).Count);
        }

        foreach (var kind in new[]
                 {
                     SymbolKind.Bell, SymbolKind.TripleSeven, SymbolKind.MangoX3, SymbolKind.WatermelonX3, SymbolKind.AppleX3,
                     SymbolKind.OrangeX3, SymbolKind.BellX3, SymbolKind.StarX3, SymbolKind.TripleSevenX3, SymbolKind.BarX25,
                     SymbolKind.BarX50, SymbolKind.BarX100, SymbolKind.Jackpot, SymbolKind.Lucky,
                 })
        {
            Assert.Single(Ring.CellsOf(kind));
        }
    }

    [Theory]
    [InlineData(SymbolKind.Star, 5)]
    [InlineData(SymbolKind.Apple, 10)]
    [InlineData(SymbolKind.Mango, 15)]
    [InlineData(SymbolKind.Watermelon, 20)]
    [InlineData(SymbolKind.Orange, 20)]
    [InlineData(SymbolKind.Bell, 30)]
    [InlineData(SymbolKind.TripleSeven, 40)]
    [InlineData(SymbolKind.StarX3, 3)]
    [InlineData(SymbolKind.AppleX3, 3)]
    [InlineData(SymbolKind.MangoX3, 3)]
    [InlineData(SymbolKind.WatermelonX3, 3)]
    [InlineData(SymbolKind.OrangeX3, 3)]
    [InlineData(SymbolKind.BellX3, 3)]
    [InlineData(SymbolKind.TripleSevenX3, 3)]
    [InlineData(SymbolKind.BarX25, 25)]
    [InlineData(SymbolKind.BarX50, 50)]
    [InlineData(SymbolKind.BarX100, 100)]
    [InlineData(SymbolKind.Jackpot, 0)]
    [InlineData(SymbolKind.Lucky, 0)]
    public void A_picture_returns_what_the_rules_page_prints(SymbolKind kind, int multiple) =>
        Assert.Equal(multiple, Paytable.ReturnOf(kind));

    [Fact]
    public void The_small_pictures_and_the_bars_pay_their_own_fruits_gate()
    {
        Assert.Equal(Gate.Apple, Gates.Of(SymbolKind.AppleX3));
        Assert.Equal(Gate.TripleSeven, Gates.Of(SymbolKind.TripleSevenX3));
        Assert.Equal(Gate.Bar, Gates.Of(SymbolKind.BarX25));
        Assert.Equal(Gate.Bar, Gates.Of(SymbolKind.BarX100));
        Assert.Null(Gates.Of(SymbolKind.Jackpot));
        Assert.Null(Gates.Of(SymbolKind.Lucky));
    }

    [Theory]
    [InlineData(1, ScoreSide.Small)]
    [InlineData(6, ScoreSide.Small)]
    [InlineData(7, ScoreSide.Tie)]
    [InlineData(8, ScoreSide.Big)]
    [InlineData(13, ScoreSide.Big)]
    public void A_score_is_on_its_side(int score, ScoreSide side) => Assert.Equal(side, Paytable.SideOf(score));

    [Fact]
    public void The_boxes_show_the_rules_pages_returns()
    {
        // gr = "1|1:2,2|1:2,3|1:15,4|1:20,5|1:10,6|1:20,7|1:30,8|1:100,9|1:5,10|1:40" (docs/THIET-KE-XENG.md §4.1).
        int[] shown = [2, 2, 15, 20, 10, 20, 30, 100, 5, 40];
        Assert.Equal(shown, Gates.All.Select(Paytable.BoxReturnOf));
    }

    [Fact]
    public void The_most_a_stake_returns_bounds_the_limits()
    {
        Assert.Equal(12, Paytable.MostReturnOf(Gate.Big));
        Assert.Equal(175, Paytable.MostReturnOf(Gate.Bar)); // LUCKY lighting all three BARs
        Assert.Equal(43, Paytable.MostReturnOf(Gate.TripleSeven)); // 777 and its small picture
        Assert.Equal(13, Paytable.MostReturnOf(Gate.Apple));
        Assert.Equal(200_000_000, GateLimits.Approved.Of(1));
        Assert.Equal(200_000_000, GateLimits.Approved.Of(2));
        Assert.All(Enumerable.Range(3, 8), gate => Assert.Equal(50_000_000, GateLimits.Approved.Of(gate)));
    }
}
