namespace Games.Slots.HaiTac;

/// <summary>
/// Hải Tặc (gid 217, the client's BIGCITY, bundle slot_haitac): five reels of three rows and 25 lines picked by the player, each paid on the line's
/// stake (haitac_bangthuong_1_1.png). The Wild, on reels 2, 3, 4 alone, covers its reel whole once it shows (HT3) and stands for A to 8, never the
/// Jackpot, Free or Bonus symbol (HT1). Five Jackpots on a line pop the jackpot, once a spin (HT4); Bonus symbols anywhere open "Tìm Báu Vật" (HT5);
/// Free symbols anywhere award a chain of 8 free spins, its pay doubled for five (HT6, HT9), played with a set of symbols and a pay table of its own
/// whose Wilds stick to the end of the chain (HT7, HT8). A win may be gambled on X2, three winning picks at the most (HT10). Wire:
/// docs/HOP-DONG-SLOT-LON.md §12; rules as approved: docs/THIET-KE-SLOT-LON.md §18.
/// </summary>
public sealed class HaiTacMachine : ISlotMachine, IFreeSpinChain
{
    public const short Gid = 217;

    // The codes of haitac_symbol_1_<code>.png (BigCity_SlotMachineItemView.ts:22-47); the other two rooms draw A to 8 in pictures of their own.
    public const short Wild = 0;
    public const short Jackpot = 1;
    public const short Ace = 2;
    public const short King = 3;
    public const short Queen = 4;
    public const short Jack = 5;
    public const short Ten = 6;
    public const short Nine = 7;
    public const short Eight = 8;
    public const short Free = 9;

    /// <summary>The bonus symbol: a skull flask on a map, written BONUS (haitac_symbol_1_10.png); three or more anywhere open the bonus round.</summary>
    public const short Flask = 10;

    // The free spins' set (haitac_symbol_free_<code>.png, HT7): the same codes 0 to 8 shown as other pictures; code 0 is still the Wild, code 1 is
    // the horn, no Jackpot. The client picks the pictures by its own background; nothing on the wire says which set a spin is.
    public const short Horn = 1;
    public const short Ruby = 2;
    public const short Ring = 3;
    public const short Book = 4;
    public const short Emerald = 5;
    public const short Coin = 6;
    public const short Pouch = 7;
    public const short Scimitar = 8;

    /// <summary>The bonus round's skull: the item that ends the picking (HT5).</summary>
    public const short Skull = 0;

    public const int LineCount = 25;

    /// <summary>The free spins a chain plays: four Free symbols or more award 8 (haitac_bangthuong_3.png, HT6).</summary>
    public const int ChainSpins = 8;

    private const int ReelCount = 5;

    /// <summary>The bits of reels 2, 3, 4 in a chain's <see cref="ChainState.StickyReels"/>.</summary>
    private const int WildReelMask = (1 << 1) | (1 << 2) | (1 << 3);

    /// <summary>The reels a Wild may show on and covers: reels 2, 3, 4 (haitac_bangthuong_2.png).</summary>
    private static readonly int[] WildReels = [1, 2, 3];

