namespace Games.Slots.Avenger;

/// <summary>
/// Avenger (gid 218, the client's DIABLO, bundle slot_avenger): five reels of three rows and its 20 lines, always all of them, each paid on the
/// line's stake (avenger_bangthuong_2.png). Two Wilds, each on its own reel and covering it whole once it shows (AV2): Captain Marvel on reel 2,
/// Iron Man on reel 4; they stand for every symbol but the free spins one, the jackpot included (AV3). Jackpots on reels 1, 3, 5 alone: Jackpot ·
/// Wild · Jackpot · Wild · Jackpot on a line pops the jackpot, once a spin (AV4). Bonus symbols open the six-stone round, free spin symbols award
/// free spins, both anywhere on the grid (AV6, AV8). No X2. Rules alone, kept as the base of a portal version (docs/KE-HOACH-DON-SUNWIN.md §10):
/// not in <see cref="SlotMachines.All"/>, so no host serves this gid. The wire it was served on: docs/HOP-DONG-SLOT-LON.md §13; rules as approved:
/// docs/THIET-KE-SLOT-LON.md §17.
/// </summary>
public sealed class AvengerMachine : ISlotMachine
{
    public const short Gid = 218;

    // The codes of avenger_symbol_1_<code>.png (Diablo_SlotMachineItemView.ts:29-35, 112-114).

    /// <summary>Captain Marvel: the Wild of reel 2 alone.</summary>
    public const short WildMarvel = 0;

    /// <summary>Iron Man's helmet: the Wild of reel 4 alone.</summary>
    public const short WildIronMan = 1;

    /// <summary>The Avengers' A: on reels 1, 3, 5 alone, the jackpot's pattern with the two Wilds.</summary>
    public const short Jackpot = 2;

    public const short SpiderMan = 3;
    public const short BlackWidow = 4;
    public const short Rocket = 5;
    public const short Groot = 6;
    public const short AntMan = 7;
    public const short Hammer = 8;
    public const short Shield = 9;
    public const short Eye = 10;
    public const short Crystal = 11;
    public const short Hulk = 12;

    /// <summary>The Infinity Gauntlet: the bonus symbol, counted anywhere.</summary>
    public const short Gauntlet = 13;

    /// <summary>Iron Man: the free spins symbol, counted anywhere.</summary>
    public const short Free = 14;

    /// <summary>Every line, always: the client has no line picker (AV9).</summary>
    public const int LineCount = 20;

    private const int ReelCount = 5;

    /// <summary>
    /// Each line's row on reels 1 to 5, row 0 the bottom one, indexed by the client's lid: line n is lid n − 1, read off avenger_bangthuong_5.png
    /// (docs/HOP-DONG-SLOT-LON.md §13.4). Line 1 is the TOP row - not Thần Tài's middle one.
    /// </summary>
    private static readonly int[][] TheLines =
    [
        [2, 2, 2, 2, 2], [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0],
        [1, 2, 1, 2, 1], [1, 0, 1, 0, 1], [2, 1, 2, 1, 2], [0, 1, 0, 1, 0], [1, 2, 2, 2, 1],
        [1, 0, 0, 0, 1], [0, 0, 1, 0, 0], [2, 2, 1, 2, 2], [0, 1, 1, 1, 0], [2, 1, 1, 1, 2],
        [2, 0, 2, 0, 2], [0, 2, 0, 2, 0], [1, 1, 2, 1, 1], [1, 1, 0, 1, 1], [0, 0, 2, 0, 0],
    ];

    /// <summary>The reels a Jackpot lies on, and where the pattern wants it.</summary>
    private static readonly int[] JackpotReels = [0, 2, 4];

    /// <summary>The reels a Wild lies on: reel 2 Captain Marvel's, reel 4 Iron Man's.</summary>
    private static readonly int[] WildReels = [1, 3];

