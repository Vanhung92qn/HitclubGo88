namespace Games.Qilin.Tests;

/// <summary>
/// The paytable against the guide picture (owner Q2, 2026-11-06), over every start tile and every throw. The totals pin each
/// gate's return-to-player as an exact fraction of the 32 × 216 = 6,912 equally likely (start, throw) pairs — a stake of 2 so the
/// ×1.5 never rounds (docs/THIET-KE-QILIN.md §2.3): every colour 13,140 / 13,824 (95.05 %), Chẵn and Lẻ 14,016 / 13,824 (101.39 %).
/// </summary>
public sealed class PaytableTests
{
    [Fact]
    public void Every_gate_on_every_start_and_throw_returns_what_the_guide_says()
    {
        var checkedCases = 0;
        foreach (var start in Board.Tiles)
        {
            foreach (var (d1, d2, d3) in Oracle.Throws())
            {
                var walk = new Walk(start, new Dice(d1, d2, d3));
                foreach (var gate in Gates.All)
                {
                    Assert.Equal(Oracle.Returned(gate, 1_001, start, d1, d2, d3), (long)Paytable.Returned(gate, 1_001, walk));
                    checkedCases++;
                }
            }
        }

        Assert.Equal(32 * 216 * 7, checkedCases);
    }

    [Theory]
    [InlineData(Gate.Even, 14_016L)]
    [InlineData(Gate.Odd, 14_016L)]
    [InlineData(Gate.Yellow, 13_140L)]
    [InlineData(Gate.Pink, 13_140L)]
    [InlineData(Gate.Red, 13_140L)]
    [InlineData(Gate.Purple, 13_140L)]
    [InlineData(Gate.Blue, 13_140L)]
    public void Each_gate_returns_its_exact_share_over_every_start_and_throw(Gate gate, long returnedPer13824)
    {
        long returned = 0;
        foreach (var start in Board.Tiles)
        {
            returned += Dice.All.Sum(dice => (long)Paytable.Returned(gate, 2, new Walk(start, dice)));
        }

        Assert.Equal(returnedPer13824, returned);
    }

    [Theory]
    [InlineData(Gate.Even, 2)]
    [InlineData(Gate.Odd, 2)]
    [InlineData(Gate.Yellow, 10)]
    [InlineData(Gate.Pink, 10)]
    [InlineData(Gate.Red, 5)]
    [InlineData(Gate.Purple, 3)]
    [InlineData(Gate.Blue, 3)]
    public void The_ratio_the_client_prints_is_the_guides(Gate gate, int ratio) => Assert.Equal(ratio, Paytable.ReturnMultiple(gate));

    /// <summary>A triple's ×1.5 rounds down: 1,001 on Đỏ won on a triple returns 7,507, not 7,507.5.</summary>
    [Fact]
    public void A_triple_pays_half_again_rounded_down()
    {
        // A start from which three threes (9 tiles) stop on red; 2-3-4 walks the same 9 tiles without a triple.
        var start = Board.Tiles.First(tile => Board.ColourOf(Board.Walk(tile, 9)) == Gate.Red);
        var walk = new Walk(start, new Dice(3, 3, 3));
        Assert.Equal(7_507, (long)Paytable.Returned(Gate.Red, 1_001, walk));
        Assert.Equal(5_005, (long)Paytable.Returned(Gate.Red, 1_001, new Walk(start, new Dice(2, 3, 4))));
    }
}