    /// <summary>
    /// Each line's row on reels 1 to 5, row 0 the bottom one, indexed by the client's lid: line n is lid n − 1, as the line picker's buttons draw
    /// and number them (haitac_btn1_line_n.png, HT2; docs/HOP-DONG-SLOT-LON.md §12.4). Line 1 is the middle row. Thần Tài's table but for lids 3↔4
    /// and 9↔10. The client takes them from 1300's <c>ls</c>.
    /// </summary>
    private static readonly int[][] TheLines =
    [
        [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [0, 0, 0, 0, 0], [0, 1, 2, 1, 0], [2, 1, 0, 1, 2],
        [1, 2, 2, 2, 1], [1, 0, 0, 0, 1], [2, 2, 1, 0, 0], [0, 0, 1, 2, 2], [1, 0, 1, 2, 1],
        [1, 2, 1, 0, 1], [2, 1, 1, 1, 2], [0, 1, 1, 1, 0], [2, 1, 2, 1, 2], [0, 1, 0, 1, 0],
        [1, 1, 2, 1, 1], [1, 1, 0, 1, 1], [2, 2, 0, 2, 2], [0, 0, 2, 0, 0], [2, 0, 0, 0, 2],
        [0, 2, 2, 2, 0], [1, 2, 0, 2, 1], [1, 0, 2, 0, 1], [2, 0, 2, 0, 2], [0, 2, 0, 2, 0],
    ];

    /// <summary>
    /// The paid spins' table of haitac_bangthuong_1_1.png, one for the three rooms (HT1): pays by run length (index = run), as whole multiples of the
    /// line's stake; the Jackpot, A, K and Q from two. The Wild has no pay of its own and never shows on reel 1. Five Jackpots pop the jackpot; read
    /// without the pop, they pay as four.
    /// </summary>
    public static readonly LinePays Pays = new(
        Wild,
        Jackpot,
        new Dictionary<short, int[]>
        {
            [Wild] = [0, 0, 0, 0, 0, 0],
            [Jackpot] = [0, 0, 5, 50, 200, 0],
            [Ace] = [0, 0, 2, 15, 100, 200],
            [King] = [0, 0, 2, 10, 55, 150],
            [Queen] = [0, 0, 2, 10, 40, 100],
            [Jack] = [0, 0, 0, 5, 30, 70],
            [Ten] = [0, 0, 0, 5, 20, 55],
            [Nine] = [0, 0, 0, 3, 15, 40],
            [Eight] = [0, 0, 0, 2, 10, 30],
        },
        [Ace, King, Queen, Jack, Ten, Nine, Eight]);

    /// <summary>
    /// The free spins' table of haitac_bangthuong_3.png (HT7): three to five of a symbol, the Wild standing for all eight. No jackpot: five horns are
    /// the table's top pay, 5,000 line stakes.
    /// </summary>
    public static readonly LinePays FreePays = new(
        Wild,
        jackpot: null,
        new Dictionary<short, int[]>
        {
            [Wild] = [0, 0, 0, 0, 0, 0],
            [Horn] = [0, 0, 0, 300, 500, 5000],
            [Ruby] = [0, 0, 0, 200, 250, 300],
            [Ring] = [0, 0, 0, 100, 200, 250],
            [Book] = [0, 0, 0, 85, 125, 175],
            [Emerald] = [0, 0, 0, 80, 100, 150],
            [Coin] = [0, 0, 0, 50, 80, 100],
            [Pouch] = [0, 0, 0, 25, 35, 45],
            [Scimitar] = [0, 0, 0, 20, 30, 40],
        },
        [Horn, Ruby, Ring, Book, Emerald, Coin, Pouch, Scimitar]);

    /// <summary>Reels 1 and 5 of a paid spin: every symbol but the Wild. Parts of a thousand.</summary>
    private static readonly WeightedSymbols Edge = new(
        (Jackpot, 56), (Ace, 40), (King, 48), (Queen, 60), (Jack, 108), (Ten, 132), (Nine, 170), (Eight, 303), (Free, 60), (Flask, 23));

    /// <summary>Reels 2, 3, 4 of a paid spin: the Wild in place of some Eights.</summary>
    private static readonly WeightedSymbols Middle = new(
        (Wild, 35), (Jackpot, 56), (Ace, 40), (King, 48), (Queen, 60), (Jack, 108), (Ten, 132), (Nine, 170), (Eight, 268), (Free, 60), (Flask, 23));

    /// <summary>Reels 1 and 5 of a free spin.</summary>
    private static readonly WeightedSymbols FreeEdge = new(
        (Horn, 20), (Ruby, 30), (Ring, 50), (Book, 60), (Emerald, 80), (Coin, 120), (Pouch, 250), (Scimitar, 390));

    /// <summary>Reels 2, 3, 4 of a free spin: a rare Wild, in place of some scimitars, for a stuck reel pays every line it crosses.</summary>
    private static readonly WeightedSymbols FreeMiddle = new(
        (Wild, 6), (Horn, 20), (Ruby, 30), (Ring, 50), (Book, 60), (Emerald, 80), (Coin, 120), (Pouch, 250), (Scimitar, 384));

    /// <summary>
    /// Each reel's table of a paid spin: the lane's weights for the approved return of ~93.5% with the jackpot (HT13), reckoned exactly by
    /// HaiTacRtpTests. Data: the client knows none of it.
    /// </summary>
    public static readonly IReadOnlyList<WeightedSymbols> Reels = [Edge, Middle, Middle, Middle, Edge];

    /// <summary>Each reel's table of a free spin, a set of its own (HT7): no Jackpot, Free or Bonus, so a chain awards nothing more.</summary>
    public static readonly IReadOnlyList<WeightedSymbols> FreeReels = [FreeEdge, FreeMiddle, FreeMiddle, FreeMiddle, FreeEdge];

    /// <summary>A forced pop's grid: no Wild anywhere, so no reel covers the line's Jackpots.</summary>
    private static readonly WeightedSymbols[] Unwild = [Edge, Edge, Edge, Edge, Edge];

    /// <summary>
    /// "Tìm Báu Vật" (haitac_bangthuong_2.png, HT5): gold items, then the skull that ends the picking, then one of the three doors the client offers
    /// for the Bonus symbols on the grid. Thần Tài's tables (Q9): items 1–5 hold 1, 2, 3, 5, 10 total bets; 2 to 8 of them before the skull, within
    /// the 12 chests; the doors 1-2-3, 2-3-4, 3-4-5 for 3, 4, 5 or more Bonus symbols.
    /// </summary>
    public static readonly PickBonus TreasureHunt = new(
        PickBonusBasis.TotalBet,
        lamp: Skull,
        prizes: [(1, 1, 45), (2, 2, 30), (3, 3, 15), (4, 5, 8), (5, 10, 2)],
        picks: [(2, 30), (3, 25), (4, 18), (5, 12), (6, 8), (7, 5), (8, 2)],
        leastSymbols: 3,
        multipliers: [[1, 2, 3], [2, 3, 4], [3, 4, 5]]);

    /// <summary>X2 "cướp tàu": three winning picks at the most, then the credit is paid out (haitac_bangthuong_5.png, HT10).</summary>
    public static readonly Gamble X2 = new(mostPicks: 3);

    public short GameId => Gid;

    /// <summary>The client's bet_array without the trial's (BigCityFullScreenGameView.ts:226).</summary>
    public IReadOnlyList<long> Stakes { get; } = [1_000, 10_000, 100_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLines;

    // Typed as the interface's own: a property of another type would not implement it, and the interface's default (none) would answer instead.
    public ISlotBonus Bonus => TreasureHunt;

    public Gamble Gamble => X2;

    public bool HasFreeSpins => true;

    public IFreeSpinChain Chain => this;

    /// <summary>No jackpot bots for the big slots in this lane (HT17).</summary>
    public bool JackpotBots => false;

    /// <summary>Free symbols anywhere: four or more award a chain of 8 free spins; three award nothing (haitac_bangthuong_3.png, HT6).</summary>
    public static int FreeSpinsFor(int frees) => frees >= 4 ? ChainSpins : 0;

    /// <summary>The chain's multiplier: five Free symbols or more double its "tổng kết quả" (HT6, HT9).</summary>
    public static int MultiplierFor(int frees) => frees >= 5 ? 2 : 1;

    /// <summary>The line's stake on each line named, any of the 25 and at least one (BigCityFullScreenGameView.ts:263-265, HT11).</summary>
    public long? TotalBet(long stake, IReadOnlyList<int> lines) =>
        Stakes.Contains(stake) && LineGrid.AreLines(lines, LineCount) ? stake * lines.Count : null;

    /// <summary>A fresh draw of a paid spin, its Wild reels covered (HT3): what the spin shows, keeps and pays.</summary>
    public IReadOnlyList<short> Draw(IRandomSource random)
    {
        var symbols = LineGrid.Draw(Reels, random);
        Cover(symbols, 0);
        return symbols;
    }

    /// <summary>A draw that pops on a line played: five Jackpots on its rows, and no Wild on the grid to cover them.</summary>
    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        var symbols = LineGrid.Draw(Unwild, random);
        var line = TheLines[lines[random.NextBelow(lines.Count)]];
        for (var reel = 0; reel < ReelCount; reel++)
        {
            symbols[line[reel] * ReelCount + reel] = Jackpot;
        }

        return symbols;
    }

    /// <summary>A grid of a paid spin this version can show: each cell one its reel holds, and each Wild reel covered whole or without a Wild.</summary>
    public bool Accepts(IReadOnlyList<short> symbols) => LineGrid.Accepts(Reels, symbols) && WildReels.All(reel => IsWhole(symbols, reel));

    /// <summary>
    /// What a covered grid of a paid spin pays at this stake on these lines: each line's best pay; the first line in lid order with five Jackpots
    /// pops, a further one pays as four; Free and Bonus symbols counted on the covered grid, so none under a Wild reel counts (HT3).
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
            LineCells(symbols, id, cells);
            var read = Pays.Read(cells);
            if (read.Pops && !popped)
            {
                // One pop a spin (HT4); a further line of five Jackpots pays as four.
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

        var frees = LineGrid.Count(symbols, Free);
        var bonuses = LineGrid.Count(symbols, Flask);
        return new SpinOutcome(wins, won, popped)
        {
            FreeSpins = FreeSpinsFor(frees),
            FreeSpinMultiplier = MultiplierFor(frees),
            BonusSymbols = bonuses >= TreasureHunt.LeastSymbols ? bonuses : 0,
        };
    }

    /// <summary>A free spin from the chain's state (HT7, HT8): the free set drawn, each stuck reel Wild whole, any other Wild covering its reel.</summary>
    public IReadOnlyList<short> DrawFree(IRandomSource random, ChainState state)
    {
        RequireChain(state);
        var symbols = LineGrid.Draw(FreeReels, random);
        Cover(symbols, state.StickyReels);
        return symbols;
    }

    /// <summary>A grid of the free set: each cell one its reel holds, each Wild reel whole or without a Wild, and every stuck reel Wild.</summary>
    public bool AcceptsFree(IReadOnlyList<short> symbols, ChainState state)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        return IsChain(state)
            && LineGrid.Accepts(FreeReels, symbols)
            && WildReels.All(reel => IsWhole(symbols, reel))
            && (state.StickyReels & ~WildMask(symbols)) == 0;
    }

