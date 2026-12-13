using Games.Slots.KimCuong.Classic;
using Games.Slots.KimCuong.AnyTwo;

namespace Games.Slots.Tests;

/// <summary>
/// Kim Cương of the Hitclub and Go88 clients against their help image (Help/luatCHoiKimCuong.png) and their line table
/// (LineBgControllerKimCuong.ts:8). docs/cong/SO-LUAT-NHOM-A.md, Kim Cương.
/// </summary>
public sealed class KimCuongAnyTwoMachineTests
{
    /// <summary>The clients' GAME.KIM_CUONG (MessageCardGameHandler.ts:99): a test value; the server's gid is the wiring's to give.</summary>
    private const short ClientGid = 202;

    private const short W = KimCuongAnyTwoMachine.Wild;
    private const short C = KimCuongAnyTwoMachine.Coin;
    private const short B = KimCuongAnyTwoMachine.Blue;
    private const short G = KimCuongAnyTwoMachine.Green;
    private const short P = KimCuongAnyTwoMachine.Purple;
    private const short R = KimCuongAnyTwoMachine.Red;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 20)];

    private static readonly KimCuongAnyTwoMachine Machine = new(ClientGid);

    /// <summary>The Hitclub and Go88 table verbatim, rows counted from the top (both clients, LineBgControllerKimCuong.ts:8).</summary>
    private static readonly int[][] ClientLines =
    [
        [0, 0, 0], [1, 1, 1], [2, 2, 2], [0, 2, 0], [2, 0, 2], [0, 1, 0], [0, 1, 2], [2, 1, 0], [1, 2, 1], [1, 0, 1],
        [2, 1, 2], [0, 0, 1], [1, 1, 2], [1, 1, 0], [2, 2, 1], [1, 0, 0], [2, 1, 1], [0, 1, 1], [1, 2, 2], [0, 2, 1],
    ];

    /// <summary>One line on the middle row (line 1), the rows around it Green and Blue: they never pay on line 1.</summary>
    private static long MiddleRow(short first, short second, short third) =>
        Machine.Evaluate([G, B, G, first, second, third, B, G, B], 100, [1]).Won;

    [Fact]
    public void The_gid_is_the_one_the_wiring_gives()
    {
        Assert.Equal(ClientGid, Machine.GameId);
        Assert.Equal(7, new KimCuongAnyTwoMachine(7).GameId);
    }

    [Fact]
    public void Its_lines_are_the_clients_lines_with_rows_counted_from_the_bottom()
    {
        // ColumnController.ts:93-100 lays a reel's first symbol at the bottom and numbers it row 2 for the lines.
        Assert.Equal(20, Machine.Lines.Count);
        for (var line = 0; line < ClientLines.Length; line++)
        {
            Assert.Equal(ClientLines[line].Select(row => 2 - row), Machine.Lines[line]);
        }

        // The same twenty lines as the Sunwin machine, in the same order.
        Assert.Equal(new KimCuongClassicMachine().Lines, Machine.Lines);
    }

    [Theory]
    [InlineData(C, C, C, 8_500)]
    [InlineData(B, B, B, 4_000)]
    [InlineData(G, G, G, 2_000)]
    [InlineData(P, P, P, 800)]
    [InlineData(R, R, R, 300)]
    [InlineData(P, P, C, 80)]
    [InlineData(R, R, C, 40)]
    [InlineData(C, C, B, 0)]
    [InlineData(B, B, G, 0)]
    [InlineData(G, G, C, 0)]
    [InlineData(C, B, G, 0)]
    public void Each_row_of_the_help_pays_its_rate(short first, short second, short third, long won) =>
        Assert.Equal(won, MiddleRow(first, second, third));

    [Theory]
    [InlineData(C, W, C)]
    [InlineData(C, W, W)]
    [InlineData(W, W, C)]
    [InlineData(W, C, W)]
    [InlineData(C, C, C)]
    public void A_wild_completes_three_of_a_kind_and_pays_that_alone(short first, short second, short third)
    {
        // The help: Coin–Wild–Coin = Coin–Wild–Wild = Coin–Coin–Coin = ×85, never ×85 plus the pairs the Wilds also read as.
        Assert.Equal(8_500, MiddleRow(first, second, third));
    }

    [Theory]
    [InlineData(P, W, R)]
    [InlineData(P, R, W)]
    [InlineData(W, P, R)]
    [InlineData(W, R, P)]
    [InlineData(R, P, W)]
    [InlineData(R, W, P)]
    public void Purple_wild_red_pays_both_pairs_in_all_six_orders(short first, short second, short third)
    {
        // The help: Purple–Wild–Red = Red Red + Purple Purple = ×0.4 + ×0.8 = ×1.2, "positions may change".
        Assert.Equal(120, MiddleRow(first, second, third));
    }

    [Theory]
    [InlineData(P, C, P, 80)]
    [InlineData(R, B, R, 40)]
    [InlineData(C, P, P, 80)]
    [InlineData(G, R, R, 40)]
    [InlineData(P, G, W, 80)]
    [InlineData(W, B, R, 40)]
    [InlineData(W, C, B, 0)]
    public void A_pair_pays_on_any_two_cells_of_the_line(short first, short second, short third, long won) =>
        Assert.Equal(won, MiddleRow(first, second, third));

    [Fact]
    public void A_grid_pays_every_line_played()
    {
        // Top row Purple–Coin–Purple pays on line 2 only among the straight rows; line 2 is [0,0,0], the first row of sbs.
        short[] grid = [P, C, P, G, B, G, B, G, B];
        var outcome = Machine.Evaluate(grid, 1_000, EveryLine);
        Assert.Equal(20_000, Machine.TotalBet(1_000, EveryLine));
        Assert.Contains(outcome.Lines, line => line is { Line: 2, Amount: 800 });
        Assert.Equal(outcome.Lines.Sum(line => line.Amount), outcome.Won);
        Assert.Equal(outcome.Lines.Select(line => line.Line).Order(), outcome.Lines.Select(line => line.Line));
    }

    [Fact]
    public void It_pops_once_and_only_on_a_line_played()
    {
        short[] top = [W, W, W, G, B, G, B, G, B];
        var pop = Machine.Evaluate(top, 100, [2]);
        Assert.True(pop.Jackpot);
        Assert.Equal(0, pop.Won);
        Assert.False(Machine.Evaluate(top, 100, [1]).Jackpot);

        // Lines 2 [0,0,0] and 14 [0,0,1] share the first two reels: the second line of three Wilds pays as three Coins.
        short[] twoLines = [W, W, W, G, B, W, B, G, B];
        var both = Machine.Evaluate(twoLines, 100, [2, 14]);
        Assert.True(both.Jackpot);
        Assert.Equal(8_500, both.Won);
        Assert.Single(both.Lines, line => line.Jackpot);
    }

    [Fact]
    public void It_takes_the_stakes_and_lines_the_client_sends()
    {
        // KimCuongController.ts:53 betArray; :97-99 and :444 the lines picked, 0 to 19.
        Assert.Equal([100, 1_000, 10_000], Machine.Stakes);
        Assert.Equal(10_000, Machine.TotalBet(10_000, [19]));
        Assert.Null(Machine.TotalBet(100, []));
        Assert.Null(Machine.TotalBet(100, [20]));
        Assert.Null(Machine.TotalBet(100, [-1]));
        Assert.Null(Machine.TotalBet(100, [3, 3]));
        Assert.Null(Machine.TotalBet(500, [3]));
    }

    [Fact]
    public void Every_rate_meets_every_stake_on_a_whole_amount()
    {
        // The smallest stake on the cheapest pay and on both pairs: PayRates.Pay throws on a fraction.
        Assert.Equal(40, Machine.Evaluate([G, B, G, R, R, C, B, G, B], 100, [1]).Won);
        Assert.Equal(120, Machine.Evaluate([G, B, G, P, W, R, B, G, B], 100, [1]).Won);
        Assert.Equal(1_200, Machine.Evaluate([G, B, G, P, W, R, B, G, B], 1_000, [1]).Won);
    }

    [Fact]
    public void Forced_pops_land_on_a_line_played()
    {
        var random = new SeededRandom(5);
        for (var i = 0; i < 2_000; i++)
        {
            int[] lines = [random.NextBelow(20)];
            var symbols = Machine.DrawJackpot(random, lines);
            Assert.True(Machine.Accepts(symbols));
            Assert.True(Machine.Evaluate(symbols, 100, lines).Jackpot);
        }
    }

    [Fact]
    public void It_accepts_only_grids_its_reels_can_show()
    {
        Assert.True(Machine.Accepts([W, C, B, G, P, R, W, C, B]));
        Assert.False(Machine.Accepts([W, C, B, G, P, R, W, C]));
        Assert.False(Machine.Accepts([W, C, B, G, P, R, W, C, 6]));
    }
}
