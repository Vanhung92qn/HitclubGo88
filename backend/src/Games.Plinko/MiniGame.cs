namespace Games.Plinko;

/// <summary>
/// One ball as the wire tells it (<c>rs[]</c>: <c>{bn, wA, sP, p}</c>, PlinkoController.ts:481-500 and
/// PlinkoMiniGameData.ts:77-93).
/// </summary>
/// <param name="Step">How far from the middle the bin is; the wire names it by its multiplier (<see cref="Board.MultiplierOf"/>).</param>
/// <param name="Pay">What the bin paid: <c>wA</c>.</param>
/// <param name="MeterPoints">
/// What the ball adds to the mini game meter: <c>p</c>. Above zero the client sends the ball down a path that touches one of the
/// three bonus pegs (<c>getPathToFollowByMultiply(bn, p &gt; 0)</c>, PlinkoCommon.ts:229-263), so this is also what makes a ball
/// strike one.
/// </param>
/// <param name="BarChargePpb">
/// What the ball adds to the Spin Bonus bar, in parts of a billion of a full bar: <c>sP</c> (PlinkoCommon.ts:264-292). The parts of
/// a spin's balls add up to exactly one billion when the bar is meant to fill.
/// </param>
public readonly record struct BallFall(int Step, long Pay, int MeterPoints, int BarChargePpb);

/// <summary>
/// One level of a mini game round: its free balls, the wheel it may award, and whether it pops the jackpot.
/// <para>
/// 🔴 <paramref name="Balls"/> is held to what the client can draw. The free-ball wheel divides it by 2^level and plays the
/// animation named after the result — <c>BallBonus_result_20</c> to <c>_100</c>, in tens (PlinkoWheel.ts:101-141), picked in
/// <c>spinWheelToGetFreeBall</c> (PlinkoMiniGameController.ts:314-338). A quotient the wheel has no animation for leaves the
/// wheel without a stopping animation, its complete listener never fires, and the mini game hangs before a single ball drops.
/// <see cref="MiniGameRules.IsDrawableBallCount"/> states the rule and PlinkoMiniGameTests holds every round the rules can draw to it.
/// </para>
/// </summary>
/// <param name="Level">Which level this is, counted from zero; the wire's <c>cLv</c> counts from one.</param>
/// <param name="Wheel">The lucky wheel this level awards, or null for none: <c>iLw</c>, <c>mLw</c>.</param>
/// <param name="WheelPay">What that wheel paid: <c>wALw</c>.</param>
/// <param name="Jackpot">Whether this level pops the jackpot, which ends the round: <c>iJ</c>.</param>
public sealed record MiniGameLevel(int Level, int Balls, IReadOnlyList<BallFall> Falls, WheelSlice? Wheel, long WheelPay, bool Jackpot)
{
    /// <summary>What this level's balls paid, the wheel apart.</summary>
    public long BallsPaid => Falls.Sum(fall => fall.Pay);

    /// <summary>What the level's ring is filled by: the points of its balls, so the ring fills as the last one lands. The wire's <c>tP</c>.</summary>
    public int MeterTotal => Math.Max(1, Falls.Sum(fall => fall.MeterPoints));

    /// <summary>What the level paid in all, the jackpot apart: the wire's <c>tWA</c>.</summary>
    public long Paid => BallsPaid + WheelPay;
}

/// <summary>
/// One mini game round: its levels in order, the last of which may pop the jackpot. The client plays <c>minigame1</c> and, when
/// there is one, <c>minigame2</c> after it (PlinkoMiniGameData.ts:20-75).
/// </summary>
public sealed record MiniGameRound(IReadOnlyList<MiniGameLevel> Levels)
{
    /// <summary>Whether the round pops the jackpot.</summary>
    public bool Jackpot => Levels.Count > 0 && Levels[^1].Jackpot;

    /// <summary>What the round paid, the jackpot apart.</summary>
    public long Paid => Levels.Sum(level => level.Paid);
}

/// <summary>
/// Both halves of one visit to the mini game: the first round and, now and then, a second one played straight after it
/// (<c>wMn1</c> and <c>wMn2</c> of a spin, keys "1" and "2" of the 1908 frame).
/// </summary>
public sealed record MiniGameVisit(MiniGameRound First, MiniGameRound? Second)
{
    public bool Jackpot => First.Jackpot || (Second?.Jackpot ?? false);

    /// <summary>What the visit paid, the jackpot apart.</summary>
    public long Paid => First.Paid + (Second?.Paid ?? 0);
}

/// <summary>
/// How a mini game round is drawn. Kept short on purpose (the lead, 2026-12-27: one or two levels): a level's free balls double
/// with the level, and a long ladder would drop hundreds of balls one at a time.
/// </summary>
public static class MiniGameRules
{
    /// <summary>The free-ball wheel's slices: what a level's ball count divided by 2^level must come to.</summary>
    public static IReadOnlyList<int> WheelBallCounts { get; } = [20, 30, 40, 50, 60, 70, 80, 90, 100];

    /// <summary>What a level 0 round starts with, drawn evenly: every slice of the wheel.</summary>
    private static readonly int[] FirstLevelCounts = [20, 30, 40, 50, 60, 70, 80, 90, 100];

    /// <summary>What level 1 awards, drawn evenly: twice a slice, and only the four lowest, so a round stays under 200 balls.</summary>
    private static readonly int[] SecondLevelCounts = [40, 60, 80, 100];

    /// <summary>The chance in parts of ten thousand that a round goes on to a second level.</summary>
    public const int SecondLevelBp = 4_000;

    /// <summary>The chance in parts of ten thousand that a level awards a lucky wheel of its own.</summary>
    public const int LevelWheelBp = 2_500;