    /// <summary>What a free spin's grid pays (HT7, HT9): each line's best pay of the free table, times the chain's multiplier; nothing else at all.</summary>
    public SpinOutcome EvaluateFree(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines, int multiplier)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(lines);
        if (multiplier is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(multiplier), multiplier, "A chain of Hải Tặc pays once or twice its lines.");
        }

        var wins = new List<LineWin>();
        long won = 0;
        Span<short> cells = stackalloc short[ReelCount];
        foreach (var id in lines.Order())
        {
            LineCells(symbols, id, cells);
            var read = FreePays.Read(cells);
            if (read.RateBp > 0)
            {
                var amount = checked(PayRates.Pay(stake, read.RateBp) * multiplier);
                won = checked(won + amount);
                wins.Add(new LineWin(id, amount, Jackpot: false));
            }
        }

        return new SpinOutcome(wins, won, Jackpot: false);
    }

    /// <summary>The chain once this free spin is spun: every reel it shows Wild stays Wild to the end of the chain (HT8).</summary>
    public ChainState After(ChainState state, IReadOnlyList<short> symbols)
    {
        RequireChain(state);
        ArgumentNullException.ThrowIfNull(symbols);
        return state with { StickyReels = state.StickyReels | WildMask(symbols) };
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : "Thắng";

    /// <summary>The grid as in <c>sbs</c>, covered and stuck: the detail puts symbol n in cell n (BigCityBetHistoryDetail.ts:48-104).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;

    /// <summary>The reels whose cells are all the Wild, a bit a reel.</summary>
    public static int WildMask(IReadOnlyList<short> symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        var mask = 0;
        foreach (var reel in WildReels)
        {
            var whole = true;
            for (var row = 0; row < LineGrid.Rows; row++)
            {
                whole &= symbols[row * ReelCount + reel] == Wild;
            }

            mask |= whole ? 1 << reel : 0;
        }

        return mask;
    }

    /// <summary>Whether a state is one of a chain of this version: only reels 2, 3, 4 stuck, a multiplier of 1 or 2.</summary>
    private static bool IsChain(ChainState state) => (state.StickyReels & ~WildReelMask) == 0 && state.Multiplier is 1 or 2;

    private static void RequireChain(ChainState state)
    {
        if (!IsChain(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state of a Hải Tặc chain.");
        }
    }

    private static void LineCells(IReadOnlyList<short> symbols, int id, Span<short> cells)
    {
        var line = TheLines[id];
        for (var reel = 0; reel < ReelCount; reel++)
        {
            cells[reel] = LineGrid.Cell(symbols, ReelCount, reel, line[reel]);
        }
    }

    /// <summary>A Wild reel that is stuck, or any of whose cells shows the Wild, turned whole into it (HT3, HT8).</summary>
    private static void Cover(short[] symbols, int sticky)
    {
        foreach (var reel in WildReels)
        {
            var shows = (sticky >> reel & 1) == 1;
            for (var row = 0; row < LineGrid.Rows; row++)
            {
                shows |= symbols[row * ReelCount + reel] == Wild;
            }

            if (shows)
            {
                for (var row = 0; row < LineGrid.Rows; row++)
                {
                    symbols[row * ReelCount + reel] = Wild;
                }
            }
        }
    }

    private static bool IsWhole(IReadOnlyList<short> symbols, int reel)
    {
        var wilds = 0;
        for (var row = 0; row < LineGrid.Rows; row++)
        {
            wilds += symbols[row * ReelCount + reel] == Wild ? 1 : 0;
        }

        return wilds is 0 or LineGrid.Rows;
    }
}
