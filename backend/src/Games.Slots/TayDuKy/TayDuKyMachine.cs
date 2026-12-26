namespace Games.Slots.TayDuKy;

/// <summary>
/// Tây Du Ký as the Hitclub and Go88 clients play it (gid 218 to them, bundle slottayduky, scene SlotTayDuKy; rules:
/// docs/cong/go88/HOP-DONG-SLOT-LON.md §4): five reels of three rows and its 20 lines, always all of them, each paid on the line's stake
/// ("Tiền thắng sẽ được nhân với giá trị mức cược", the help page's trang1). Two Wilds, each on its own reel and covering it whole once it
/// shows: the Monkey King on reel 2, the Tang Monk on reel 4 (trang2). They stand for every other symbol - the Jackpot and the Free symbol
/// included, for trang2 names no exception - but a free spin is awarded only by Free symbols themselves ("không tính WILD và JACKPOT",
/// trang4). Jackpots on reels 1, 3, 5 alone: Jackpot · Wild · Jackpot · Wild · Jackpot on a line pops the jackpot, once a spin (trang2).
/// Bonus symbols open the three-gift round and Free symbols award free spins, both anywhere on the grid (trang3, trang4). No X2: its scene
/// holds no such component.
/// <para>
/// The same shape as Sunwin's Avenger (Games.Slots/Avenger), which it is drawn over, and the pay table of its ten paying symbols is the
/// same to the number; three rules are its own: the Free symbol pays a line too, its free spins are 5 / 6 / 7 rather than 5 / 10 / 20,
/// and its line 1 is the MIDDLE row, not the top one. So it runs as its own version under its own canonical id, not as Avenger's 218.
/// </para>
/// </summary>
public sealed class TayDuKyMachine(short gameId) : ISlotMachine
{
    // The codes the client animates by (T682/AVGItemsController.ts:11-57 of Go88; Hitclub's T683 the same).

    /// <summary>The Monkey King (Tôn Ngộ Không): the Wild of reel 2 alone.</summary>
    public const short WildMonkeyKing = 0;

    /// <summary>The Tang Monk (Đường Tăng): the Wild of reel 4 alone.</summary>
    public const short WildTangMonk = 1;

    /// <summary>The golden scroll: on reels 1, 3, 5 alone, the jackpot's pattern with the two Wilds.</summary>
    public const short Jackpot = 2;

    /// <summary>The golden circlet (Vòng Kim Cô): the top payer, and the only symbol that pays from two.</summary>
    public const short Circlet = 3;

    /// <summary>Pigsy (Trư Bát Giới).</summary>
    public const short Pigsy = 4;

    /// <summary>Sandy (Sa Tăng).</summary>
    public const short Sandy = 5;

    /// <summary>The peach (quả đào).</summary>
    public const short Peach = 6;

    /// <summary>The lotus (hoa sen).</summary>
    public const short Lotus = 7;

    public const short Ace = 8;
    public const short King = 9;
    public const short Queen = 10;
    public const short Jack = 11;
    public const short Ten = 12;

    /// <summary>The bonus symbol, counted anywhere: it opens the round of gifts.</summary>
    public const short BonusSymbol = 13;

    /// <summary>The free spins symbol, counted anywhere; it pays a line of its own too (trang1).</summary>
    public const short Free = 14;

    /// <summary>Every line, always: the client has no line picker ("Game không hỗ trợ chế độ chọn dòng", AVGController.ts:504-506).</summary>
    public const int LineCount = 20;

    private const int ReelCount = 5;

    /// <summary>
    /// The lines as the client numbers and draws them, copied as they stand: lid k is <c>linesData[k]</c> of
    /// subgames/slottayduky/scripts/T682/AVGLinesBgController.ts:10 (Go88; Hitclub's the same, and the history's
    /// T682/LSCView_TayDuKy.ts:33, LSHView_TayDuKy.ts:33). There row 0 is the TOP one, and the help page's trang5 draws these same
    /// 20 shapes, checked cell by cell. Line 1 (lid 0) is the MIDDLE row - not Avenger's top one.
    /// </summary>
    private static readonly int[][] ClientLines =
    [
        [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 2, 2, 2, 2], [0, 1, 2, 1, 0], [2, 1, 0, 1, 2],
        [1, 0, 1, 0, 1], [1, 2, 1, 2, 1], [0, 1, 0, 1, 0], [2, 1, 2, 1, 2], [1, 0, 0, 0, 1],
        [1, 2, 2, 2, 1], [2, 2, 1, 2, 2], [0, 0, 1, 0, 0], [2, 1, 1, 1, 2], [0, 1, 1, 1, 0],
        [0, 2, 0, 2, 0], [2, 0, 2, 0, 2], [1, 1, 0, 1, 1], [1, 1, 2, 1, 1], [2, 2, 0, 2, 2],
    ];

