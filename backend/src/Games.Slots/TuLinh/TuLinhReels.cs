using Games.Slots.Cc30;
using static Games.Slots.TuLinh.TuLinhSymbols;

namespace Games.Slots.TuLinh;

/// <summary>
/// What Kho Báu Tứ Linh's reels hold and how often, and the chances of everything it opens
/// (docs/cong/go88/THIET-KE-SLOT-KHO-BAU-TU-LINH.md). The client holds no reel strip of its own — it draws what the server sends —
/// so the weights are the server's to choose, and they are chosen for a return of 95 % with the jackpots at EVERY extra level
/// (<c>TuLinhRtpTests</c>). What a reel MAY hold is the client's: Config9991.js:21-51 SYMBOL_NAME_LIST gives reel 1 and reel 5 no
/// wild, and Config9991.js:58-70 SYMBOL_NAME_FREE_GAME_LIST gives a free reel the five beasts and the gem alone.
/// </summary>
public static class TuLinhReels
{
    /// <summary>A cell's weights are counted out of a thousand.</summary>
    public const int Per = 1_000;

    /// <summary>A chance that is not a reel's is counted in parts of a million.</summary>
    public const int Ppm = 1_000_000;

    /// <summary>The Scatter on every reel of every extra level: six of fifteen cells open the choice, once in 445 paid spins.</summary>
    public const int ScatterWeight = 100;

    /// <summary>The wild on reels 2, 3 and 4; reel 1 and reel 5 hold none, so no run is ever carried by wilds alone.</summary>
    public const int WildWeight = 80;

    /// <summary>The gem of a FREE GAME reel: a cell in fifty.</summary>
    public const int GemWeight = 20;

    /// <summary>The extra levels, keyed 1 to 5 (Config9991.js:82-88).</summary>
    public const int ExtraLevels = 5;

    /// <summary>
    /// 🔴 Reel 1 is the valve that holds the return at 95 % however much gold the player buys: the more they buy, the fewer
    /// letters and the more beasts it shows, which is page_0.png's own "mua biểu tượng vàng để tăng tỉ lệ thắng". The Scatter
    /// keeps its 100 at every level, so the free game opens just as often whatever the extra bet.
    /// Each row is one extra level: A, K, Q, then turtle, tiger, phoenix, carp, dragon. Each row sums to <see cref="Per"/> with
    /// <see cref="ScatterWeight"/>.
    /// </summary>
    private static readonly int[][] FirstReel =
    [
        [220, 220, 219, 62, 54, 47, 39, 39],
        [196, 196, 195, 81, 71, 61, 50, 50],
        [139, 138, 138, 125, 110, 94, 78, 78],
        [63, 62, 62, 184, 161, 138, 115, 115],
        [37, 37, 37, 204, 178, 153, 127, 127],
    ];

    /// <summary>Reels 2, 3 and 4, the same at every extra level — only the beasts' spelling changes: A, K, Q, turtle, tiger, phoenix, carp, dragon.</summary>
    private static readonly int[] MiddleReel = [40, 40, 40, 181, 158, 135, 113, 113];

    /// <summary>Reel 5: no wild, so the beasts take what the wild would have had.</summary>
    private static readonly int[] LastReel = [40, 40, 40, 201, 176, 151, 126, 126];

    /// <summary>A FREE GAME reel, the same on all five: the gem, then turtle, tiger, phoenix, carp, dragon.</summary>
    private static readonly int[] FreeReel = [253, 221, 190, 158, 158];

    /// <summary>The order the weights above name the five beasts in.</summary>
    private static readonly short[] Order = [Turtle, Tiger, Phoenix, Fish, Dragon];

    /// <summary>
    /// The values a Scatter may carry at this extra level, each equally likely (Config9991.js:149-156 ACTIVE_SYMBOL and
    /// RANDOM_ACTIVE_SYMBOL, which takes the first <c>extraLevel</c> of them).
    /// </summary>
    public static IReadOnlyList<int> ScatterValues(int extraLevel) => extraLevel switch
    {
        1 => [8],
        2 => [8, 18],
        3 => [8, 18, 38],
        4 => [8, 18, 38, 68],
        5 => [8, 18, 38, 68, 168],
        _ => throw new ArgumentOutOfRangeException(nameof(extraLevel), extraLevel, "An extra level of Kho Báu Tứ Linh is 1 to 5."),
    };

    /// <summary>FREE GAME: how many spins the choice grants, and how many more three gems add (page_4.png; the recorded session 4 was given eight).</summary>
    public const int FreeSpins = 8;

    public const int FreeRetriggerGems = 3;

    public const int FreeRetriggerSpins = 3;

    /// <summary>TOP UP: how many spins the choice grants, and how many more a "J" adds (the recorded session 3 was given six).</summary>
    public const int TopUpSpins = 6;

    /// <summary>TOP UP: the chance an empty cell takes the gold gem, and the chance it takes a "J", each out of <see cref="Per"/>.</summary>
    public const int TopUpGoldWeight = 10;

    public const int TopUpPlusWeight = 20;

    /// <summary>
    /// TOP UP: the chance an empty cell takes a green gem, by extra level. Solved so that TOP UP and FREE GAME pay the same at
    /// every extra level — the player chooses, so neither branch may be the better one — which is why it does not climb.
    /// </summary>
    private static readonly int[] TopUpGreenWeight = [88, 155, 134, 97, 56];

    /// <summary>
    /// The jackpot a round of free spins may pop, by extra level: MINOR up to extra 2, GRAND from extra 3 — the two backdrops the
    /// client picks by <c>extraKey &lt; 3</c> (T558/FreeGameDirector9991.js:23-30, T562/TopUpDirector9991.js:50-58), and the two
    /// arrows of page_3.png. One roll for the whole round, told on its last spin, as both recorded rounds told it.
    /// </summary>
    public static JackpotTier RoundTier(int extraLevel) => extraLevel <= 2 ? JackpotTier.Minor : JackpotTier.Grand;