    /// <summary>The chance in parts of ten thousand that a round's last level pops the jackpot.</summary>
    public const int JackpotBp = 20;

    /// <summary>The chance in parts of ten thousand that a visit to the mini game is followed by a second round.</summary>
    public const int SecondRoundBp = 1_000;

    /// <summary>One ball in this many carries a mini game point, so the level's ring fills as its balls land.</summary>
    private const int PointBallInEvery = 4;

    /// <summary>How many of a level's balls charge the Spin Bonus bar when the level has won a wheel: the bar fills just as the last lands.</summary>
    private const int BarChargeBalls = 4;

    /// <summary>Whether the client's free-ball wheel can stop on this count at this level.</summary>
    public static bool IsDrawableBallCount(int level, int balls)
    {
        if (level is < 0 or > 30)
        {
            return false;
        }

        var divisor = 1 << level;
        return balls % divisor == 0 && WheelBallCounts.Contains(balls / divisor);
    }

    /// <summary>One visit to the mini game at a bet of <paramref name="stake"/> on one ball.</summary>
    /// <param name="pop">
    /// An operator's order that this visit pop the jackpot (docs/cong/go88/HOP-DONG-PLINKO.md §14): its first round's last level pops,
    /// and there is no second round, exactly as a drawn pop goes. Everything else about the visit is still drawn.
    /// </param>
    public static MiniGameVisit Draw(IRandomSource random, long stake, bool pop = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var first = DrawRound(random, stake, pop);

        // A second round only when the first did not pop: a pop pays the pool, and the pool pays once.
        var second = !first.Jackpot && random.NextBelow(PayRates.Scale) < SecondRoundBp ? DrawRound(random, stake, pop: false) : null;
        return new MiniGameVisit(first, second);
    }

    private static MiniGameRound DrawRound(IRandomSource random, long stake, bool pop)
    {
        var counts = new List<int> { FirstLevelCounts[random.NextBelow(FirstLevelCounts.Length)] };
        if (random.NextBelow(PayRates.Scale) < SecondLevelBp)
        {
            counts.Add(SecondLevelCounts[random.NextBelow(SecondLevelCounts.Length)]);
        }

        // An ordered pop still draws its roll, so the operator's order costs the same randomness as a drawn round: the
        // levels that follow are laid from the same stream whether the pop was ordered or drawn.
        var jackpot = random.NextBelow(PayRates.Scale) < JackpotBp || pop;
        var levels = new List<MiniGameLevel>(counts.Count);
        for (var level = 0; level < counts.Count; level++)
        {
            var balls = counts[level];
            if (!IsDrawableBallCount(level, balls))
            {
                // The client would hang on a count its wheel cannot stop on: nothing is drawn (CLAUDE.md rule 16).
                throw new InvalidOperationException($"A Plinko mini game level {level} of {balls} balls is one the client cannot draw.");
            }

            var wheel = random.NextBelow(PayRates.Scale) < LevelWheelBp ? LuckyWheel.Spin(LuckyWheel.MiniGame, random) : (WheelSlice?)null;
            levels.Add(new MiniGameLevel(
                level,
                balls,
                DrawFalls(random, stake, balls, chargesBar: wheel is not null, mustPay: level == 0),
                wheel,
                wheel is { } slice ? LuckyWheel.Pay(slice, stake) : 0,
                Jackpot: jackpot && level == counts.Count - 1));
        }

        return new MiniGameRound(levels);
    }

    /// <summary>
    /// A level's balls. One in four carries a point, so the ring round the wheel fills as the level's last balls land; when the
    /// level has won a wheel, four of the balls charge the Spin Bonus bar a quarter each, so the bar is full as the wheel appears.
    /// Neither is money: the level's wheel was drawn with the level.
    /// </summary>
    private static BallFall[] DrawFalls(IRandomSource random, long stake, int balls, bool chargesBar, bool mustPay)
    {
        var steps = new int[balls];
        var middle = 0;
        for (var index = 0; index < balls; index++)
        {
            steps[index] = Board.Drop(random);
            middle += steps[index] == Board.Middle ? 1 : 0;
        }

        // A visit that paid nothing at all would move no money, and so would have no ledger transaction to be written in
        // (ledger.assert_transaction_has_entries). Twenty balls all in the middle bin is one draw in 10^13, and this is what keeps
        // it from ever being the one that cannot be recorded: the last ball of the first level falls outside the middle.
        if (mustPay && middle == balls)
        {
            steps[^1] = Board.DropOutside(random);
        }

        return Falls(stake, steps, chargesBar);
    }

    /// <summary>
    /// A level's balls, whole, from the bins they fell in: what each pays, the point one in four carries and its share of the
    /// Spin Bonus bar. Nothing here is drawn, so a level read back from its row is the level that was played.
    /// </summary>
    public static BallFall[] Falls(long stake, IReadOnlyList<int> steps, bool chargesBar)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var balls = steps.Count;
        if (balls < BarChargeBalls)
        {
            throw new ArgumentException($"A Plinko mini game level of {balls} balls cannot charge the bar in {BarChargeBalls}.", nameof(steps));
        }

        var falls = new BallFall[balls];
        var charge = chargesBar ? 1_000_000_000 / BarChargeBalls : 0;
        for (var index = 0; index < balls; index++)
        {
            var step = steps[index];
            var chargesHere = chargesBar && index % (balls / BarChargeBalls) == 0 && index / (balls / BarChargeBalls) < BarChargeBalls;
            falls[index] = new BallFall(step, Board.Pay(step, stake), index % PointBallInEvery == 0 ? 1 : 0, chargesHere ? charge : 0);
        }

        return falls;
    }
}
