namespace Games.Slots.ThuyCung;

/// <summary>
/// Thủy Cung (gid 205, bundle slot_thuycung): five reels of three rows and 20 lines picked by the player, each paid on the line's
/// stake (bangthuong_1..3.png). No Wild. Every symbol counts on a line, from the first reel rightwards (TC1, TC2): bonus bottles
/// pay and open "Kho báu" (TC3), free spin clams award free spins (TC4), five Jackpots pop the jackpot (TC6). No X2. Wire:
/// docs/HOP-DONG-SLOT-LON.md §11; rules as approved: docs/THIET-KE-SLOT-LON.md §16.
/// </summary>
public sealed class ThuyCungMachine : ISlotMachine
{
    public const short Gid = 205;

    // The codes of thuycung_symbol_<bet>_<code>.png (MIB_SlotMachineItemView.ts:35-50, 68).

    /// <summary>The bonus symbol: the bottle (BONUS on the pay table). Three or more on a line open "Kho báu".</summary>
    public const short Bottle = 0;

    /// <summary>The trident: five on a line pop the jackpot.</summary>
    public const short Jackpot = 1;

    /// <summary>The stake's mascot: a worm in a shell at 100, a lobster at 1,000, a lantern fish at 10,000 (only its picture changes).</summary>
    public const short Mascot = 2;

    public const short Anglerfish = 3;
    public const short OrangeFish = 4;
    public const short Shell = 5;

    /// <summary>The free spins symbol: the clam with its pearl (FREE on the pay table).</summary>
    public const short Clam = 6;

    private const int ReelCount = 5;

