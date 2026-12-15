namespace Games.Slots.ThanTai;

/// <summary>
/// What every Thần Tài version shares (Sunwin's client ASPHALT, bundle slot_thantai; the Hitclub and Go88 clients' T750/ThanTaiController.ts,
/// docs/cong/SO-LUAT-NHOM-A.md §22): five reels of three rows, the symbols' codes, the 25 lines picked by the player and each paid on
/// the line's stake, the scatters' free spins, Lucky Cat Treasure, X2 and the stakes. A version is its pay table, its reels and how it
/// reads its lines; no gid here. Rules as approved: docs/THIET-KE-SLOT-LON.md §2–§3.
/// </summary>
public static class ThanTaiGrid
{
    // The codes of thantai_symbol_1_<code>.png (AS_SlotMachineItemView.ts:29-39).
    public const short Wild = 0;
    public const short Jackpot = 1;
    public const short Toad = 2;
    public const short Coins = 3;
    public const short Firecracker = 4;
    public const short Ace = 5;
    public const short King = 6;
    public const short Queen = 7;
    public const short Jack = 8;
    public const short Scatter = 9;

    /// <summary>The bonus symbol (BONUS, the lucky cat): ten of it counted by the client (ASFullScreenGameView.ts:608).</summary>
    public const short LuckyCat = 10;

    public const int ReelCount = 5;

    /// <summary>
    /// Each line's row on reels 1 to 5, row 0 the bottom one (the prefab's cells sit at y 90, 270, 450), indexed by the
    /// client's lid: line n is lid n − 1. Read off thantai_bangthuong_3.png; the client takes them from 1300's <c>ls</c>.
    /// </summary>
    private static readonly int[][] TheLines =
    [
        [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [0, 0, 0, 0, 0], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0],
        [1, 2, 2, 2, 1], [1, 0, 0, 0, 1], [2, 2, 1, 0, 0], [0, 0, 1, 2, 2], [1, 2, 1, 0, 1],
        [1, 0, 1, 2, 1], [2, 1, 1, 1, 2], [0, 1, 1, 1, 0], [2, 1, 2, 1, 2], [0, 1, 0, 1, 0],
        [1, 1, 2, 1, 1], [1, 1, 0, 1, 1], [2, 2, 0, 2, 2], [0, 0, 2, 0, 0], [2, 0, 0, 0, 2],
        [0, 2, 2, 2, 0], [1, 2, 0, 2, 1], [1, 0, 2, 0, 1], [2, 0, 2, 0, 2], [0, 2, 0, 2, 0],
    ];

    public static IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    /// <summary>
    /// Lucky Cat Treasure, then Lucky Money (thantai_bangthuong_4.png): prizes before the broken lamp, as whole multiples of the
    /// total bet, then a multiplier among the three the client offers for the bonus symbols on the grid (ASBonusView.ts:117).
    /// The lamp is item 0; prizes are items 1–5 holding 1, 2, 3, 5, 10.
    /// </summary>
    public static readonly PickBonus LuckyCatTreasure = new(
        PickBonusBasis.TotalBet,
        lamp: 0,
        prizes: [(1, 1, 45), (2, 2, 30), (3, 3, 15), (4, 5, 8), (5, 10, 2)],
        picks: [(2, 30), (3, 25), (4, 18), (5, 12), (6, 8), (7, 5), (8, 2)],
        leastSymbols: 3,
        multipliers: [[1, 2, 3], [2, 3, 4], [3, 4, 5]]);

    /// <summary>Emerald X2: five winning picks at the most, then the credit is paid out (Q11).</summary>
    public static readonly Gamble X2 = new(mostPicks: 5);

    /// <summary>The client's chip_values without the trial's (ASFullScreenGameView.ts:182).</summary>
    public static IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    /// <summary>The scatters anywhere: 3, 4, 5 or more award 3, 6, 18 free spins (thantai_bangthuong_2.png).</summary>
    public static int FreeSpinsFor(int scatters) => scatters switch
    {
        < 3 => 0,
        3 => 3,
        4 => 6,
        _ => 18,
    };

    /// <summary>The line's stake on each line named: ASFullScreenGameView.ts:218-220.</summary>
    public static long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && LineGrid.AreLines(lines, TheLines.Length) ? stake * lines.Count : null;

    /// <summary>A draw from these reels with the jackpot symbol along one of <paramref name="lines"/>, picked at random.</summary>
    public static IReadOnlyList<short> DrawJackpot(IReadOnlyList<WeightedSymbols> reels, IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        var symbols = LineGrid.Draw(reels, random);
        var line = TheLines[lines[random.NextBelow(lines.Count)]];
        for (var reel = 0; reel < ReelCount; reel++)
        {
            symbols[line[reel] * ReelCount + reel] = Jackpot;
        }

        return symbols;
    }

    /// <summary>The five cells of a line, reel by reel.</summary>
    public static void Cells(IReadOnlyList<short> symbols, int line, Span<short> cells)
    {
        var rows = TheLines[line];
        for (var reel = 0; reel < ReelCount; reel++)
        {
            cells[reel] = LineGrid.Cell(symbols, ReelCount, reel, rows[reel]);
        }
    }

    /// <summary>A spin's outcome from what its lines paid, with what its scatters and bonus symbols anywhere award.</summary>
    public static SpinOutcome Outcome(IReadOnlyList<short> symbols, IReadOnlyList<LineWin> wins, long won, bool popped)
    {
        var cats = LineGrid.Count(symbols, LuckyCat);
        return new SpinOutcome(wins, won, popped)
        {
            FreeSpins = FreeSpinsFor(LineGrid.Count(symbols, Scatter)),
            BonusSymbols = cats >= LuckyCatTreasure.LeastSymbols ? cats : 0,
        };
    }
}
