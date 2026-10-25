namespace Games.XocDia.Tests;

/// <summary>
/// Who wins, over every gate and every white-coin count. The oracle is written from the rules image's words
/// (assets/xocdia/data/sprites/tut/lc_xd.png: "Chẵn: 4 trắng, 4 đỏ, 2 đỏ. Lẻ là 3 đỏ hoặc 3 trắng") and the client's
/// glow (XocDiaTuLinhGameView.ts:2469-2488), not from the code under test.
/// </summary>
public sealed class GateTests
{
    [Fact]
    public void Each_gate_wins_exactly_when_the_rules_say_over_every_count()
    {
        var checkedPairs = 0;
        foreach (var gate in Gates.All)
        {
            for (var rt = 0; rt <= Gates.MaxWhiteCount; rt++)
            {
                Assert.Equal(Oracle(gate, rt), Gates.Wins(gate, rt));
                checkedPairs++;
            }
        }

        Assert.Equal(7 * 5, checkedPairs);
    }

    [Theory]
    [InlineData(0, new[] { 0, 2 })] // 4 Đỏ, Chẵn
    [InlineData(1, new[] { 1, 5 })] // 3 Đỏ, Lẻ
    [InlineData(2, new[] { 2, 6 })] // Chẵn, Sấp Đôi
    [InlineData(3, new[] { 3, 5 })] // 3 Trắng, Lẻ
    [InlineData(4, new[] { 2, 4 })] // Chẵn, 4 Trắng
    public void Exactly_two_gates_win_each_result(int rt, int[] winningEids)
    {
        var coins = CoinsWithWhiteCount(rt);
        Assert.Equal(winningEids, Gates.Winning(coins));
    }

    [Fact]
    public void Every_result_wins_either_chan_or_le_and_exactly_two_gates()
    {
        foreach (var coins in AllResults.Outcomes())
        {
            var winning = Gates.Winning(coins);
            Assert.Equal(2, winning.Count);
            Assert.True(winning.Contains((int)Gate.Even) ^ winning.Contains((int)Gate.Odd));
        }
    }

    [Fact]
    public void The_seven_gate_layout_is_the_eids_zero_to_six()
    {
        Assert.Equal(7, Gates.Count);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], Gates.All.Select(gate => (int)gate));
        Assert.Equal([0, 1, 2, 3, 4, 5], Gates.SixGateLayout.Select(gate => (int)gate));
        Assert.DoesNotContain(Gate.DoublePair, Gates.SixGateLayout);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    public void A_gate_eid_is_zero_to_six(int eid)
    {
        Assert.False(Gates.IsValid(eid));
        Assert.Throws<ArgumentOutOfRangeException>(() => Gates.Of(eid));
    }

    [Fact]
    public void Of_maps_an_eid_to_its_gate()
    {
        for (var eid = 0; eid < Gates.Count; eid++)
        {
            Assert.True(Gates.IsValid(eid));
            Assert.Equal((Gate)eid, Gates.Of(eid));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void A_white_count_is_zero_to_four(int rt) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Gates.Wins(Gate.Even, rt));

    private static bool Oracle(Gate gate, int rt) => gate switch
    {
        Gate.FourRed => rt == 0,
        Gate.ThreeRed => rt == 1,
        Gate.Even => rt is 0 or 2 or 4,
        Gate.ThreeWhite => rt == 3,
        Gate.FourWhite => rt == 4,
        Gate.Odd => rt is 1 or 3,
        Gate.DoublePair => rt == 2,
        _ => throw new ArgumentOutOfRangeException(nameof(gate)),
    };

    private static Coins CoinsWithWhiteCount(int rt)
    {
        var faces = new CoinFace[4];
        for (var i = 0; i < 4; i++)
        {
            faces[i] = i < rt ? CoinFace.White : CoinFace.Red;
        }

        return new Coins(faces[0], faces[1], faces[2], faces[3]);
    }
}
