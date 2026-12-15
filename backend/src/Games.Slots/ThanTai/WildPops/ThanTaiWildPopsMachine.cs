using static Games.Slots.ThanTai.ThanTaiGrid;

namespace Games.Slots.ThanTai.WildPops;

/// <summary>
/// Thần Tài as the Hitclub and Go88 clients play it (docs/cong/SO-LUAT-NHOM-A.md §22): the family's grid (<see cref="ThanTaiGrid"/>) with a
/// Wild that stands for every symbol but the Scatter and the bonus symbol, the Jackpot too, as their help page says (thantai_bangthuong_2), and
/// five Wilds paying 8,000 line stakes [owner 2026-12-13, A19]. A line of Jackpots and Wilds, a Jackpot at least once, pops the jackpot; a line
/// of five Wilds takes the higher of its 8,000 line stakes and the jackpot (lead 2026-12-14), which only the spin's settling knows
/// (<see cref="SpinOutcome.PoolOrPay"/>). The version runs under the canonical id the lead registered: the gid is the caller's.
/// </summary>
public sealed class ThanTaiWildPopsMachine(short gameId) : ISlotMachine
{
    /// <summary>
    /// The table of the clients' thantai_bangthuong atlas: Sunwin's (Q4) but five Wilds, 8,000, and the Wild standing for the Jackpot too.
    /// Read without the pop, a line of Jackpots and Wilds pays its best other reading: four Jackpots, or the Wilds' own run.
    /// </summary>
    public static readonly LinePays Pays = new(
        Wild,
        Jackpot,
        new Dictionary<short, int[]>
        {
            [Wild] = [0, 0, 8, 50, 1000, 8000],
            [Jackpot] = [0, 0, 4, 25, 100, 0],
            [Toad] = [0, 0, 0, 20, 75, 500],
            [Coins] = [0, 0, 0, 16, 60, 375],
            [Firecracker] = [0, 0, 0, 12, 45, 275],
            [Ace] = [0, 0, 0, 10, 30, 150],
            [King] = [0, 0, 0, 5, 25, 50],
            [Queen] = [0, 0, 0, 3, 10, 25],
            [Jack] = [0, 0, 0, 2, 5, 10],
        },
        [Jackpot, Toad, Coins, Firecracker, Ace, King, Queen, Jack],
        wildStandsForJackpot: true);

    /// <summary>
    /// One table for every reel, parts of a thousand: option B of docs/cong/SO-LUAT-NHOM-A.md §22 (lead 2026-12-14), Sunwin's table but for the
    /// Wild, the Jackpot and the Jack. A return of 93.582% with the jackpot, reckoned exactly by the tests (ThanTaiWildPopsRtpTests).
    /// </summary>
    public static readonly WeightedSymbols Reel = new(
        (Wild, 83),
        (Jackpot, 19),
        (Toad, 45),
        (Coins, 54),
        (Firecracker, 63),
        (Ace, 99),
        (King, 138),
        (Queen, 176),
        (Jack, 261),
        (Scatter, 40),
        (LuckyCat, 22));

    private static readonly WeightedSymbols[] Reels = [Reel, Reel, Reel, Reel, Reel];

    /// <summary>
    /// X2 as the Hitclub and Go88 clients play it: after a third pick they stop on their own and take the credit (T750/X2Controller.ts:122-125;
    /// Hitclub's T751 the same), so three winning picks at the most. The rule images print no ceiling: lead 2026-12-15.
    /// </summary>
    public static readonly Gamble X2 = new(mostPicks: 3);