    /// <summary>
    /// The pay table of avenger_bangthuong_2.png: pays by run length (index = run), as whole multiples of the line's stake; Spider-Man from two.
    /// A line is read with Iron Man as Captain Marvel (<see cref="ReadLine"/>): the two Wilds alike (AV1). The Wild and the Jackpot pay nothing on
    /// their own; the jackpot's pattern is this machine's (<see cref="IsPopLine"/>), not five Jackpots.
    /// </summary>
    public static readonly LinePays Pays = new(
        WildMarvel,
        Jackpot,
        new Dictionary<short, int[]>
        {
            [WildMarvel] = [0, 0, 0, 0, 0, 0],
            [Jackpot] = [0, 0, 0, 0, 0, 0],
            [SpiderMan] = [0, 0, 2, 40, 200, 1000],
            [BlackWidow] = [0, 0, 0, 30, 100, 400],
            [Rocket] = [0, 0, 0, 30, 100, 400],
            [Groot] = [0, 0, 0, 20, 100, 250],
            [AntMan] = [0, 0, 0, 20, 100, 250],
            [Hammer] = [0, 0, 0, 10, 35, 200],
            [Shield] = [0, 0, 0, 5, 30, 150],
            [Eye] = [0, 0, 0, 5, 30, 150],
            [Crystal] = [0, 0, 0, 5, 20, 50],
            [Hulk] = [0, 0, 0, 5, 20, 50],
        },
        [SpiderMan, BlackWidow, Rocket, Groot, AntMan, Hammer, Shield, Eye, Crystal, Hulk]);

    /// <summary>
    /// Each reel's table: the paying symbols, the bonus and free spin symbols alike on every reel; the Jackpot on reels 1, 3, 5, each Wild on its
    /// own reel (avenger_bangthuong_1.png). The lane's weights for the approved return of ~93.5% with the jackpot (AV11), reckoned exactly by
    /// AvengerRtpTests. Data: the client knows none of it.
    /// </summary>
    public static readonly IReadOnlyList<WeightedSymbols> Reels =
    [
        ReelOf(Jackpot, 70),
        ReelOf(WildMarvel, 45),
        ReelOf(Jackpot, 70),
        ReelOf(WildIronMan, 45),
        ReelOf(Jackpot, 70),
    ];

    /// <summary>
    /// "Bonus Game" (AV6, AV7): 4 bonus symbols open it at rate ×1, 5 or more at ×2; 3 to 6 items, each count likelier than the next (6 : 5 : 4 : 3),
    /// each item holding 1, 2, 3, 5 or 8 line stakes: rate × Σ prices is 96 line stakes at the most, within the "5 times the total bet" of
    /// avenger_bangthuong_3.png.
    /// </summary>
    public static readonly StoneBonus Stones = new(
        new WeightedSymbols((3, 6), (4, 5), (5, 4), (6, 3)),
        new WeightedSymbols((1, 10), (2, 20), (3, 25), (5, 25), (8, 20)),
        leastSymbols: 4,
        doubleFrom: 5);

    public short GameId => Gid;

    /// <summary>The client's bet_array without the trial's (DiabloFullScreenGameView.ts:191).</summary>
    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    // Typed as the interface's own, or the interface's default (none) would answer instead.
    public ISlotBonus Bonus => Stones;

    public bool HasFreeSpins => true;

    /// <summary>Free spin symbols anywhere: 3, 4, 5 or more award 5, 10, 20 free spins (avenger_bangthuong_4.png, AV8).</summary>
    public static int FreeSpinsFor(int frees) => frees switch
    {
        < 3 => 0,
        3 => 5,
        4 => 10,
        _ => 20,
    };

    public static bool IsWild(short symbol) => symbol is WildMarvel or WildIronMan;

    /// <summary>The line's stake on all 20 lines, each named once (AV9); any other set of lines is no bet of this version.</summary>
    public long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && lines is { Count: LineCount } && LineGrid.AreLines(lines, LineCount) ? stake * LineCount : null;

    /// <summary>A fresh draw, its Wild reels covered (AV2): what the spin shows, keeps and pays.</summary>
    public IReadOnlyList<short> Draw(IRandomSource random)
    {
        var symbols = LineGrid.Draw(Reels, random);
        Cover(symbols);
        return symbols;
    }

    /// <summary>A draw that pops on a line played: the Jackpots on its rows of reels 1, 3, 5, the two Wild reels covered.</summary>
    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        var symbols = LineGrid.Draw(Reels, random);
        var line = TheLines[lines[random.NextBelow(lines.Count)]];
        foreach (var reel in JackpotReels)
        {
            symbols[line[reel] * ReelCount + reel] = Jackpot;
        }