    /// <summary>
    /// Each line's row on reels 1 to 5, row 0 the bottom one as the grid's symbols lie (the client lays a reel's first symbol at the
    /// bottom, T073/ColumnController.ts:93-101): the client's row read from the other end.
    /// </summary>
    private static readonly int[][] TheLines = [.. ClientLines.Select(line => line.Select(row => 2 - row).ToArray())];

    /// <summary>The reels a Jackpot lies on, and where the pattern wants it.</summary>
    private static readonly int[] JackpotReels = [0, 2, 4];

    /// <summary>The reels a Wild lies on: reel 2 the Monkey King's, reel 4 the Tang Monk's.</summary>
    private static readonly int[] WildReels = [1, 3];

    /// <summary>
    /// The pay table of the help page's trang1 (_atlas/huongdan.plist, cut and read): pays by run length (index = run), as whole
    /// multiples of the line's stake; the circlet from two, the Free symbol from three. A line is read with the Tang Monk as the Monkey
    /// King (<see cref="ReadLine"/>): the two Wilds alike. The Wild and the Jackpot pay nothing on their own; a full run of the Jackpot
    /// symbol - which only the Wilds can fill on reels 2 and 4 - is the pop.
    /// </summary>
    public static readonly LinePays Pays = new(
        WildMonkeyKing,
        Jackpot,
        new Dictionary<short, int[]>
        {
            [WildMonkeyKing] = [0, 0, 0, 0, 0, 0],
            [Jackpot] = [0, 0, 0, 0, 0, 0],
            [Circlet] = [0, 0, 2, 40, 200, 1000],
            [Pigsy] = [0, 0, 0, 30, 100, 400],
            [Sandy] = [0, 0, 0, 30, 100, 400],
            [Peach] = [0, 0, 0, 20, 100, 250],
            [Lotus] = [0, 0, 0, 20, 100, 250],
            [Ace] = [0, 0, 0, 10, 35, 200],
            [King] = [0, 0, 0, 5, 30, 150],
            [Queen] = [0, 0, 0, 5, 30, 150],
            [Jack] = [0, 0, 0, 5, 20, 50],
            [Ten] = [0, 0, 0, 5, 20, 50],
            [Free] = [0, 0, 0, 40, 100, 200],
        },
        [Jackpot, Circlet, Pigsy, Sandy, Peach, Lotus, Ace, King, Queen, Jack, Ten, Free],
        wildStandsForJackpot: true);

    /// <summary>
    /// Each reel's table: the paying symbols, the bonus and free spin symbols alike on every reel; the Jackpot on reels 1, 3, 5, each Wild
    /// on its own reel (trang2). The client knows none of it. Avenger's weights, with the Jackpot at 72 and the two lowest payers at 385,
    /// for the return the lead approved on 2026-12-27 (94-95% with the jackpot), reckoned exactly by TayDuKyRtpTests.
    /// </summary>
    public static readonly IReadOnlyList<WeightedSymbols> Reels =
    [
        ReelOf(Jackpot, 72),
        ReelOf(WildMonkeyKing, 45),
        ReelOf(Jackpot, 72),
        ReelOf(WildTangMonk, 45),
        ReelOf(Jackpot, 72),
    ];

    /// <summary>
    /// The round of gifts (trang3): 4 bonus symbols or more open it - "nhiều hơn 3 con", read as it is written, as Avenger's same words
    /// were. Three gifts, which is all the client opens before it closes the round (T682/AVGMinigameController.ts:84-89), each holding
    /// 2, 4, 8, 16 or 32 line stakes; the round never doubles, because the client prints a gift as its price × the line stake WITHOUT the
    /// round's rate (:65-70) while its board prints <c>m</c>, and a rate above 1 would make the two disagree. Three gifts of 32 are 96
    /// line stakes: within the "tổng giải thưởng có thể lên gấp 5 lần tổng tiền cược" of trang3 (5 × 20 line stakes = 100).
    /// </summary>
    public static readonly StoneBonus Gifts = new(
        new WeightedSymbols((3, 1)),
        new WeightedSymbols((2, 35), (4, 30), (8, 20), (16, 12), (32, 3)),
        leastSymbols: 4,
        doubleFrom: null);

