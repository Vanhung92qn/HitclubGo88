namespace Games.Plinko;

/// <summary>
/// Rates are whole parts of ten thousand (CLAUDE.md §3.2 rule 8): a multiplier is never a <c>double</c>, and a pay that would not
/// come out whole is a broken table, never a rounding that would make money vanish.
/// </summary>
public static class PayRates
{
    public const int Scale = 10_000;

    /// <summary><paramref name="stake"/> × <paramref name="rateBp"/> ÷ <see cref="Scale"/>, exact.</summary>
    /// <exception cref="InvalidOperationException">
    /// The rate does not meet the stake on a whole amount. Every rate of this game meets every bet level of
    /// <see cref="PlinkoGame.BetLevels"/> (PlinkoPaytableTests holds them to it), so this never fires at run time; were it to,
    /// nothing is paid (CLAUDE.md rule 16).
    /// </exception>
    public static long Pay(long stake, long rateBp)
    {
        var amount = checked(stake * rateBp);
        if (amount % Scale != 0)
        {
            throw new InvalidOperationException($"The rate {rateBp} does not pay a whole amount on the stake {stake}.");
        }

        return amount / Scale;
    }
}

/// <summary>
/// Plinko's board: fifteen bins in a row, the one in the middle and seven pairs out from it, the pair farther out paying more
/// (the bins' art, <c>subgames/plinko/Spines/PLINKO/PLINKO.json</c> animations <c>hs02</c>…<c>hs1000</c>, each <c>_left</c> and
/// <c>_right</c>, and the scene's <c>Skeleton_Bin_*</c> with <c>idBin</c> 1-14; the middle bin's art is <c>Spinbonus_idle</c>).
/// <para>
/// A ball is told to the client by the MULTIPLIER of the bin it fell in, never by the bin's number: <c>bn</c> is matched against
/// the list the subscribe frame sent (<c>aBn</c>, PlinkoController.ts:325-328 — <c>lsHeSoConfig</c>), and
/// <c>PlinkoCommon.getPathToFollowByMultiply</c> (PlinkoCommon.ts:229-263) then picks one of the pre-drawn paths that end in a bin
/// of that multiplier. Which of the pair the ball lands in is the client's own coin toss (<c>isFlipPath</c>, PlinkoBall.ts:50), so
/// the board draws a DISTANCE from the middle and nothing more.
/// </para>
/// 🔴 A multiplier the subscribe frame did not list leaves <c>getPathToFollowByMultiply</c> returning null; the client then drops the
/// ball without ever adding it to <c>lsBalls</c> (PlinkoController.ts:488), so the round never ends and the Start button never comes
/// back. Every ball of a spin carries a multiplier of <see cref="Multipliers"/>.
/// </summary>
public static class Board
{
    /// <summary>How many bins the board has: the middle one and seven pairs.</summary>
    public const int Bins = 15;

    /// <summary>How many distances from the middle there are: 0 (the middle bin) to 7 (the outermost pair).</summary>
    public const int Steps = 8;

    /// <summary>The distance of the middle bin — the "Spin Bonus" bin, which pays nothing and charges the lucky wheel's bar instead.</summary>
    public const int Middle = 0;

    /// <summary>What the weights of all fifteen bins add up to.</summary>
    public const int WeightTotal = 1_000_000;

    /// <summary>
    /// What a bin pays, in parts of ten thousand of the bet on ONE ball, by distance from the middle: 0 · 0.2 · 0.5 · 2 · 6 · 25 ·
    /// 150 · 1000, as the bins' art prints them.
    /// </summary>
    private static readonly int[] PayBp = [0, 2_000, 5_000, 20_000, 60_000, 250_000, 1_500_000, 10_000_000];

    /// <summary>
    /// The weight of ONE bin at each distance — the middle has one bin, every other distance two — out of <see cref="WeightTotal"/>
    /// over the whole board.
    /// <para>
    /// A 14-row Plinko's own binomial (3432 · 3003 · 2002 · 1001 · 364 · 91 · 14 · 1 out of 16384) pays 136 % at these multipliers,
    /// so the three outermost pairs and the 6× pair are thinned and what they give up goes to the middle bin. The shape still falls
    /// away from the middle without a step up anywhere (PlinkoPaytableTests), and the board pays 87.589 % — the rest of the 95 %
    /// the game returns comes from the lucky wheel, the mini game and the jackpot (<see cref="PlinkoGame"/>).
    /// </para>
    /// </summary>
    private static readonly int[] BinWeight = [225_326, 183_289, 122_192, 61_096, 18_000, 2_500, 250, 10];

    static Board()
    {
        // The board is drawn by one roll over WeightTotal: a table that does not add up would silently bias the last distance.
        var total = BinWeight[Middle];
        for (var step = Middle + 1; step < Steps; step++)
        {
            total += 2 * BinWeight[step];
        }

        if (total != WeightTotal)
        {
            throw new InvalidOperationException($"Plinko's bins weigh {total}, not {WeightTotal}: the board cannot be drawn.");
        }
    }

    /// <summary>Every multiplier the board has, smallest first: the subscribe frame's <c>aBn</c>.</summary>
    public static IReadOnlyList<decimal> Multipliers { get; } = [.. PayBp.Select(bp => bp / (decimal)PayRates.Scale)];

    /// <summary>What a bin at this distance pays, in parts of ten thousand of the bet on one ball.</summary>
    public static int PayBpOf(int step) => PayBp[Guarded(step)];

    /// <summary>What a bin at this distance pays on a bet of <paramref name="stake"/> on one ball.</summary>
    public static long Pay(int step, long stake) => PayRates.Pay(stake, PayBpOf(step));

    /// <summary>The multiplier the wire names a bin at this distance by: <c>bn</c>.</summary>
    public static decimal MultiplierOf(int step) => Multipliers[Guarded(step)];

    /// <summary>The weight of ONE bin at this distance.</summary>
    public static int BinWeightOf(int step) => BinWeight[Guarded(step)];

    /// <summary>The weight of every bin at this distance together: one bin in the middle, two anywhere else.</summary>
    public static int WeightOf(int step) => Guarded(step) == Middle ? BinWeight[Middle] : 2 * BinWeight[step];

    /// <summary>Where one ball falls: a distance from the middle, drawn over the whole board's weight.</summary>
    public static int Drop(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.NextBelow(WeightTotal);
        for (var step = Middle; step < Steps; step++)
        {
            var weight = WeightOf(step);
            if (roll < weight)
            {
                return step;
            }

            roll -= weight;
        }

        // Unreachable: the static constructor proved the weights add up to WeightTotal.
        throw new InvalidOperationException($"A roll of {random} fell through Plinko's board.");
    }

    /// <summary>
    /// Where one ball falls when it may not fall in the middle: the same board without its middle bin. Used only to keep a mini
    /// game from paying nothing at all (<see cref="MiniGameRules"/>) — a visit that moved no money would have no ledger
    /// transaction to live in.
    /// </summary>
    public static int DropOutside(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.NextBelow(WeightTotal - WeightOf(Middle));
        for (var step = Middle + 1; step < Steps; step++)
        {
            var weight = WeightOf(step);
            if (roll < weight)
            {
                return step;
            }

            roll -= weight;
        }

        // Unreachable: the static constructor proved the weights add up to WeightTotal.
        throw new InvalidOperationException("A roll fell through Plinko's board outside its middle bin.");
    }

    private static int Guarded(int step) =>
        step is >= Middle and < Steps ? step : throw new ArgumentOutOfRangeException(nameof(step), step, $"A Plinko bin is {Middle} to {Steps - 1} steps from the middle.");
}