        for (var row = 0; row < LineGrid.Rows; row++)
        {
            symbols[row * ReelCount + 1] = WildMarvel;
            symbols[row * ReelCount + 3] = WildIronMan;
        }

        return symbols;
    }

    /// <summary>A grid this version can show: each cell one its reel holds, and each Wild reel either covered whole or without its Wild.</summary>
    public bool Accepts(IReadOnlyList<short> symbols) =>
        LineGrid.Accepts(Reels, symbols) && IsWhole(symbols, 1) && IsWhole(symbols, 3);

    /// <summary>
    /// What a covered grid (<see cref="Draw"/>, <see cref="Accepts"/>) pays at this stake on these lines: each line's best pay; the first line in
    /// lid order with the jackpot's pattern pops, others with it pay nothing; free spin and bonus symbols counted on the whole grid.
    /// </summary>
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

            if (IsPopLine(cells))
            {
                // One pop a spin; another line of the pattern pays nothing: the Jackpot has no pay of its own (AV4).
                if (!popped)
                {
                    popped = true;
                    wins.Add(new LineWin(id, 0, Jackpot: true));
                }

                continue;
            }

            var read = ReadLine(cells);
            if (read.RateBp > 0)
            {
                var amount = PayRates.Pay(stake, read.RateBp);
                won = checked(won + amount);
                wins.Add(new LineWin(id, amount, Jackpot: false));
            }
        }

        var gauntlets = LineGrid.Count(symbols, Gauntlet);
        return new SpinOutcome(wins, won, popped)
        {
            FreeSpins = FreeSpinsFor(LineGrid.Count(symbols, Free)),
            BonusSymbols = Stones.RateFor(gauntlets) > 0 ? gauntlets : 0,
        };
    }

    /// <summary>A line's cells as the pay table reads them: Iron Man read as Captain Marvel, the two Wilds alike (AV1).</summary>
    public static LineRead ReadLine(ReadOnlySpan<short> cells)
    {
        Span<short> read = stackalloc short[cells.Length];
        for (var at = 0; at < cells.Length; at++)
        {
            read[at] = cells[at] == WildIronMan ? WildMarvel : cells[at];
        }

        return Pays.Read(read);
    }

    /// <summary>Jackpot · Wild · Jackpot · Wild · Jackpot (avenger_bangthuong_1.png).</summary>
    public static bool IsPopLine(ReadOnlySpan<short> cells) =>
        cells[0] == Jackpot && IsWild(cells[1]) && cells[2] == Jackpot && IsWild(cells[3]) && cells[4] == Jackpot;

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The covered grid as in <c>sbs</c>: the detail puts symbol n in cell n (DiabloBetHistoryDetail.ts:48-103).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;

    private static WeightedSymbols ReelOf(short special, int weight) => new(
        (special, weight),
        (SpiderMan, 15),
        (BlackWidow, 20),
        (Rocket, 20),
        (Groot, 30),
        (AntMan, 30),
        (Hammer, 50),
        (Shield, 115),
        (Eye, 115),
        (Crystal, 380),
        (Hulk, 380),
        (Gauntlet, 80),
        (Free, 55));

    /// <summary>A Wild reel, any of whose cells shows its Wild, turned whole into it (AV2).</summary>
    private static void Cover(short[] symbols)
    {
        foreach (var reel in WildReels)
        {
            var wild = reel == 1 ? WildMarvel : WildIronMan;
            var shows = false;
            for (var row = 0; row < LineGrid.Rows; row++)
            {
                shows |= symbols[row * ReelCount + reel] == wild;
            }

            if (shows)
            {
                for (var row = 0; row < LineGrid.Rows; row++)
                {
                    symbols[row * ReelCount + reel] = wild;
                }
            }
        }
    }

    private static bool IsWhole(IReadOnlyList<short> symbols, int reel)
    {
        var wilds = 0;
        for (var row = 0; row < LineGrid.Rows; row++)
        {
            wilds += IsWild(symbols[row * ReelCount + reel]) ? 1 : 0;
        }

        return wilds is 0 or LineGrid.Rows;
    }
}
