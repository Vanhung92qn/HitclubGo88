namespace Games.Slots.KhungLong;

/// <summary>
/// Every number Khủng Long draws by, in one place: how often a dinosaur finds a meal, how big it is, and how often a
/// meal carries something other than food. Why these and not others — and what they measure out to — is
/// docs/cong/go88/THIET-KE-SLOT-KHUNG-LONG.md; the test that measures it is <c>KhungLongPayoutTests</c>.
/// </summary>
/// <remarks>
/// 🔴 A cascade feeds itself: a meal clears cells, the cells above fall, the holes are filled, and the filling may feed the
/// next meal. So a chance here is not a chance of one win but the rate of a chain, and a small change moves the whole return
/// a long way. Change one number, measure again.
/// </remarks>
public static class KhungLongOdds
{
    /// <summary>Parts of ten thousand, the scale every chance here is written in.</summary>
    public const int Scale = PayRates.Scale;

    /// <summary>
    /// 🔴 The weight of a paid spin whose cascade runs 0, 1, 2… steps that are FED — the server decides how long the cascade
    /// will be before it builds the first board, and fills meals for that many steps and no more. The step after the last fed
    /// one is filled calm, nothing is eaten on it, and the cascade ends there of its own accord.
    /// </summary>
    /// <remarks>
    /// 🔴 Why the length is drawn and not left to happen: if each step's meals decided whether another step follows, the
    /// cascade feeds itself and its length is 1 ÷ (1 − the chance a step eats). That chance is four dinosaurs' worth, so the
    /// length — and the whole return with it — swings by a tenth for every hundredth the per-dinosaur chance moves. Drawing the
    /// length makes the return a product of two numbers that are each steady, and each measurable on its own.
    /// </remarks>
    public static readonly IReadOnlyList<int> StepWeights = [4_030, 1_790, 1_340, 1_000, 770, 530, 310, 160, 70];

    /// <summary>The same for a free spin, which is the generous part of the game: its cascades run much longer.</summary>
    public static readonly IReadOnlyList<int> FreeStepWeights = [900, 1_500, 1_700, 1_600, 1_400, 1_100, 800, 500, 300, 150, 50];

    /// <summary>How often each dinosaur is given a meal on a step that is fed; one of them is given one whatever the draw says.</summary>
    public const int EatsBp = 3_000;

    /// <summary>The same on a free spin's step.</summary>
    public const int FreeEatsBp = 3_600;

    /// <summary>
    /// The weight of a meal of 1, 2, 3… cells. Short meals carry the game: a long one is a cascade's doing, not a draw's.
    /// </summary>
    public static readonly IReadOnlyList<int> MealWeights = [34, 26, 17, 11, 6, 4, 2];

    /// <summary>
    /// How often a paid spin opens the free round: its board is given three Scatters in meals, the dinosaurs collect them, and
    /// the round opens when the cascade they start runs out. The Scatters a meal carries by draw (<see cref="ScatterBp"/>) are
    /// a few more on top, and three of those in one session open a round as well — rarely enough not to matter to the measure.
    /// </summary>
    public const int FreeBp = 170;

    /// <summary>How often a free spin's board is given three more Scatters, which add another round's spins to the one in play.</summary>
    public const int FreeRetriggerBp = 400;

    /// <summary>How often a meal carries a Wild, which the eater counts as one more of its own food.</summary>
    public const int WildBp = 700;

    /// <summary>How often a meal carries a Scatter of its own, over and above the three a free round is opened with.</summary>
    public const int ScatterBp = 90;

    /// <summary>How often a meal carries a multiplier, which pays at once and in total bets.</summary>
    public const int MultiplierBp = 55;

    /// <summary>
    /// The weight of each of <see cref="KhungLongSymbols.MultiplierValues"/>: ×3 is the everyday one, ×99 the once-in-a-while.
    /// </summary>
    public static readonly IReadOnlyList<int> MultiplierWeights = [520, 300, 120, 44, 13, 3];

    /// <summary>How often a meal carries the rain cloud, which raises the eater's own food one level.</summary>
    public const int RainBp = 360;

    /// <summary>How often it carries the thundercloud, which raises all four.</summary>
    public const int StormBp = 150;

    /// <summary>How often it carries the volcano, which grows the board by a reel and a row when it blows.</summary>
    public const int VolcanoBp = 190;

    /// <summary>How often it carries the hurricane, which turns food around the eater into the eater's own.</summary>
    public const int HurricaneBp = 220;

    /// <summary>The weight of a hurricane turning 1, 2, 3… cells.</summary>
    public static readonly IReadOnlyList<int> HurricaneWeights = [26, 30, 22, 13, 6, 3];

    /// <summary>
    /// 🔴 After this many respins of one session, no board is fed whatever is left of its drawn length, so the cascade runs
    /// down. This is a BRAKE, not a rule: the longest of 2,000,000 measured sessions took 136 respins — a free round
    /// retriggered twice — and <c>KhungLongRtpTests</c> holds the measure to staying under this, so a session that reaches it
    /// is one something else has gone wrong in.
    /// </summary>
    public const int CalmAfter = 250;

    /// <summary>
    /// 🔴 The most respins one session may take. The calm filling ends a cascade within a step or two, so this is a brake that
    /// never bites in play; it is here because a brake that only bites when something else is broken must still exist, and
    /// because a session's rows are a frame the player waits for. Reaching it ENDS the session — a money path never throws.
    /// </summary>
    public const int MostRespins = 300;

    /// <summary>Scatters collected that open a free round; what is left over counts towards the next.</summary>
    public const int ScattersForFree = 3;

    /// <summary>The free spins a round gives (Sprites/9809_Content_FreeSpins1.png: "3 Scatter = 5 lượt quay miễn phí").</summary>
    public const int FreeSpins = 5;

    /// <summary>
    /// The points that fill the flower bar — every symbol collected but the Scatter is one point
    /// (Sprites/9809_Content_SymbolCollectionProgress.png; T468/ProgressSymbolData9809.ts).
    /// </summary>
    public const int BarFull = 30;

    /// <summary>How many special symbols a full bar scatters over the board.</summary>
    public const int BarRewards = 3;

    /// <summary>The weight of each symbol a full bar may give: Wild, rain, thundercloud, volcano, hurricane.</summary>
    public static readonly IReadOnlyList<(short Symbol, int Weight)> BarRewardWeights =
    [
        (KhungLongSymbols.Wild, 34),
        (KhungLongSymbols.Rain, 26),
        (KhungLongSymbols.Hurricane, 18),
        (KhungLongSymbols.Storm, 12),
        (KhungLongSymbols.Volcano, 10),
    ];

    /// <summary>One draw of a weighted list: the index drawn, its chance being its weight over the total.</summary>
    public static int Pick(IReadOnlyList<int> weights, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(random);
        var total = 0;
        foreach (var weight in weights)
        {
            total = checked(total + weight);
        }

        if (total <= 0)
        {
            throw new ArgumentException("A weighted list weighs more than nothing.", nameof(weights));
        }

        var drawn = random.NextBelow(total);
        for (var at = 0; at < weights.Count; at++)
        {
            drawn -= weights[at];
            if (drawn < 0)
            {
                return at;
            }
        }

        throw new InvalidOperationException("A weighted draw fell off the end of its list.");
    }

    /// <summary>Whether a chance in parts of ten thousand comes up.</summary>
    public static bool Comes(int chanceBp, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return chanceBp > 0 && random.NextBelow(Scale) < chanceBp;
    }
}
