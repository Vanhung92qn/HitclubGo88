using static Games.Slots.Aztec.AztecSymbols;

namespace Games.Slots.Aztec;

/// <summary>
/// Every number Kho Báu Aztec draws by, in one place: what each cell may show, how often a reel carries a tall box, how big it
/// is, and the brakes that bound a cascade. Why these and not others — and what they measure out to — is
/// docs/cong/go88/THIET-KE-SLOT-AZTEC.md; the test that measures it is <c>AztecRtpTests</c>.
/// </summary>
/// <remarks>
/// 🔴 A cascade feeds itself: winning symbols burst, the cells above fall, the holes are filled, and the filling may win
/// again — and each win raises the multiplier the NEXT one is paid at. So a weight here is not the chance of one win but the
/// rate of a chain, and a small change moves the whole return a long way. Change one number, measure again.
/// </remarks>
public static class AztecOdds
{
    /// <summary>Parts of ten thousand, the scale every chance here is written in.</summary>
    public const int Scale = PayRates.Scale;

    // ----- what a cell shows ---------------------------------------------------------------------------------------------
    //
    // 🔴 The reels do NOT share one table, and that is what holds the return down rather than a choice of flavour. A run is
    // counted from the leftmost reel, so a symbol pays only when the OUTER reel 0 holds it as well; the board shows 34
    // symbols at once, and with one table over all six reels every symbol of the eleven runs three deep most spins — the
    // measured return of that board is over ten times what it may be. So the outer two reels carry the six rich symbols and
    // the middle four carry the five cheap ones, and each pair of tables is poor in what the other is rich in. What a player
    // sees of it: the premium symbols stand mostly on the first and the last reel. The measure and the whole reasoning:
    // docs/cong/go88/THIET-KE-SLOT-AZTEC.md §4.
    //
    // Wild stands on the middle four reels only (the rule page: Wild on reels 2-5), so the outer two draw without it.
    // Scatter never stands in a tall box, and never comes out of a cascade's filling (see the Refill tables).

    /// <summary>A main cell of the OUTER two reels on a spin's opening board: the six rich symbols carry it, and the Scatter.</summary>
    public static readonly WeightedSymbols OuterOpening = new(
        (Ten, 400), (Jack, 400), (Queen, 400), (King, 200), (Ace, 200),
        (Green, 1_350), (Blue, 1_350), (Violet, 1_350), (Pink, 1_350), (Red, 1_350), (Yellow, 1_350),
        (Scatter, 408));

    /// <summary>
    /// 🔴 The same in the FREE round, which is where the game's generosity lives: 371 parts in some 10,120 move from the six rich
    /// symbols to the five cheap ones, so the outer reel holds what the middle four are full of a little more often, runs
    /// start more often, cascades run longer — and the free round's multiplier, which climbs by two a win and is KEPT for the
    /// whole round, climbs with them. That one shift is what makes a round worth some fifty paid spins -- 50.3 bets measured off a
    /// plain run, 47.3 off a bought one -- which is what the buy at fifty is priced against (<see cref="AztecGame.BuyPrice"/>).
    /// The total is the same 10,120, so nothing else moves.
    /// </summary>
    public static readonly WeightedSymbols FreeOuterOpening = new(
        (Ten, 477), (Jack, 477), (Queen, 477), (King, 274), (Ace, 274),
        (Green, 1_290), (Blue, 1_290), (Violet, 1_290), (Pink, 1_290), (Red, 1_290), (Yellow, 1_290),
        (Scatter, 408));

    /// <summary>A main cell of the MIDDLE four on a spin's opening board, in the free round as in the paid spin: the five cheap symbols carry it, with the Wild and the Scatter.</summary>
    public static readonly WeightedSymbols MiddleOpening = new(
        (Ten, 1_750), (Jack, 1_750), (Queen, 1_750), (King, 1_500), (Ace, 1_500),
        (Green, 400), (Blue, 400), (Violet, 250), (Pink, 200), (Red, 120), (Yellow, 80),
        (Wild, 150), (Scatter, 204));