    public short GameId => gameId;

    /// <summary>The three stakes its rooms pick, in the order the client labels them (betTexts, AVGController.ts:92).</summary>
    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    // Typed as the interface's own, or the interface's default (none) would answer instead.
    public ISlotBonus Bonus => Gifts;

    public bool HasFreeSpins => true;

    /// <summary>Free symbols anywhere: 3, 4, 5 or more award 5, 6, 7 free spins (trang4). Avenger's are 5, 10, 20 - not these.</summary>
    public static int FreeSpinsFor(int frees) => frees switch
    {
        < 3 => 0,
        3 => 5,
        4 => 6,
        _ => 7,
    };

    public static bool IsWild(short symbol) => symbol is WildMonkeyKing or WildTangMonk;

    /// <summary>The line's stake on all 20 lines, each named once; any other set of lines is no bet of this version.</summary>
    public long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && lines is { Count: LineCount } && LineGrid.AreLines(lines, LineCount) ? stake * LineCount : null;

    /// <summary>A fresh draw, its Wild reels covered: what the spin shows, keeps and pays.</summary>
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
            symbols[row * ReelCount + 1] = WildMonkeyKing;
            symbols[row * ReelCount + 3] = WildTangMonk;
        }

        return symbols;
    }

    /// <summary>A grid this version can show: each cell one its reel holds, and each Wild reel either covered whole or without its Wild.</summary>
    public bool Accepts(IReadOnlyList<short> symbols) =>
        LineGrid.Accepts(Reels, symbols) && IsWhole(symbols, 1) && IsWhole(symbols, 3);

    /// <summary>
    /// What a covered grid (<see cref="Draw"/>, <see cref="Accepts"/>) pays at this stake on these lines: each line's best pay; the first
    /// line in lid order with the jackpot's pattern pops, others with it pay nothing; free spin and bonus symbols counted on the whole grid,
    /// each only where it shows itself (a Wild under the cover is a Wild, never a Free).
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

            var read = ReadLine(cells);
            if (read.Pops)
            {
                // One pop a spin; another line of the pattern pays nothing: the Jackpot has no pay of its own.
                if (!popped)
                {
                    popped = true;
                    wins.Add(new LineWin(id, 0, Jackpot: true));
                }

                continue;
            }

            if (read.RateBp > 0)
            {
                var amount = PayRates.Pay(stake, read.RateBp);
                won = checked(won + amount);
                wins.Add(new LineWin(id, amount, Jackpot: false));
            }
        }

        var bonuses = LineGrid.Count(symbols, BonusSymbol);
        return new SpinOutcome(wins, won, popped)
        {
            FreeSpins = FreeSpinsFor(LineGrid.Count(symbols, Free)),
            BonusSymbols = Gifts.RateFor(bonuses) > 0 ? bonuses : 0,
        };
    }

    /// <summary>A line's cells as the pay table reads them: the Tang Monk read as the Monkey King, the two Wilds alike (trang2).</summary>
    public static LineRead ReadLine(ReadOnlySpan<short> cells)
    {
        Span<short> read = stackalloc short[cells.Length];
        for (var at = 0; at < cells.Length; at++)
        {
            read[at] = cells[at] == WildTangMonk ? WildMonkeyKing : cells[at];
        }

        return Pays.Read(read);
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The covered grid as in <c>sbs</c>: the history detail puts symbol n in cell n (T682/LSCView_TayDuKy.ts:60-66).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;

    private static WeightedSymbols ReelOf(short special, int weight) => new(
        (special, weight),
        (Circlet, 15),
        (Pigsy, 20),
        (Sandy, 20),
        (Peach, 30),
        (Lotus, 30),
        (Ace, 50),
        (King, 115),
        (Queen, 115),
        (Jack, 385),
        (Ten, 385),
        (BonusSymbol, 80),
        (Free, 55));

    /// <summary>A Wild reel, any of whose cells shows its Wild, turned whole into it (trang2: "khi xuất hiện sẽ bao phủ toàn vị trí").</summary>
    private static void Cover(short[] symbols)
    {
        foreach (var reel in WildReels)
        {
            var wild = reel == 1 ? WildMonkeyKing : WildTangMonk;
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