    /// <summary>
    /// Each line's row on reels 1 to 5, row 0 the bottom one, indexed by the client's lid: line n is lid n − 1. Read off the line
    /// picker's pictures chondong/btn1_line_n.png and btn2_line_n.png (docs/HOP-DONG-SLOT-LON.md §11.4); the client takes them
    /// from 1300's <c>ls</c> and draws nothing else.
    /// </summary>
    private static readonly int[][] TheLines =
    [
        [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [0, 0, 0, 0, 0], [1, 1, 2, 1, 1], [1, 1, 0, 1, 1],
        [2, 2, 1, 2, 2], [0, 0, 1, 0, 0], [2, 0, 2, 0, 2], [0, 2, 0, 2, 0], [1, 2, 0, 2, 1],
        [0, 1, 2, 1, 0], [2, 1, 0, 1, 2], [1, 0, 1, 2, 1], [1, 2, 1, 0, 1], [0, 1, 1, 1, 0],
        [2, 1, 1, 1, 2], [1, 0, 0, 0, 1], [1, 2, 2, 2, 1], [0, 0, 1, 2, 2], [2, 2, 1, 0, 0],
    ];

    /// <summary>
    /// The pay table of bangthuong_1..3.png: pays by run length (index = run), as whole multiples of the line's stake. The bottle
    /// pays too (TC3); the clam pays free spins, not money (<see cref="FreeSpinsFor"/>). Five Jackpots pop the jackpot; read
    /// without the pop, they pay as four.
    /// </summary>
    public static readonly LinePays Pays = new(
        null,
        Jackpot,
        new Dictionary<short, int[]>
        {
            [Bottle] = [0, 0, 0, 1, 5, 8000],
            [Jackpot] = [0, 0, 0, 5, 30, 0],
            [Mascot] = [0, 0, 0, 4, 20, 500],
            [Anglerfish] = [0, 0, 0, 3, 16, 200],
            [OrangeFish] = [0, 0, 0, 2, 10, 75],
            [Shell] = [0, 0, 0, 0, 5, 30],
        },
        []);

    /// <summary>
    /// One table for every reel, parts of a thousand: the lane's proposal for the approved return of ~93.5% with the jackpot
    /// (TC8), reckoned by the tests (ThuyCungRtpTests). With no Wild and a table that pays three of a kind ×2 to ×5, the shell
    /// carries the base game. Data: the client knows none of it.
    /// </summary>
    public static readonly WeightedSymbols Reel = new(
        (Bottle, 80),
        (Jackpot, 55),
        (Mascot, 45),
        (Anglerfish, 65),
        (OrangeFish, 153),
        (Shell, 457),
        (Clam, 145));

    /// <summary>
    /// "Kho báu" (TC5, §16.1): 3–5 items on a run of 3 bottles, 6–9 on 4, 10–14 on 5 (16 at the most to click them all); a
    /// pearl holds 5, 8, 10 line stakes by the round's size; one of six pots, holding 60 to 400 line stakes, comes into 60%, 80%,
    /// every round by size; 0 to 3 compasses, weighed so the game returns the approved ~93.5% exactly (TC8, ThuyCungRtpTests:
    /// 93.50%; review C9 found 50/30/15/5 gave 93.92%).
    /// </summary>
    public static readonly TreasureBonus Treasure = new(
        [
            new TreasureBonus.Size(3, new WeightedSymbols((3, 4), (4, 3), (5, 2)), Pearl: 5, PotPercent: 60),
            new TreasureBonus.Size(4, new WeightedSymbols((6, 4), (7, 3), (8, 2), (9, 1)), Pearl: 8, PotPercent: 80),
            new TreasureBonus.Size(5, new WeightedSymbols((10, 3), (11, 3), (12, 2), (13, 1), (14, 1)), Pearl: 10, PotPercent: 100),
        ],
        pots: [60, 100, 120, 180, 250, 400],
        compassWeights: [55, 28, 13, 4]);

    private static readonly WeightedSymbols[] Reels = [Reel, Reel, Reel, Reel, Reel];

    public short GameId => Gid;

    /// <summary>The client's bet_array without the trial's (MIBFullScreenGameView.ts:199).</summary>
    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    // Typed as the interface's own: a property of another type would not implement it, and the interface's default (none)
    // would answer instead, silently.
    public ISlotBonus Bonus => Treasure;

    public bool HasFreeSpins => true;

    /// <summary>No jackpot bots for the big slots in this lane (docs/THIET-KE-SLOT-LON.md Q14).</summary>
    public bool JackpotBots => false;

    /// <summary>A run of clams on a line: 3, 4, 5 award 1, 5, 15 free spins (the "×" of the pay table, TC4).</summary>
    public static int FreeSpinsFor(int clams) => clams switch
    {
        < 3 => 0,
        3 => 1,
        4 => 5,
        _ => 15,
    };

    /// <summary>The line's stake on each line named: MIBFullScreenGameView.ts:236-238.</summary>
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
        var freeSpins = 0;
        var bottles = 0;
        Span<short> cells = stackalloc short[ReelCount];
        foreach (var id in lines.Order())
        {
            var line = TheLines[id];
            for (var reel = 0; reel < ReelCount; reel++)
            {
                cells[reel] = LineGrid.Cell(symbols, ReelCount, reel, line[reel]);
            }

            // The clams and the bottles of the line, from its first reel: the best line of each decides, not their sum (TC3, TC4).
            freeSpins = Math.Max(freeSpins, FreeSpinsFor(RunOf(cells, Clam)));
            bottles = Math.Max(bottles, RunOf(cells, Bottle));

            var read = Pays.Read(cells);
            if (read.Pops && !popped)
            {
                // One pop a spin (TC6); a further line of five Jackpots pays as four.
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

        return new SpinOutcome(wins, won, popped)
        {
            FreeSpins = freeSpins,
            BonusSymbols = bottles >= 3 ? bottles : 0,
        };
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The ranking's "Loại" (TC9): a pop first, then a treasure round, else a win.</summary>
    public string Describe(IReadOnlyList<short> symbols, bool jackpot, bool bonus) => jackpot ? "Nổ Hũ" : bonus ? "Kho Báu" : "Thắng";

    /// <summary>The grid as in <c>sbs</c>: the detail puts symbol n in cell n and draws a line through cell reel + 5 × row (MIBBetHistoryDetail.ts:45-90).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;

    /// <summary>How far a symbol runs on a line from its first reel: 0 when the first cell is another.</summary>
    private static int RunOf(ReadOnlySpan<short> cells, short symbol)
    {
        var run = 0;
        foreach (var cell in cells)
        {
            if (cell != symbol)
            {
                break;
            }

            run++;
        }

        return run;
    }
}