    /// <summary>
    /// 🔴 What fills a hole a cascade left, and what the TOP ROW draws from at every step: the middle table WITHOUT the
    /// Scatter. A Scatter that came out of the filling would stand on a board the player can count and buy nothing — the free
    /// round is bought by the Scatters of a spin's OPENING board — so it is kept out of the filling entirely rather than
    /// shown and ignored. The top row never carries one either, so that the four Scatters a round costs are always countable
    /// on the five main rows, which is the board the rule page draws them on.
    /// </summary>
    public static readonly WeightedSymbols MiddleRefill = new(
        (Ten, 1_750), (Jack, 1_750), (Queen, 1_750), (King, 1_500), (Ace, 1_500),
        (Green, 400), (Blue, 400), (Violet, 250), (Pink, 200), (Red, 120), (Yellow, 80),
        (Wild, 150));

    /// <summary>The same for the outer two of a paid spin.</summary>
    public static readonly WeightedSymbols OuterRefill = new(
        (Ten, 400), (Jack, 400), (Queen, 400), (King, 200), (Ace, 200),
        (Green, 1_350), (Blue, 1_350), (Violet, 1_350), (Pink, 1_350), (Red, 1_350), (Yellow, 1_350));

    /// <summary>The same for the outer two of a free spin.</summary>
    public static readonly WeightedSymbols FreeOuterRefill = new(
        (Ten, 477), (Jack, 477), (Queen, 477), (King, 274), (Ace, 274),
        (Green, 1_290), (Blue, 1_290), (Violet, 1_290), (Pink, 1_290), (Red, 1_290), (Yellow, 1_290));

    /// <summary>A cell of the top row, which is four reels of one over the middle four: the middle table without the Scatter.</summary>
    public static readonly WeightedSymbols TopOpening = MiddleRefill;

    /// <summary>The outer table of a spin, paid or free.</summary>
    public static WeightedSymbols Outer(bool free, bool refill) => (free, refill) switch
    {
        (false, false) => OuterOpening,
        (false, true) => OuterRefill,
        (true, false) => FreeOuterOpening,
        (true, true) => FreeOuterRefill,
    };

    /// <summary>
    /// What a tall box shows when it is laid, and what a silver one turns into when it wins: a paying symbol, never the Wild
    /// (which is what a GOLD box turns into) and never the Scatter. The rich symbols are rarer here than on a plain cell of
    /// the middle reels, because a box of them covers a whole run on its reel.
    /// </summary>
    public static readonly WeightedSymbols BoxSymbols = new(
        (Ten, 2_000), (Jack, 2_000), (Queen, 2_000), (King, 1_300), (Ace, 1_300),
        (Green, 500), (Blue, 500), (Violet, 200), (Pink, 100), (Red, 70), (Yellow, 30));

    // ----- the tall boxes ------------------------------------------------------------------------------------------------

    /// <summary>
    /// How often each of the middle four reels carries a tall box on a spin's opening board. 🔴 A box is laid ONLY on an
    /// opening board and never moves afterwards: that is what lets the client carry it from one step of a cascade to the
    /// next by its position (T778/C6_AZTEC_FullApiAdapter.ts:394-412 <c>buildTransformTargetByCurrentId</c>, which looks the
    /// box up in the PREVIOUS grid by its first cell). A box that appeared mid-cascade, or moved, would leave the client's
    /// reconcile with nothing to match and print "[C6_AZTEC] Skip …".
    /// </summary>
    public const int BoxBp = 2_000;

    /// <summary>The same on a free spin, which is the generous part of the game.</summary>
    public const int FreeBoxBp = 3_500;

    /// <summary>The weight of a box two, three and four cells high.</summary>
    public static readonly IReadOnlyList<int> BoxHeightWeights = [60, 30, 10];

    /// <summary>How often a box is laid GOLD rather than silver. A gold one that wins turns straight into a Wild.</summary>
    public const int GoldBp = 2_000;

