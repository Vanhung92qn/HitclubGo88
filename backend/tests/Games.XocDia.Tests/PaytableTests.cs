namespace Games.XocDia.Tests;

/// <summary>
/// The paytable over every gate and every result. The oracle is the owner's 1%-edge table (2026-10-15), written by hand;
/// the aggregate over the sixteen outcomes is the probability fact that fixes the house edge, independent of the code.
/// </summary>
public sealed class PaytableTests
{
    // Hand-written return, in basis points, by (gate eid, white-coin count): the owner's 1%-edge table.
    private static readonly int[,] Oracle = BuildOracle();

    [Fact]
    public void Every_gate_on_every_result_returns_what_the_table_says()
    {
        var checkedPairs = 0;
        foreach (var gate in Gates.All)
        {
            for (var rt = 0; rt <= Gates.MaxWhiteCount; rt++)
            {
                Assert.Equal(Oracle[(int)gate, rt], Paytable.ReturnBasisPoints(gate, rt));
                checkedPairs++;
            }
        }

        Assert.Equal(7 * 5, checkedPairs);
    }

    /// <summary>
    /// Over the sixteen equally-likely outcomes, every gate returns the same total — 158,400 bps — so each gate's RTP is
    /// 158,400 / 16 / 10,000 = 0.99 and its house edge exactly 1%. This is the money fact the whole table rests on.
    /// </summary>
    [Fact]
    public void Every_gate_returns_the_same_share_of_a_one_percent_edge_over_the_sixteen_outcomes()
    {
        foreach (var gate in Gates.All)
        {
            var total = AllResults.Outcomes().Sum(coins => Paytable.ReturnBasisPoints(gate, coins.WhiteCount));
            Assert.Equal(158_400, total);

            // RTP = 0.99 exactly: 158_400 = 16 outcomes × 0.99 × 10_000.
            Assert.Equal(16 * 99 * Paytable.BasisPointScale / 100, total);
        }
    }

    [Theory]
    [InlineData(Gate.Even, 19_800)]
    [InlineData(Gate.Odd, 19_800)]
    [InlineData(Gate.ThreeRed, 39_600)]
    [InlineData(Gate.ThreeWhite, 39_600)]
    [InlineData(Gate.DoublePair, 26_400)]
    [InlineData(Gate.FourRed, 158_400)]
    [InlineData(Gate.FourWhite, 158_400)]
    public void The_winning_return_is_the_listed_rate(Gate gate, int bps)
    {
        Assert.Equal(bps, Paytable.WinningReturnBasisPoints(gate));
        Assert.True(bps <= Paytable.HighestReturnBasisPoints);
    }

    [Fact]
    public void The_four_of_a_kind_gates_return_the_most()
    {
        var highest = Gates.All.Max(Paytable.WinningReturnBasisPoints);
        Assert.Equal(Paytable.HighestReturnBasisPoints, highest);
        Assert.Equal(158_400, highest);
    }

    [Fact]
    public void A_losing_gate_returns_nothing()
    {
        foreach (var gate in Gates.All)
        {
            for (var rt = 0; rt <= Gates.MaxWhiteCount; rt++)
            {
                if (!Gates.Wins(gate, rt))
                {
                    Assert.Equal(0, Paytable.ReturnBasisPoints(gate, rt));
                }
            }
        }
    }

    private static int[,] BuildOracle()
    {
        var oracle = new int[Gates.Count, Gates.MaxWhiteCount + 1];
        Set(Gate.FourRed, [158_400, 0, 0, 0, 0]);
        Set(Gate.ThreeRed, [0, 39_600, 0, 0, 0]);
        Set(Gate.Even, [19_800, 0, 19_800, 0, 19_800]);
        Set(Gate.ThreeWhite, [0, 0, 0, 39_600, 0]);
        Set(Gate.FourWhite, [0, 0, 0, 0, 158_400]);
        Set(Gate.Odd, [0, 19_800, 0, 19_800, 0]);
        Set(Gate.DoublePair, [0, 0, 26_400, 0, 0]);
        return oracle;

        void Set(Gate gate, int[] byCount)
        {
            for (var rt = 0; rt <= Gates.MaxWhiteCount; rt++)
            {
                oracle[(int)gate, rt] = byCount[rt];
            }
        }
    }
}
