using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Games.Slots.GuardianLions;

/// <summary>
/// One block of a board: a rectangle of <paramref name="Width"/> reels and <paramref name="Height"/> rows that shows ONE
/// symbol. A block of a single reel is the way that reel's cells are drawn and nothing more — the player sees as many separate
/// symbols as it has cells — so only a block of two reels or more is a GigaBlox, and only those reach the wire (<c>gGbI</c>).
/// </summary>
/// <param name="Reel">The leftmost reel the block covers.</param>
/// <param name="Width">How many reels it covers.</param>
/// <param name="Row">The topmost row it covers, never above the board: a block cut by the top edge starts at 0.</param>
/// <param name="Height">How many rows it covers, after any cut by an edge.</param>
public readonly record struct GuardianLionsBlock(int Reel, int Width, int Row, int Height)
{
    /// <summary>Whether this block is a GigaBlox: one symbol over two reels or more, which the client draws as one picture.</summary>
    public bool IsGiga => Width > 1;

    /// <summary>How many cells the block covers.</summary>
    public int Cells => Width * Height;

    /// <summary>The cells it covers, ascending (the order <c>gGbI</c> lists them in).</summary>
    public IReadOnlyList<int> CellsOf()
    {
        var cells = new int[Cells];
        var at = 0;
        for (var reel = Reel; reel < Reel + Width; reel++)
        {
            for (var row = Row; row < Row + Height; row++)
            {
                cells[at++] = (reel * Rows) + row;
            }
        }

        return cells;
    }

    /// <summary>Whether the player sees every cell of the block on a board of this height.</summary>
    public bool WhollySeen(int rowSize) => Row >= FirstSeenRow(rowSize);
}

/// <summary>
/// The two boards one draw makes: the symbols the reels stopped on, and the same board after the lion on the right threw its
/// Wilds over whole blocks. The client is told both (<c>mx0</c> and <c>mx</c>) and plays the throw between them; where the
/// lion threw nothing the two are the same, which is every spin of the recording that shows no Wild.
/// </summary>
/// <param name="Plain">The board before the lion threw.</param>
/// <param name="Cells">The board the lines are read from.</param>
public readonly record struct GuardianLionsFill(short[] Plain, short[] Cells);

/// <summary>
/// How often Sư Tử Hộ Vệ's reels show what (docs/cong/go88/THIET-KE-SLOT-SU-TU-HO-VE.md §3). The client holds no reel strip of
/// its own — it draws whatever grid the server sends — so every number here is the server's to choose, and they are chosen for a
/// return of 94–96 % with the jackpot inside it (<c>GuardianLionsRtpTests</c>).
/// </summary>
public static class GuardianLionsReels
{
    /// <summary>
    /// A lone reel's cells are drawn three rows at a time (TutorialData9775_VND.json: every reel outside a GigaBlox group runs
    /// 3-3-2, 2-3-3 or 1-3-3-1, and never a run of four), so the board shows tall symbols even where nothing merged.
    /// </summary>
    public const int LoneReelBand = 3;

    /// <summary>
    /// How often the board's one GigaBlox group is each width, two reels first. Every board has a group (see
    /// <see cref="DrawBlocks"/>), so these are the odds OF that group and not of any merge happening at all.
    /// 🔴 This is the heaviest lever on the return, with <see cref="GroupStartWeights"/>: a group three reels wide or more
    /// makes EVERY line match its first three cells wherever it opens at reel 0. The recorded session's 27 groups run
    /// 14 · 9 · 2 · 1 · 1 (TutorialData9775_VND.json, <c>rCgRl</c>) — a shape far too generous to return 95 %; these keep its
    /// order and cut its tail.
    /// </summary>
    public static readonly IReadOnlyList<int> GroupWidthWeights = [1_000, 142, 20, 5, 2];

    /// <summary>
    /// How often the group opens at each reel, reel 0 first; only the weights whose reel leaves room for the group's width
    /// are used. A line is read from reel 0, so a group there is worth several times one further right, and the recording
    /// agrees that the vendor steers away from it: of its 27 groups only 4 open at reel 0 against 11 at reel 1 and 8 at reel 2.
    /// </summary>
    public static readonly IReadOnlyList<int> GroupStartWeights = [19, 30, 25, 20, 15];

    /// <summary>
    /// How often a board merges a SECOND group among the reels the first left: one board of the recorded 26 does
    /// (frame 12, <c>rCgRl</c> of two groups), the other twenty-five merge once.
    /// </summary>
    public const int SecondGroupOf = 1;