    /// <summary>The chance a round of free spins pops <see cref="RoundTier"/>, in parts of a million, by extra level.</summary>
    private static readonly int[] RoundJackpotPpm = [8_890, 20_003, 422, 756, 978];

    /// <summary>
    /// The chance the golden bowl opens on a paid spin that shows at least one wild, in parts of a million, by extra level
    /// (page_0.png: "[K] có cơ hội mở bát vàng"). Chosen with <see cref="BowlTiers"/> so the bowl's seeds are 1.5 % of the bet
    /// at every level.
    /// </summary>
    private static readonly int[] BowlPpm = [963, 1_881, 1_574, 1_816, 2_350];

    /// <summary>
    /// The jackpot the golden bowl pays, by extra level: buying gold unlocks the higher pots and keeps the lower ones — "Mở khoá
    /// hũ xu" of page_2.png and the arrows of page_3.png read together (extra 1–2 MINI and MINOR, extra 3–5 all four), which is
    /// also the only reading the recorded bowl fits, where extra 5 won a MINI. The lead, 2026-12-27.
    /// </summary>
    private static readonly (JackpotTier Tier, int Weight)[][] BowlTiers =
    [
        [(JackpotTier.Mini, 980), (JackpotTier.Minor, 20)],
        [(JackpotTier.Mini, 960), (JackpotTier.Minor, 40)],
        [(JackpotTier.Mini, 930), (JackpotTier.Minor, 60), (JackpotTier.Major, 9), (JackpotTier.Grand, 1)],
        [(JackpotTier.Mini, 920), (JackpotTier.Minor, 60), (JackpotTier.Major, 18), (JackpotTier.Grand, 2)],
        [(JackpotTier.Mini, 920), (JackpotTier.Minor, 60), (JackpotTier.Major, 18), (JackpotTier.Grand, 2)],
    ];

    /// <summary>The weighted cells of one reel of a paid spin at this extra level.</summary>
    public static WeightedSymbols PaidCells(int extraLevel, int reel)
    {
        if (reel is < 0 or >= Reels)
        {
            throw new ArgumentOutOfRangeException(nameof(reel), reel, "A reel of Kho Báu Tứ Linh is 0 to 4.");
        }

        var weights = reel == 0 ? FirstReel[Level(extraLevel) - 1] : reel == Reels - 1 ? LastReel : MiddleReel;
        var cells = new List<(short, int)>
        {
            (Scatter, ScatterWeight),
            (CardA, weights[0]),
            (CardK, weights[1]),
            (CardQ, weights[2]),
        };
        if (reel is > 0 and < Reels - 1)
        {
            cells.Add((Wild, WildWeight));
        }

        for (var at = 0; at < Order.Length; at++)
        {
            cells.Add((TuLinhGold.Of(Order[at], extraLevel), weights[3 + at]));
        }

        return new WeightedSymbols([.. cells]);
    }

    /// <summary>The weighted cells of one reel of a FREE GAME spin at this extra level: the five beasts and the gem.</summary>
    public static WeightedSymbols FreeCells(int extraLevel)
    {
        Level(extraLevel);
        var cells = new List<(short, int)> { (Gem, GemWeight) };
        for (var at = 0; at < Order.Length; at++)
        {
            cells.Add((TuLinhGold.Of(Order[at], extraLevel), FreeReel[at]));
        }

        return new WeightedSymbols([.. cells]);
    }

    /// <summary>TOP UP: the chance an empty cell takes a green gem, out of <see cref="Per"/>.</summary>
    public static int TopUpGreen(int extraLevel) => TopUpGreenWeight[Level(extraLevel) - 1];

    /// <summary>The chance a round of free spins pops its tier, in parts of a million.</summary>
    public static int RoundJackpot(int extraLevel) => RoundJackpotPpm[Level(extraLevel) - 1];

    /// <summary>The chance the golden bowl opens, given the paid board shows a wild, in parts of a million.</summary>
    public static int Bowl(int extraLevel) => BowlPpm[Level(extraLevel) - 1];

    /// <summary>The jackpot the golden bowl pays at this extra level, drawn before the player opens a single pot.</summary>
    public static JackpotTier BowlTier(int extraLevel, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var tiers = BowlTiers[Level(extraLevel) - 1];
        var total = tiers.Sum(entry => entry.Weight);
        var draw = random.NextBelow(total);
        foreach (var (tier, weight) in tiers)
        {
            if (draw < weight)
            {
                return tier;
            }

            draw -= weight;
        }

        throw new InvalidOperationException("A weighted draw that fell off the end.");
    }

    /// <summary>The tiers the bowl may pay at this extra level, ascending: what its pots show, and what its test counts.</summary>
    public static IReadOnlyList<JackpotTier> BowlUnlocked(int extraLevel) =>
        [.. BowlTiers[Level(extraLevel) - 1].Select(entry => entry.Tier).Order()];

    /// <summary>The weights <see cref="BowlTier"/> draws by, so a reckoning need not draw at all.</summary>
    public static IReadOnlyList<(JackpotTier Tier, int Weight)> BowlWeights(int extraLevel) => BowlTiers[Level(extraLevel) - 1];

    private static int Level(int extraLevel) => extraLevel is >= 1 and <= ExtraLevels
        ? extraLevel
        : throw new ArgumentOutOfRangeException(nameof(extraLevel), extraLevel, "An extra level of Kho Báu Tứ Linh is 1 to 5.");
}