    /// <summary>
    /// The lines as the Hitclub and Go88 clients number and draw them, copied as they stand: lid k is <c>linesData[k]</c> of
    /// T075/LinesBgController.ts:10 (Go88; Hitclub's the same, and the history's T750/LSCView_ThanTai.ts:33, LSHView_ThanTai.ts:33). The
    /// client sends no table and reads none: 1300 carries no <c>ls</c> it draws from. There row 0 is the TOP one
    /// (T073/DrawLineController.ts:33,38). Sunwin's 25 paths, lids 3 and 4, 9 and 10 swapped.
    /// </summary>
    private static readonly int[][] ClientLines =
    [
        [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 2, 2, 2, 2], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0],
        [1, 0, 0, 0, 1], [1, 2, 2, 2, 1], [0, 0, 1, 2, 2], [2, 2, 1, 0, 0], [1, 2, 1, 0, 1],
        [1, 0, 1, 2, 1], [0, 1, 1, 1, 0], [2, 1, 1, 1, 2], [0, 1, 0, 1, 0], [2, 1, 2, 1, 2],
        [1, 1, 0, 1, 1], [1, 1, 2, 1, 1], [0, 0, 2, 0, 0], [2, 2, 0, 2, 2], [0, 2, 2, 2, 0],
        [2, 0, 0, 0, 2], [1, 0, 2, 0, 1], [1, 2, 0, 2, 1], [0, 2, 0, 2, 0], [2, 0, 2, 0, 2],
    ];

    /// <summary>
    /// Each line's row on reels 1 to 5, row 0 the bottom one as the grid's symbols lie (the client lays a reel's first symbol at the
    /// bottom, T073/ColumnController.ts:93-101): the client's row read from the other end.
    /// </summary>
    private static readonly int[][] TheLines = [.. ClientLines.Select(line => line.Select(row => 2 - row).ToArray())];

    public short GameId => gameId;

    public IReadOnlyList<long> Stakes => ThanTaiGrid.Stakes;

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    // Typed as the interface's own: a property of another type would not implement it, and the interface's default (none)
    // would answer instead, silently.
    public ISlotBonus Bonus => LuckyCatTreasure;

    public Gamble Gamble => X2;

    public bool HasFreeSpins => true;

    public long? TotalBet(long stake, IReadOnlyList<int> lines) => ThanTaiGrid.TotalBet(stake, lines);

    public IReadOnlyList<short> Draw(IRandomSource random) => LineGrid.Draw(Reels, random);

    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines) => ThanTaiGrid.DrawJackpot(Reels, TheLines, random, lines);

    public bool Accepts(IReadOnlyList<short> symbols) => LineGrid.Accepts(Reels, symbols);

    /// <summary>
    /// What the lines pay, one pop a spin (Q3). A line of Jackpots and Wilds pops first, whatever its id; any further one pays as read without
    /// the pop. Where no line pops, the first line of five Wilds by id is the spin's <see cref="SpinOutcome.PoolOrPay"/>, paid 8,000 line stakes
    /// until the spin settles against the jackpot; every other line of five Wilds pays its 8,000 (lead 2026-12-15, Q2).
    /// </summary>
    public SpinOutcome Evaluate(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(lines);
        var played = lines.Order().ToArray();
        var reads = new LineRead[played.Length];
        var fiveWilds = new bool[played.Length];
        Span<short> cells = stackalloc short[ReelCount];
        for (var at = 0; at < played.Length; at++)
        {
            Cells(symbols, TheLines[played[at]], cells);
            reads[at] = Pays.Read(cells);
            fiveWilds[at] = !cells.ContainsAnyExcept(Wild);
        }

        var pops = reads.Any(read => read.Pops);
        var wins = new List<LineWin>();
        long won = 0;
        var popped = false;
        LineWin? poolOrPay = null;
        for (var at = 0; at < played.Length; at++)
        {
            var read = reads[at];
            if (read.Pops && !popped)
            {
                popped = true;
                wins.Add(new LineWin(played[at], 0, Jackpot: true));
                continue;
            }

            if (read.RateBp > 0)
            {
                var win = new LineWin(played[at], PayRates.Pay(stake, read.RateBp), Jackpot: false);
                won = checked(won + win.Amount);
                wins.Add(win);
                if (fiveWilds[at] && !pops && poolOrPay is null)
                {
                    poolOrPay = win;
                }
            }
        }

        return Outcome(symbols, wins, won, popped) with { PoolOrPay = poolOrPay };
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The grid as in <c>sbs</c>, as the Sunwin version lays it; the generation-B wire's history detail is the dialect's to check.</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;
}
