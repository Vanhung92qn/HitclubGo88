using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The cc30 family's fixed pay lines (<see cref="LineTable"/>): the table says which cell of each reel a line takes, the one
/// reader <see cref="LinePays"/> says what those cells pay, and the win carries the line, the symbol, the run and the coins the
/// frames tell back. The grid is Nhịp Điệu Sân Cỏ's: five reels of four rows, the client's own twenty lines
/// (ktek_slotv3_9710/scripts/T499/PaylineConfig9710.ts PAY_LINE_MATRIX), so the numbering the client reads back is the numbering
/// tested here.
/// </summary>
public sealed class Cc30LineTableTests
{
    private const short Wild = 1;
    private const short Six = 6;
    private const short Three = 3;
    private const short Jack = 7;

    /// <summary>A cell of no symbol of the table: it ends every run.</summary>
    private const short Blank = 9;

    private const int Reels = 5;
    private const int Rows = 4;

    /// <summary>The client's twenty lines, line 1 first: the row each takes on reel 0 … reel 4.</summary>
    private static readonly int[][] Matrix =
    [
        [0, 0, 0, 0, 0], [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [3, 3, 3, 3, 3],
        [0, 1, 2, 1, 0], [1, 2, 3, 2, 1], [2, 1, 0, 1, 2], [3, 2, 1, 2, 3],
        [0, 0, 1, 2, 2], [1, 1, 2, 3, 3], [2, 2, 1, 0, 0], [3, 3, 2, 1, 1],
        [1, 0, 0, 0, 1], [2, 3, 3, 3, 2], [2, 1, 1, 1, 2], [1, 2, 2, 2, 1],
        [1, 2, 1, 0, 1], [2, 3, 2, 1, 2], [2, 1, 2, 3, 2], [1, 0, 1, 2, 1],
    ];

    private static LineTable Table(bool wildPaysAlone = true, bool withJackpot = false) =>
        new(
            new LinePays(
                Wild,
                withJackpot ? Jack : null,
                new Dictionary<short, int[]>
                {
                    [Wild] = wildPaysAlone ? [0, 0, 0, 0, 10, 100] : [0, 0, 0, 0, 0, 0],
                    [Six] = [0, 0, 0, 20, 40, 80],
                    [Three] = [0, 0, 0, 5, 8, 15],
                    [Jack] = [0, 0, 0, 0, 0, 0],
                },
                [Six, Three]),
            Reels,
            Rows,
            Matrix);

    /// <summary>A grid of blanks with one line's cells laid on it, the table's own ordering: <c>cells[(reel * Rows) + row]</c>.</summary>
    private static short[] Grid(int line, params short[] cells)
    {
        var grid = new short[Reels * Rows];
        Array.Fill(grid, Blank);
        var rows = Matrix[line - 1];
        for (var reel = 0; reel < Reels; reel++)
        {
            grid[(reel * Rows) + rows[reel]] = cells[reel];
        }

        return grid;
    }

    [Fact]
    public void A_table_knows_its_lines_one_based()
    {
        var table = Table();
        Assert.Equal(20, table.Count);
        Assert.Equal(Reels, table.Reels);
        Assert.Equal(Rows, table.Rows);
        Assert.Equal([0, 0, 0, 0, 0], table.Of(1));
        Assert.Equal([1, 0, 1, 2, 1], table.Of(20));
    }

    [Fact]
    public void A_run_is_counted_from_the_first_cell_wilds_in_front_included()
    {
        // The recording's own shape: K,K,6,K,K pays as five of the 6, not as the three cells from the 6 itself.
        var win = Assert.Single(Table().Read(Grid(1, Wild, Wild, Six, Wild, Wild)));
        Assert.Equal(new PayLineWin(1, Six, 5, 80), win);
    }

    [Fact]
    public void A_run_ends_where_the_cells_stop_running_on()
    {
        var win = Assert.Single(Table().Read(Grid(13, Three, Wild, Wild, Wild, Blank)));
        Assert.Equal(new PayLineWin(13, Three, 4, 8), win);
    }

    [Fact]
    public void A_line_pays_the_best_of_its_readings()
    {
        // Four Wilds read on their own (10) and five of the 6 the fifth cell makes (80): the line pays the dearer, once.
        var win = Assert.Single(Table().Read(Grid(5, Wild, Wild, Wild, Wild, Six)));
        Assert.Equal(new PayLineWin(5, Six, 5, 80), win);
    }

    [Fact]
    public void The_wilds_own_run_pays_where_it_is_the_only_reading()
    {
        var win = Assert.Single(Table().Read(Grid(5, Wild, Wild, Wild, Wild, Blank)));
        Assert.Equal(new PayLineWin(5, Wild, 4, 10), win);
    }

    [Fact]
    public void A_line_of_wilds_pays_the_wilds_own_row()
    {
        var win = Assert.Single(Table().Read(Grid(2, Wild, Wild, Wild, Wild, Wild)));
        Assert.Equal(new PayLineWin(2, Wild, 5, 100), win);
    }

    [Fact]
    public void A_line_of_wilds_pays_nothing_where_the_wilds_row_is_zeros()
    {
        // Sơn Tinh Thuỷ Tinh's recording: its three lines of five Wilds are in no payLines entry.
        Assert.Empty(Table(wildPaysAlone: false).Read(Grid(2, Wild, Wild, Wild, Wild, Wild)));
    }

    [Fact]
    public void Lines_that_pay_nothing_are_left_out_and_the_rest_keep_their_numbers()
    {
        var grid = new short[Reels * Rows];
        Array.Fill(grid, Blank);
        foreach (var reel in Enumerable.Range(0, Reels))
        {
            grid[(reel * Rows) + 0] = Six;   // line 1: five of the 6
            grid[(reel * Rows) + 3] = Three; // line 4: five of the 3
        }

        Assert.Equal([new PayLineWin(1, Six, 5, 80), new PayLineWin(4, Three, 5, 15)], Table().Read(grid));
    }

    [Fact]
    public void A_line_pays_its_own_stake()
    {
        var win = Assert.Single(Table().Read(Grid(1, Six, Six, Six, Blank, Blank), coinsPerLine: 5));
        Assert.Equal(100, win.Coins);
    }

    [Fact]
    public void A_win_lights_the_cells_of_the_reels_its_run_reaches()
    {
        var table = Table();
        Assert.Equal([0, 4, 8, 12, 16], table.Lit(new PayLineWin(1, Six, 5, 80)));
        Assert.Equal([3, 7, 11], table.Lit(new PayLineWin(4, Three, 3, 5)));
        Assert.Equal([0, 5, 10, 13, 16], table.Lit(new PayLineWin(5, Six, 5, 80)));
    }

    [Fact]
    public void The_wins_of_a_spin_light_their_cells_once_each_ascending()
    {
        var lit = Table().Lit([new PayLineWin(1, Six, 5, 80), new PayLineWin(5, Six, 3, 20), new PayLineWin(1, Six, 5, 80)]);
        Assert.Equal([0, 4, 5, 8, 10, 12, 16], lit);
    }

    [Fact]
    public void A_table_whose_pays_pop_on_a_full_line_is_refused()
    {
        var grid = Grid(3, Jack, Jack, Jack, Jack, Jack);
        Assert.Throws<InvalidOperationException>(() => Table(withJackpot: true).Read(grid));
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(6, 5)]
    [InlineData(5, 0)]
    public void A_grid_of_another_size_is_refused(int reels, int rows)
    {
        var grid = new short[reels * rows];
        Assert.Throws<ArgumentException>(() => Table().Read(grid));
    }

    [Fact]
    public void A_line_that_misses_a_reel_or_leaves_the_grid_is_refused()
    {
        var pays = new LinePays(Wild, null, new Dictionary<short, int[]> { [Wild] = [0], [Six] = [0, 0, 0, 20] }, [Six]);
        Assert.Throws<ArgumentException>(() => new LineTable(pays, Reels, Rows, [[0, 0, 0, 0]]));
        Assert.Throws<ArgumentException>(() => new LineTable(pays, Reels, Rows, [[0, 0, 0, 0, Rows]]));
        Assert.Throws<ArgumentException>(() => new LineTable(pays, Reels, Rows, []));
    }

    [Fact]
    public void A_win_of_no_reels_or_of_more_than_the_grid_has_lights_nothing()
    {
        var table = Table();
        Assert.Throws<ArgumentOutOfRangeException>(() => table.Lit(new PayLineWin(1, Six, 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.Lit(new PayLineWin(1, Six, Reels + 1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.Of(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.Of(21));
    }
}
