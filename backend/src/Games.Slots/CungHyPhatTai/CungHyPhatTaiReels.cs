using Games.Slots.Cc30;
using static Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols;

namespace Games.Slots.CungHyPhatTai;

/// <summary>
/// What Cung Hỷ Phát Tài's reels and bonus bar hold, and how often (docs/cong/go88/THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md). The
/// client holds no reel strip of its own — it draws whatever grid the server sends — so these are the server's to choose; they
/// are chosen for a return of 95 % with the jackpots at every bet level (<c>CungHyPhatTaiRtpTests</c>).
/// <para>
/// The Wild and the Gong never land as one cell: they come as a whole reel of three Wilds, one cell of which may be the Gong.
/// Every recorded spin says so — its <c>swf</c> is "9;0" for a reel without one and "0;C" or "0;A1" for a reel with one, and
/// T535/SlotReel9968.js reads that pair as the offset and the shape of a stack three cells tall. A paid spin may stack reels 1,
/// 3 and 5 only (0-based 0, 2, 4: Config9968.js:21-26 keeps "L" and "K" out of <c>SYMBOL_NAME_LIST</c>'s reels 1 and 3); a free
/// spin may stack all five (<c>SYMBOL_NAME_LIST_FREE</c> holds both on every reel), which is the only way to the two locked
/// jackpot cells of the bar (<see cref="CungHyPhatTaiBar"/>).
/// </para>
/// </summary>
public static class CungHyPhatTaiReels
{
    /// <summary>The scale every chance below is counted in: parts of a thousand.</summary>
    public const int Per = 1_000;

    /// <summary>A paid spin stacks one of reels 0, 2 and 4 this often; reels 1 and 3 never.</summary>
    public const int PaidStack = 139;

    /// <summary>A stack of a paid spin carries the Gong this often.</summary>
    public const int PaidGong = 216;

    /// <summary>A free spin stacks one of reels 0, 2 and 4 this often.</summary>
    public const int FreeStack = 235;

    /// <summary>
    /// A free spin stacks reel 1 or reel 3 this often — rarely, because the bar cell above each is always the jackpot, so every
    /// Gong there is a spin of the wheel.
    /// </summary>
    public const int FreeLockedStack = 10;

    /// <summary>A stack of a free spin carries the Gong this often.</summary>
    public const int FreeGong = 75;

    /// <summary>Whether a paid spin may stack this reel: the client draws no Wild on reel 1 or reel 3 of a paid spin.</summary>
    public static bool IsPaidStackReel(int reel) => reel is 0 or 2 or 4;

    /// <summary>One cell of a reel the stack did not take. The Wild and the Gong are not in it: neither ever lands alone.</summary>
    public static readonly WeightedSymbols Bag = new(
        (Buffalo, 9),
        (Carp, 11),
        (Toad, 15),
        (Sceptre, 18),
        (Envelope, 30),
        (Couplet, 30),
        (Ace, 40),
        (King, 40),
        (Queen, 40));

    /// <summary>
    /// What an open cell of a paid spin's bar may hold, with its weight: small credits, and the free round. No jackpot — the
    /// normal round cannot reach one (<see cref="CungHyPhatTaiBar"/>).
    /// </summary>
    public static readonly IReadOnlyList<(int Cell, int Weight)> PaidBar =
    [
        (50, 26), (100, 26), (200, 16), (500, 5), (CungHyPhatTaiBar.FreeRound, 9),
    ];

    /// <summary>What an open cell of a free spin's bar may hold: the large credits, two more free spins, and the jackpot wheel.</summary>
    public static readonly IReadOnlyList<(int Cell, int Weight)> FreeBar =
    [
        (100, 10), (200, 10), (250, 10), (300, 10), (400, 9), (500, 9), (600, 8), (750, 7),
        (800, 6), (900, 5), (1_000, 4), (1_250, 3), (CungHyPhatTaiBar.FreeRound, 6), (CungHyPhatTaiBar.Jackpot, 3),
    ];

    /// <summary>What a free spin's bar multiplies its credits by, with its weight (Sprites/_2/Info_3.png shows x2 to x5).</summary>
    public static readonly IReadOnlyList<(int Multiplier, int Weight)> Multipliers =
    [
        (1, 70), (2, 14), (3, 8), (4, 5), (5, 3),
    ];

    /// <summary>Which jackpot a spin of the wheel pops, with its weight.</summary>
    public static readonly IReadOnlyList<(JackpotTier Tier, int Weight)> WheelTiers =
    [
        (JackpotTier.Mini, 70), (JackpotTier.Minor, 20), (JackpotTier.Major, 7), (JackpotTier.Grand, 3),
    ];

    /// <summary>The cells of a paid spin, by reel, row 0 at the top: <c>cells[(reel * Rows) + row]</c>.</summary>
    public static short[] DrawPaid(IRandomSource random) => Grid(random, PaidStack, 0, PaidGong);

    /// <summary>The cells of a free spin: it may stack all five reels, the two the bar locks among them.</summary>
    public static short[] DrawFree(IRandomSource random) => Grid(random, FreeStack, FreeLockedStack, FreeGong);

