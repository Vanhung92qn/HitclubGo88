using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The family's ways reading with a run of two reels that pays, and wilds named per symbol, on Lân Sinh's pay table (a cc30 client's,
/// LSIMG 1, 4, 5): its gold Wild <c>KS</c> stands for every symbol but the Scatter, which pays by ways too. The grids are the old
/// server's own (the client's TutorialData9738.json).
/// </summary>
public sealed class Cc30WaysTests
{
    private const short Scatter = 100;
    private const short Wild = 101;
    private const short Purple = 102;
    private const short Gold = 103;

    private static readonly short[] AllWilds = [Wild, Purple, Gold];

    // LSIMG 4: Scatter, horse (2), pouch (3), orange, ingot, firecracker, A K Q (7 8 9) and J 10 9 (Q B C → 10, 11, 12 here).
    private static readonly WaysTable LanSinh = new(
    [
        new WaysPay(2, 5, 10, 15, 30, AllWilds),
        new WaysPay(3, 3, 8, 10, 20, AllWilds),
        new WaysPay(4, 0, 5, 8, 15, AllWilds),
        new WaysPay(5, 0, 3, 5, 8, AllWilds),
        new WaysPay(6, 0, 3, 5, 8, AllWilds),
        new WaysPay(7, 0, 2, 3, 5, AllWilds),
        new WaysPay(8, 0, 2, 3, 5, AllWilds),
        new WaysPay(9, 0, 2, 3, 5, AllWilds),
        new WaysPay(10, 0, 1, 2, 3, AllWilds),
        new WaysPay(11, 0, 1, 2, 3, AllWilds),
        new WaysPay(12, 0, 1, 2, 3, AllWilds),
        new WaysPay(Scatter, 0, 2, 5, 10, [Wild, Purple]),
    ]);

    private static short[] Grid(string matrix) =>
    [
        .. matrix.Split(':').Select(code => code switch
        {
            "A" => Scatter,
            "K" => Wild,
            "K1" => Purple,
            "KS" => Gold,
            "Q" => (short)10,
            "B" => (short)11,
            "C" => (short)12,
            _ => short.Parse(code, System.Globalization.CultureInfo.InvariantCulture),
        }),
    ];

    [Theory]
    [InlineData("C:A:7:7:B:A:8:8:8:A:B:B:5:5:5:C:4:4:4:4", Scatter, 3, 1, 2)] // frame 0: "A;2000.0000;3;1;2"
    [InlineData("2:2:2:3:7:7:2:2:5:8:8:8:8:8:8:4:9:9:6:6", 2, 2, 6, 5)] // frame 2: "2;30000.0000;2;6;5" — the horse over two reels
    [InlineData("C:C:Q:Q:6:C:C:3:KS:KS:KS:KS:KS:KS:KS:KS:9:5:3:B", 12, 4, 64, 2)] // frame 3: "C;128000.0000;4;64;2"
    [InlineData("3:3:3:3:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:5:C:C:C", 3, 4, 256, 10)] // frame 4: "3;2560000.0000;4;256;10"
    [InlineData("B:3:3:3:7:7:3:3:8:8:8:3:C:C:C:3:C:Q:Q:Q", 3, 4, 6, 10)] // frame 6: "3;60000.0000;4;6;10"
    public void The_recorded_grids_read_as_the_old_server_paid_them(string matrix, short symbol, int reels, int ways, int pay)
    {
        var win = Assert.Single(LanSinh.Read(Grid(matrix), 4));
        Assert.Equal(new WayWin(symbol, reels, ways, pay), win);
    }

    [Theory]
    [InlineData("C:C:4:4:9:2:2:2:9:9:9:7:C:C:9:9:5:5:C:C")] // frame 1
    [InlineData("7:7:7:9:5:2:2:2:KS:K1:KS:KS:C:C:5:5:4:6:6:6")] // frame 5, after the wild turned
    [InlineData("3:3:3:3:2:2:2:4:KS:KS:KS:KS:7:7:6:6:6:6:7:7")] // frame 7
    [InlineData("Q:Q:B:B:5:5:8:8:3:3:3:Q:2:2:8:8:B:B:Q:Q")] // frame 15
    public void The_recorded_grids_without_a_win_read_nothing(string matrix) => Assert.Empty(LanSinh.Read(Grid(matrix), 4));

    [Fact]
    public void The_gold_wild_stands_for_every_symbol_but_the_scatter()
    {
        // Scatter on reels 1 and 2, then a reel of the red Wild, then gold: the scatter's run is three reels; the horse's runs on.
        var cells = Grid("A:2:9:9:A:2:9:9:K:7:7:7:KS:7:7:7:4:4:4:4");
        var wins = LanSinh.Read(cells, 4);
        Assert.Contains(new WayWin(Scatter, 3, 1, 2), wins);
        Assert.Contains(new WayWin(2, 4, 1, 15), wins);

        // The purple Wild stands for the scatter like the red one.
        Assert.Contains(new WayWin(Scatter, 4, 1, 5), LanSinh.Read(Grid("A:2:9:9:A:2:9:9:K:7:7:7:K1:7:7:7:4:4:4:4"), 4));
    }

    [Fact]
    public void A_run_stops_at_the_first_reel_without_the_symbol_or_its_wild()
    {
        // The horse on reels 1, 2 and 4: a run of two, never of four.
        Assert.Contains(new WayWin(2, 2, 1, 5), LanSinh.Read(Grid("2:9:9:9:2:7:7:7:4:4:4:4:2:5:5:5:6:6:6:6"), 4));

        // A run of two pays only the symbols whose table pays it: the orange over two reels pays nothing.
        Assert.Empty(LanSinh.Read(Grid("4:9:9:9:4:7:7:7:5:5:5:5:6:6:6:6:Q:Q:Q:Q"), 4));
    }

    [Fact]
    public void A_table_of_three_four_and_five_pays_no_run_of_two_and_takes_the_reads_wild()
    {
        var table = new WaysTable([((short)2, 10, 15, 50), ((short)3, 5, 10, 20)]);
        Assert.Equal(0, table.PayOf(2, 2));
        Assert.Equal(10, table.PayOf(2, 3));

        // Na Tra's shape, five reels of three: the read's wild stands for both, a run of two pays nothing.
        var cells = new short[] { 2, 3, 9, 2, 3, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 };
        Assert.Empty(table.Read(cells, 3, Wild));
        cells[6] = Wild;
        Assert.Equal([new WayWin(2, 3, 1, 10), new WayWin(3, 3, 1, 5)], table.Read(cells, 3, Wild));

        // Read without a wild, it would read none: the wrong form throws rather than pays wrong.
        Assert.Throws<InvalidOperationException>(() => table.Read(cells, 3));
    }

    [Fact]
    public void A_table_of_wilds_per_symbol_refuses_a_reads_wild() =>
        // Lân Sinh's gold Wild stands for every symbol but the Scatter: a wild named by the read would be ignored, so it throws.
        Assert.Throws<InvalidOperationException>(() => LanSinh.Read(Grid("A:2:9:9:A:2:9:9:K:7:7:7:K1:7:7:7:4:4:4:4"), 4, Wild));

    [Fact]
    public void A_symbol_is_never_its_own_wild() =>
        Assert.Throws<ArgumentException>(() => new WaysTable([new WaysPay(2, 0, 1, 2, 3, [2])]));

    // ---------------------------------------------------------------------------------------------------------------------------
    // Six reels, and reels of unequal height (Sắc Xuân Chợ Tết 9906: [2, 3, 4, 4, 3, 2], a table with a sixth step).
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>A table of four steps, the sixth of them paid: the shape 9906's Info_4.png has for its ten paying symbols.</summary>
    private static readonly WaysTable SixReels = new([((short)2, 15, 20, 25, 30), ((short)11, 4, 6, 8, 10)]);

    /// <summary>
    /// A grid of six reels of [2, 3, 4, 4, 3, 2] as the rules keep it: a rectangle four rows tall, the cells a reel does not have
    /// left as <see cref="Cc30SlotGrid.NoCell"/> at the foot of the reel.
    /// </summary>
    private static short[] Ragged(params string[] reels)
    {
        var cells = new short[reels.Length * 4];
        for (var reel = 0; reel < reels.Length; reel++)
        {
            var names = reels[reel].Split(':');
            for (var row = 0; row < 4; row++)
            {
                cells[(reel * 4) + row] = row < names.Length ? Grid(names[row])[0] : Cc30SlotGrid.NoCell;
            }
        }

        return cells;
    }

    [Fact]
    public void A_table_with_a_sixth_step_pays_a_run_of_six()
    {
        Assert.Equal(25, SixReels.PayOf(2, 5));
        Assert.Equal(30, SixReels.PayOf(2, 6));

        // A table that stops at five says nothing of a run of six, and pays it nothing.
        Assert.Equal(0, new WaysTable([((short)2, 15, 20, 25)]).PayOf(2, 6));
    }

    /// <summary>
    /// The recorded grid of 9906's fourth frame (TutorialData9906.json v4, "Q;9600000.0;6;2;10;12"): one symbol on all six reels,
    /// twice on reel 2, so two ways over six reels at ten coins. 9906 writes that symbol "Q"; here it is the one this file's grid
    /// language writes "B", which is the table's low symbol. The cells a short reel does not have neither take a way nor break the run.
    /// </summary>
    [Fact]
    public void The_recorded_six_reel_grid_reads_as_the_old_server_paid_it()
    {
        var cells = Ragged("B:8", "B:Q:B", "6:4:6:B", "4:5:B:9", "B:7:8", "5:B");
        var win = Assert.Single(SixReels.Read(cells, 4, Wild));
        Assert.Equal(new WayWin(11, 6, 2, 10), win);

        // Every cell the win covers, and no cell that is not there: seven queens over the six reels.
        Assert.Equal([0, 4, 6, 11, 14, 16, 21], SixReels.Lit(cells, 4, win, [new WildCount(Wild, 1)]));
    }

    [Fact]
    public void A_run_of_six_stops_at_a_reel_without_the_symbol()
    {
        // The same grid with reel 6's own gone: a run of five, which the fifth step pays.
        var cells = Ragged("B:8", "B:Q:B", "6:4:6:B", "4:5:B:9", "B:7:8", "5:7");
        Assert.Equal(new WayWin(11, 5, 2, 8), Assert.Single(SixReels.Read(cells, 4, Wild)));
    }
}
