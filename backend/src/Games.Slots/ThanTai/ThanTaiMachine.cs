namespace Games.Slots.ThanTai;

/// <summary>
/// Thần Tài (gid 204, the client's ASPHALT, bundle slot_thantai): five reels of three rows and 25 lines picked by the player,
/// each paid on the line's stake (thantai_bangthuong_2.png, _3.png). Scatters anywhere award free spins, bonus symbols
/// anywhere open Lucky Cat Treasure, and a win may be gambled on X2 (thantai_bangthuong_4.png). Wire: docs/HOP-DONG-SLOT-LON.md
/// §10; rules as approved: docs/THIET-KE-SLOT-LON.md §2–§3.
/// </summary>
public sealed class ThanTaiMachine : ISlotMachine
{
    public const short Gid = 204;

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

    private const int ReelCount = 5;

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

    /// <summary>
    /// The table of thantai_bangthuong_2.png and _3.png: pays by run length (index = run), as whole multiples of the line's stake.
    /// The Wild's "2 - 8, 2 - 50, 2 - 1000, 2 - 5000" reads as 2, 3, 4, 5 Wilds (Q4); it stands for all but the Jackpot, the
    /// Scatter and the bonus symbol (Q5). Five Jackpots pop the jackpot; read without the pop, they pay as four.
    /// </summary>
    public static readonly LinePays Pays = new(
        Wild,
        Jackpot,
        new Dictionary<short, int[]>
        {
            [Wild] = [0, 0, 8, 50, 1000, 5000],
            [Jackpot] = [0, 0, 4, 25, 100, 0],
            [Toad] = [0, 0, 0, 20, 75, 500],
            [Coins] = [0, 0, 0, 16, 60, 375],
            [Firecracker] = [0, 0, 0, 12, 45, 275],
            [Ace] = [0, 0, 0, 10, 30, 150],
            [King] = [0, 0, 0, 5, 25, 50],
            [Queen] = [0, 0, 0, 3, 10, 25],
            [Jack] = [0, 0, 0, 2, 5, 10],
        },
        [Toad, Coins, Firecracker, Ace, King, Queen, Jack]);

    /// <summary>
    /// One table for every reel, parts of a thousand: the lane's proposal for the approved return of ~93.5% with the jackpot
    /// (Q2), reckoned exactly by the tests (ThanTaiRtpTests). Data: the client knows none of it.
    /// </summary>
    public static readonly WeightedSymbols Reel = new(
        (Wild, 90),
        (Jackpot, 56),
        (Toad, 45),
        (Coins, 54),
        (Firecracker, 63),
        (Ace, 99),
        (King, 138),
        (Queen, 176),
        (Jack, 217),
        (Scatter, 40),
        (LuckyCat, 22));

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

    private static readonly WeightedSymbols[] Reels = [Reel, Reel, Reel, Reel, Reel];

    public short GameId => Gid;

    /// <summary>The client's chip_values without the trial's (ASFullScreenGameView.ts:182).</summary>
    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    // Typed as the interface's own: a property of another type would not implement it, and the interface's default (none)
    // would answer instead, silently.
    public ISlotBonus Bonus => LuckyCatTreasure;

    public Gamble Gamble => X2;

    public bool HasFreeSpins => true;

    /// <summary>No jackpot bots for the big slots in this lane (docs/THIET-KE-SLOT-LON.md Q14).</summary>
    public bool JackpotBots => false;

    /// <summary>The scatters anywhere: 3, 4, 5 or more award 3, 6, 18 free spins (thantai_bangthuong_2.png).</summary>
    public static int FreeSpinsFor(int scatters) => scatters switch
    {
        < 3 => 0,
        3 => 3,
        4 => 6,
        _ => 18,
    };

    /// <summary>The line's stake on each line named: ASFullScreenGameView.ts:218-220.</summary>
    public long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && LineGrid.AreLines(lines, TheLines.Length) ? stake * lines.Count : null;

    public IReadOnlyList<short> Draw(IRandomSource random) => LineGrid.Draw(Reels, random);

    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        var symbols = LineGrid.Draw(Reels, random);
        var line = TheLines[lines[random.NextBelow(lines.Count)]];
        for (var reel = 0; reel < ReelCount; reel++)
        {
            symbols[line[reel] * ReelCount + reel] = Jackpot;
        }

        return symbols;
    }

    public bool Accepts(IReadOnlyList<short> symbols) => LineGrid.Accepts(Reels, symbols);

    public SpinOutcome Evaluate(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(lines);
        var wins = new List<LineWin>();
        long won = 0;
        var popped = false;
        Span<short> cells = stackalloc short[ReelCount];
        foreach (var id in lines.Order())
        {
            var line = TheLines[id];
            for (var reel = 0; reel < ReelCount; reel++)
            {
                cells[reel] = LineGrid.Cell(symbols, ReelCount, reel, line[reel]);
            }

            var read = Pays.Read(cells);
            if (read.Pops && !popped)
            {
                // One pop a spin (Q3); a further line of five Jackpots pays as four.
                popped = true;
                wins.Add(new LineWin(id, 0, Jackpot: true));
                continue;
            }

            if (read.RateBp > 0)
            {
                var amount = PayRates.Pay(stake, read.RateBp);
                won = checked(won + amount);
                wins.Add(new LineWin(id, amount, Jackpot: false));
            }
        }

        var cats = LineGrid.Count(symbols, LuckyCat);
        return new SpinOutcome(wins, won, popped)
        {
            FreeSpins = FreeSpinsFor(LineGrid.Count(symbols, Scatter)),
            BonusSymbols = cats >= LuckyCatTreasure.LeastSymbols ? cats : 0,
        };
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The grid as in <c>sbs</c>: the detail puts symbol n in cell n and draws a line through cell reel + 5 × row (ASBetHistoryDetail.ts:45-90).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;
}