    /// <summary>The bonus bar of a paid spin: its two locked cells, and three open ones off <see cref="PaidBar"/>.</summary>
    public static int[] DrawPaidBar(IRandomSource random) => Bar(random, PaidBar);

    /// <summary>The bonus bar of a free spin: its two locked cells, and three open ones off <see cref="FreeBar"/>.</summary>
    public static int[] DrawFreeBar(IRandomSource random) => Bar(random, FreeBar);

    /// <summary>What a paid spin's bar multiplies by: always one. Only the free round's bar multiplies.</summary>
    public const int PaidMultiplier = 1;

    /// <summary>What a free spin's bar multiplies its credits by.</summary>
    public static int DrawMultiplier(IRandomSource random) => Pick(random, Multipliers, entry => entry.Weight).Multiplier;

    /// <summary>Which jackpot a spin of the wheel pops.</summary>
    public static JackpotTier DrawTier(IRandomSource random) => Pick(random, WheelTiers, entry => entry.Weight).Tier;

    /// <summary>An operator's paid spin that opens the free round: a Gong on an open reel, over a bar whose cell there is the free round.</summary>
    public static (short[] Matrix, int[] Bar) DrawOpensFreeRound(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var reel = OpenReel(random);
        var matrix = Gonged(DrawPaid(random), reel, random);
        var bar = DrawPaidBar(random);
        bar[reel] = CungHyPhatTaiBar.FreeRound;
        return (matrix, bar);
    }

    /// <summary>An operator's paid spin that collects the largest credit a paid bar holds.</summary>
    public static (short[] Matrix, int[] Bar) DrawCollectsCredits(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var reel = OpenReel(random);
        var matrix = Gonged(DrawPaid(random), reel, random);
        var bar = DrawPaidBar(random);
        bar[reel] = PaidBar.Where(entry => entry.Cell > 0).Max(entry => entry.Cell);
        return (matrix, bar);
    }

    /// <summary>
    /// An operator's free spin that reaches the jackpot: a Gong on reel 1 or reel 3, whose bar cell is always the jackpot. The
    /// bar is drawn as any free spin's, because those two cells are not drawn at all.
    /// </summary>
    public static (short[] Matrix, int[] Bar) DrawReachesJackpot(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var reel = random.NextBelow(2) == 0 ? 1 : 3;
        return (Gonged(DrawFree(random), reel, random), DrawFreeBar(random));
    }

    /// <summary>
    /// A paid spin that pays nothing and opens nothing, and the bar it stood under: what an auto-lose draws until
    /// (docs/TINH-NANG-CHO-PHEP.md).
    /// </summary>
    public static (short[] Matrix, int[] Bar) DrawBlank(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var matrix = DrawPaid(random);
            var bar = DrawPaidBar(random);
            if (CungHyPhatTaiSpin.Read(matrix, bar, PaidMultiplier, free: false).IsBlank)
            {
                return (matrix, bar);
            }
        }

        throw new InvalidOperationException($"No spin of Cung Hỷ Phát Tài that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    private static short[] Grid(IRandomSource random, int stackPer, int lockedStackPer, int gongPer)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[CungHyPhatTaiSymbols.Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            var chance = IsPaidStackReel(reel) ? stackPer : lockedStackPer;
            if (chance > 0 && random.NextBelow(Per) < chance)
            {
                for (var row = 0; row < Rows; row++)
                {
                    cells[(reel * Rows) + row] = Wild;
                }

                if (random.NextBelow(Per) < gongPer)
                {
                    cells[(reel * Rows) + random.NextBelow(Rows)] = Gong;
                }

                continue;
            }

            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = Bag.Draw(random);
            }
        }

        return cells;
    }

    private static int[] Bar(IRandomSource random, IReadOnlyList<(int Cell, int Weight)> bag)
    {
        ArgumentNullException.ThrowIfNull(random);
        var bar = new int[CungHyPhatTaiBar.Cells];
        for (var cell = 0; cell < bar.Length; cell++)
        {
            bar[cell] = CungHyPhatTaiBar.IsLocked(cell) ? CungHyPhatTaiBar.Jackpot : Pick(random, bag, entry => entry.Weight).Cell;
        }

        return bar;
    }

    /// <summary>One of the reels a paid spin may stack, drawn evenly.</summary>
    private static int OpenReel(IRandomSource random) => random.NextBelow(3) * 2;

    /// <summary>The grid with a whole stack of Wilds on this reel, one cell of it the Gong.</summary>
    private static short[] Gonged(short[] cells, int reel, IRandomSource random)
    {
        for (var row = 0; row < Rows; row++)
        {
            cells[(reel * Rows) + row] = Wild;
        }

        cells[(reel * Rows) + random.NextBelow(Rows)] = Gong;
        return cells;
    }

    private static T Pick<T>(IRandomSource random, IReadOnlyList<T> bag, Func<T, int> weight)
    {
        ArgumentNullException.ThrowIfNull(random);
        var total = 0;
        foreach (var entry in bag)
        {
            total += weight(entry);
        }

        var roll = random.NextBelow(total);
        foreach (var entry in bag)
        {
            roll -= weight(entry);
            if (roll < 0)
            {
                return entry;
            }
        }

        return bag[^1];
    }
}