    /// <summary>The same on a free spin.</summary>
    public const int FreeGoldBp = 3_000;

    // ----- the free round ------------------------------------------------------------------------------------------------

    /// <summary>How many Scatters on a spin's opening board open the free round.</summary>
    public const int ScattersForFree = 4;

    /// <summary>How many free spins the fourth Scatter buys.</summary>
    public const int FreeSpins = 10;

    /// <summary>How many more each Scatter over the fourth buys, on the opening and on a retrigger alike.</summary>
    public const int ExtraSpinsPerScatter = 2;

    // ----- the multiplier ------------------------------------------------------------------------------------------------

    /// <summary>The multiplier a paid spin starts at, and goes back to on the next paid spin.</summary>
    public const int BaseMultiplier = 1;

    /// <summary>What a winning step of a paid spin's cascade adds to it.</summary>
    public const int BaseMultiplierStep = 1;

    /// <summary>The multiplier a free round starts at. It is kept for the WHOLE round, across its spins.</summary>
    public const int FreeMultiplier = 2;

    /// <summary>What a winning step of the free round adds to it.</summary>
    public const int FreeMultiplierStep = 2;

    /// <summary>
    /// 🔴 The highest multiplier there is. The client draws whatever it is sent (T782/C6_AZTEC_MultiplierController.ts, whose
    /// <c>maxMultiplier</c> is 0, meaning no cap of its own), so the cap is the server's and it is here to bound the money
    /// rather than the picture: a free round that kept winning would otherwise climb without end.
    /// </summary>
    public const int MostMultiplier = 200;

    // ----- the brakes ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// 🔴 The most steps one spin's cascade may run. A cascade ends of its own accord when a board pays nothing; this bounds
    /// the case where it does not, and each step is one HTTP call of the client's, so it bounds the calls as well. When it
    /// fires the step is paid and the cascade ends there — the client follows <c>next_spin_type</c> and needs no winless
    /// board to stop (T778/C6_AZTEC_FullApiAdapter.ts:155 <c>checkCascade</c>).
    /// </summary>
    public const int MostCascades = 30;

    /// <summary>
    /// 🔴 The most one play session may pay, in coins — twenty-five thousand times a spin, a spin being twenty coins. A step
    /// that would carry the session past it pays only up to it and finishes the session, free spins left or not. It is a
    /// brake and not a rule the player meets: the measured sessions come nowhere near it.
    /// </summary>
    public const long MostSessionCoins = 500_000;

    /// <summary>
    /// The most boards a spin ordered to pay NOTHING may be drawn before the spin is refused. Far more than the auto-lose
    /// ever needs: a board pays nothing well over half the time.
    /// </summary>
    public const int LosingDraws = 10_000;

    /// <summary>
    /// What each big-win order guarantees, in BETS: the three tiers the client itself draws a banner for. Its own ladder is
    /// <c>winThresholds = [2, 5, 10, 35, 50]</c> (T776/C6_AZTEC_GameManager.ts:41, read at <c>:777-786</c>
    /// <c>resolveWinTier</c>), and only the last three have banner art — <c>big_win</c>, <c>mega_win</c>, <c>supermega_win</c>
    /// (T781/C6_AZTEC_WinAnimation.ts:19-24, named in T777/C6_AZTEC_Domain.ts:11-18). So an operator orders the win the
    /// player SEES a banner for, and the order promises the floor of that banner, never a ceiling.
    /// </summary>
    public static readonly IReadOnlyList<int> AimBets = [10, 35, 50];

    /// <summary>
    /// The most boards a spin aiming at a big win may be drawn before it settles for the richest it drew. A board that pays
    /// at all is common and the aim of one spin is a share of the round's, so the first draws usually serve; the budget is
    /// here so that a spin can never hang, and the free round's own retrigger (see <see cref="AimBets"/>) is what carries a
    /// round whose draws all fell short.
    /// </summary>
    public const int AimedDraws = 2_000;

    // ----- drawing -------------------------------------------------------------------------------------------------------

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