    public const int SecondGroupIn = 26;

    /// <summary>
    /// The paying symbols' weights, the same on every block: the two cheapest take 59 % of the blocks between them, the top
    /// one is drawn about once in 132. 🔴 Cheap symbols are not simply safe here — a cheap win still buys a respin, and the
    /// respin grows the board — so weights pushed further down the table RAISE the return rather than lowering it (measured).
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (RedLion, 2),
        (PurpleLion, 4),
        (JadeLion, 8),
        (PaleLion, 18),
        (Heart, 38),
        (Diamond, 38),
        (Club, 78),
        (Spade, 78));

    /// <summary>
    /// A block of a group of TWO reels is the Scatter 8 times in 200 on a paid spin or a respin: four Scatters at once, or two
    /// where an edge cut the block. 🔴 Only a group of two ever shows it — every Scatter block of the recordings is one, and a
    /// group of six would otherwise drop thirty-six Scatters at once, which is the whole free round in one blow.
    /// </summary>
    public const int ScatterGroupWidth = 2;

    public const int BlockScatterOf = 8;

    public const int BlockScatterIn = 200;

    /// <summary>A lone reel of a paid spin or a respin carries one Scatter 7 times in 100; this is what sets how often a free round opens.</summary>
    public const int ReelScatterOf = 14;

    public const int ReelScatterIn = 200;

    /// <summary>
    /// A block of a free spin is the Scatter once in 150. 🔴 The free round draws far fewer than the paid game, and this is
    /// the most delicate number of the lot: every Scatter of a free spin adds a spin AS WELL AS a step of the bar, so a rate
    /// near one Scatter in two spins makes the round all but endless and carries 16 % of rounds to the twentieth Scatter —
    /// measured, the jackpot then took 73 % of the return. A seed of a thousand bets needs the GRAND to pour out about once
    /// in a hundred thousand paid spins for its share to stay near one point.
    /// </summary>
    public const int BlockScatterFreeOf = 1;

    public const int BlockScatterFreeIn = 200;

    /// <summary>A lone reel of a free spin carries one Scatter once in 25.</summary>
    public const int ReelScatterFreeOf = 1;

    public const int ReelScatterFreeIn = 33;

    /// <summary>
    /// The lion on the right turns a block of a paid spin or a respin into a Wild 4 times in 1,000 (Info_2.png). It works
    /// chiefly in the free round, which is what the recording shows: its paid spin has no Wild at all and every one of its
    /// twenty-five free spins has some.
    /// </summary>
    public const int WildOf = 4;

    public const int WildIn = 1_000;

    /// <summary>
    /// The same lion is far busier in the free round: 22 times in 1,000, which is the second heaviest lever on the return —
    /// raising it alone from 20 to 120 took the free round's share from 0.21 to 0.58.
    /// </summary>
    public const int WildFreeOf = 22;

    public const int WildFreeIn = 1_000;

    /// <summary>
    /// How many blocks of a free spin wear the panel's multiplier: two, or three one time in three. 🔴 Not a lever but a
    /// constraint: every one of the recorded free spins badges two or three blocks, never one and never four, and never a
    /// part of a block.
    /// </summary>
    public const int BadgeBlocks = 2;

    public const int ThirdBadgeOf = 1;

    public const int ThirdBadgeIn = 3;

    /// <summary>
    /// How the reels of one spin are cut into blocks. One group of neighbouring reels merges into a GigaBlox — its width
    /// drawn from <see cref="GroupWidthWeights"/>, the reel it opens at from <see cref="GroupStartWeights"/> — and one board
    /// in <see cref="SecondGroupIn"/> merges a second among the reels the first left. A group is cut into bands as tall as it
    /// is wide, a lone reel into bands of <see cref="LoneReelBand"/>, from a start drawn among the offsets that reach the top
    /// edge, so the topmost band may be cut short.
    ///
    /// 🔴 Every board merges at least once. The client builds its map of merged reels ONLY when the frame names them
    /// (GameDataStore9775v3.ts:39 <c>if (l &amp;&amp; …)</c>) and then reads that map unguarded on every reel that stops
    /// (T489/SlotTableModule9775.ts:147-152 <c>checkSoundReelStop</c>, <c>var s = o[t]</c>), so a board of six lone reels
    /// throws inside the client. The recorded session agrees: all 26 of its boards merge.
    /// </summary>
    public static IReadOnlyList<GuardianLionsBlock> DrawBlocks(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var width = DrawWidth(random, Reels);
        var reel = DrawStart(random, width);
        var groups = new List<(int Reel, int Width)> { (reel, width) };

        // The second group takes the longer of the two sides the first left, which is the only side wide enough to be worth
        // drawing in: the recorded board of two groups merges 0;1 and 3;4 (frame 12).
        if (random.NextBelow(SecondGroupIn) < SecondGroupOf)
        {
            var before = reel;
            var after = Reels - (reel + width);
            var (from, room) = before >= after ? (0, before) : (reel + width, after);
            if (room >= 2)
            {
                var second = DrawWidth(random, room);
                groups.Add((from + random.NextBelow(room - second + 1), second));
                groups.Sort((one, two) => one.Reel.CompareTo(two.Reel));
            }
        }

        var blocks = new List<GuardianLionsBlock>();
        var at = 0;
        foreach (var (start, span) in groups)
        {
            for (; at < start; at++)
            {
                Bands(blocks, at, 1, LoneReelBand, random);
            }

            Bands(blocks, start, span, span, random);
            at = start + span;
        }

        for (; at < Reels; at++)
        {
            Bands(blocks, at, 1, LoneReelBand, random);
        }

        return blocks;
    }

    /// <summary>One reel or one group cut into bands of <paramref name="band"/> rows, the topmost one cut short by the edge as the offset falls.</summary>
    private static void Bands(List<GuardianLionsBlock> blocks, int reel, int width, int band, IRandomSource random)
    {
        // The first band starts at one of the offsets that still covers row 0: −(band − 1) … 0.
        for (var top = -random.NextBelow(band); top < Rows; top += band)
        {
            var row = Math.Max(0, top);
            blocks.Add(new GuardianLionsBlock(reel, width, row, Math.Min(top + band, Rows) - row));
        }
    }

    /// <summary>
    /// The cells these blocks show. Every block draws a paying symbol; a block may then be the Scatter, and a lone reel may
    /// carry one Scatter on one of its cells instead; last, the lion turns blocks that are not the Scatter into Wilds.
    /// Both boards come back: the one before the lion threw (the client's <c>mx0</c>, which it shows the reels stopping on)
    /// and the one after (<c>mx</c>, which the lines are read from).
    /// </summary>
    /// <param name="rowSize">How many of the bottom rows the player sees: no Scatter is ever drawn where they cannot see it, whole.</param>
    /// <param name="free">Whether this is a free spin, which draws its Scatters and Wilds at their own rates.</param>
    /// <param name="scatters">Whether every block and reel that may carry a Scatter does: an operator's order.</param>
    /// <param name="blank">Whether no Scatter and no Wild may land at all: a draw that must leave the reels paying symbols.</param>
    /// <param name="noScatter">Whether no Scatter may land, the lion being full; the Wilds are drawn as they always are.</param>
    public static GuardianLionsFill Fill(
        IReadOnlyList<GuardianLionsBlock> blocks,
        int rowSize,
        bool free,
        IRandomSource random,
        bool scatters = false,
        bool blank = false,
        bool noScatter = false)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(random);
        if ((blank || noScatter) && scatters)
        {
            throw new ArgumentException("A draw that takes no Scatter cannot be ordered to show them.", nameof(blank));
        }

        var mayScatter = !blank && !noScatter;

        var cells = new short[Cells];
        var scattered = new bool[blocks.Count];
        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];
            var symbol = Paying.Draw(random);
            if (mayScatter && block.Width == ScatterGroupWidth && block.WhollySeen(rowSize)
                && (scatters || random.NextBelow(free ? BlockScatterFreeIn : BlockScatterIn) < (free ? BlockScatterFreeOf : BlockScatterOf)))
            {
                symbol = Scatter;
                scattered[at] = true;
            }

            foreach (var cell in block.CellsOf())
            {
                cells[cell] = symbol;
            }
        }

        // A lone reel's Scatter takes a single cell of the window, not the band it was drawn in: the recorded frames show it
        // splitting a run of three (TutorialData9775_VND.json frame 2, reel 5 running 1-1-3-3 around it).
        if (mayScatter)
        {
            var seen = FirstSeenRow(rowSize);
            foreach (var reel in LoneReels(blocks))
            {
                if (scatters || random.NextBelow(free ? ReelScatterFreeIn : ReelScatterIn) < (free ? ReelScatterFreeOf : ReelScatterOf))
                {
                    cells[(reel * Rows) + seen + random.NextBelow(rowSize)] = Scatter;
                }
            }
        }

        var plain = (short[])cells.Clone();
        if (!blank)
        {
            var wildOf = free ? WildFreeOf : WildOf;
            var wildIn = free ? WildFreeIn : WildIn;
            for (var at = 0; at < blocks.Count; at++)
            {
                if (scattered[at] || random.NextBelow(wildIn) >= wildOf)
                {
                    continue;
                }

                foreach (var cell in blocks[at].CellsOf())
                {
                    // A lone reel's Scatter may have taken one of this band's cells; the lion never turns a Scatter.
                    if (cells[cell] != Scatter)
                    {
                        cells[cell] = Wild;
                    }
                }
            }
        }

        return new GuardianLionsFill(plain, cells);
    }

    /// <summary>
    /// The cells of a free spin that wear the panel's multiplier, ascending. The lion throws <see cref="BadgeBlocks"/> of them,
    /// and a third one time in three; each lands on a block of the board, drawn evenly among them all. A block of a GigaBlox group
    /// is one symbol on the screen, so it wears the badge WHOLE; a lone reel's band is drawn as its own symbols, so only ONE of
    /// its cells does.
    ///
    /// The recording is read for all three (TutorialData9775_VND.json): its 25 free spins carry 59 badged units, 9 of them a third
    /// (36 %, one in three); 14 are a whole GigaBlox block and 45 a single cell of a lone reel, and 14 of 59 is the share an even
    /// draw among a board's blocks gives. Two badges land on the same lone reel often, and twice in the same band of it (step 6,
    /// reel 1, rows 0 and 2), so nothing stops a reel being drawn twice. One step of the 25 badges 12 of a block's 15 cells
    /// (step 10); the other 24 badge whole blocks, and we follow them.
    /// </summary>
    public static int[] DrawBadges(IReadOnlyList<GuardianLionsBlock> blocks, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(random);
        var wanted = BadgeBlocks + (random.NextBelow(ThirdBadgeIn) < ThirdBadgeOf ? 1 : 0);
        var left = new List<int>();
        for (var at = 0; at < blocks.Count; at++)
        {
            left.Add(at);
        }

        var badged = new SortedSet<int>();
        for (var taken = 0; taken < wanted && left.Count > 0; taken++)
        {
            var pick = random.NextBelow(left.Count);
            var block = blocks[left[pick]];
            var cells = block.CellsOf();
            if (block.IsGiga)
            {
                badged.UnionWith(cells);
            }
            else
            {
                badged.Add(cells[random.NextBelow(cells.Count)]);
            }

            left.RemoveAt(pick);
        }

        return [.. badged];
    }

    /// <summary>The reels no GigaBlox group covers, ascending.</summary>
    public static IReadOnlyList<int> LoneReels(IReadOnlyList<GuardianLionsBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var lone = new SortedSet<int>();
        foreach (var block in blocks)
        {
            if (!block.IsGiga)
            {
                lone.Add(block.Reel);
            }
        }

        return [.. lone];
    }

    /// <summary>The GigaBlox groups of a board, each the leftmost reel it covers and how many reels that are, left to right: the client's <c>rCgRl</c>.</summary>
    public static IReadOnlyList<(int Reel, int Width)> GroupsOf(IReadOnlyList<GuardianLionsBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var groups = new List<(int Reel, int Width)>();
        foreach (var block in blocks)
        {
            if (block.IsGiga && (groups.Count == 0 || groups[^1].Reel != block.Reel))
            {
                groups.Add((block.Reel, block.Width));
            }
        }

        return groups;
    }

    /// <summary>A group's width, among the widths of two reels or more that fit in <paramref name="fits"/>.</summary>
    private static int DrawWidth(IRandomSource random, int fits)
    {
        var widths = Math.Min(fits, GroupWidthWeights.Count + 1) - 1;
        var total = 0;
        for (var at = 0; at < widths; at++)
        {
            total += GroupWidthWeights[at];
        }

        var drawn = random.NextBelow(total);
        for (var at = 0; at < widths; at++)
        {
            drawn -= GroupWidthWeights[at];
            if (drawn < 0)
            {
                return at + 2;
            }
        }

        return widths + 1;
    }

    /// <summary>The reel a group of <paramref name="width"/> reels opens at, among those that leave room for it.</summary>
    private static int DrawStart(IRandomSource random, int width)
    {
        var starts = Reels - width + 1;
        var total = 0;
        for (var at = 0; at < starts; at++)
        {
            total += GroupStartWeights[at];
        }

        var drawn = random.NextBelow(total);
        for (var at = 0; at < starts; at++)
        {
            drawn -= GroupStartWeights[at];
            if (drawn < 0)
            {
                return at;
            }
        }

        return starts - 1;
    }
}
