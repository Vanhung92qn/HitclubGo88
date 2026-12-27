namespace Games.Plinko;

/// <summary>Where a spin's balls came from. The same numbers the spin's row keeps.</summary>
public enum OutcomeSource
{
    /// <summary>Drawn by the board.</summary>
    Drawn = 1,

    /// <summary>Laid by an operator's standing order (docs/TINH-NANG-CHO-PHEP.md).</summary>
    Forced = 2,

    /// <summary>The auto-lose took it.</summary>
    AutoLost = 3,
}

/// <summary>
/// What an operator has set for a spin (docs/TINH-NANG-CHO-PHEP.md). Read inside the spin's own transaction, so an order is
/// used once and by one spin.
/// </summary>
/// <param name="Steps">
/// A standing order naming where EVERY ball of the next spin falls, as distances from the middle; null for none. It must hold
/// exactly as many as the spin drops, or the order is not for this spin and is left waiting.
/// </param>
/// <param name="AutoLoseBp">Parts of ten thousand of spins the auto-lose takes.</param>
/// <param name="Pop">
/// An operator's order that this spin pop the jackpot (docs/cong/go88/HOP-DONG-PLINKO.md §14). It comes with <see cref="Steps"/>
/// that put every ball in the middle bin, so the Spin Bonus bar fills as the client watches; the wheel is then held on its BONUS
/// slice and the mini game it opens pops. Ordered without such steps, the spin is refused rather than drawn another way (rule 16).
/// </param>
public sealed record SpinLevers(IReadOnlyList<int>? Steps, int AutoLoseBp, bool Pop = false)
{
    public static SpinLevers None { get; } = new(null, 0);
}

/// <summary>
/// One spin of Plinko, drawn whole: its balls, the lucky wheel its Spin Bonus bar earned, and the mini game that wheel's BONUS
/// slice opened. The jackpot's amount is not here — the pool is money, and only the ledger knows what is in it; the rules say
/// whether it pops.
/// </summary>
/// <param name="MeterPoints">What the spin's balls added to the "Thử Vận May" meter of this bet level.</param>
public sealed record PlinkoSpin(
    long Stake,
    int Balls,
    long TotalBet,
    IReadOnlyList<BallFall> Falls,
    WheelSlice? Wheel,
    long WheelPay,
    MiniGameVisit? MiniGame,
    int MeterPoints,
    OutcomeSource Source)
{
    /// <summary>What the bins paid.</summary>
    public long BallsPaid => Falls.Sum(fall => fall.Pay);

    /// <summary>What the spin paid, the jackpot apart: its bins, its wheel and its mini game.</summary>
    public long Paid => BallsPaid + WheelPay + (MiniGame?.Paid ?? 0);

    /// <summary>Whether the spin pops the jackpot of its bet level.</summary>
    public bool Jackpot => MiniGame?.Jackpot ?? false;

    /// <summary>How many of its balls landed in the middle bin — what filled, or did not fill, the Spin Bonus bar.</summary>
    public int MiddleBalls => Falls.Count(fall => fall.Step == Board.Middle);
}

/// <summary>
/// Plinko's rules, pure (CLAUDE.md §8): one spin drops its balls on <see cref="Board"/>, the balls that land in the middle bin
/// charge the Spin Bonus bar, a bar that fills spins <see cref="LuckyWheel.MainGame"/>, and that wheel's BONUS slice opens a
/// <see cref="MiniGameRules"/> round. Nothing here reads a clock, a socket or a database.
/// </summary>
public static class PlinkoRules
{
    /// <summary>The bins an auto-lost spin may use: the middle one and the 0.2× pair, so the spin always gives back less than it cost.</summary>
    private const int AutoLoseHighestStep = 1;

    /// <summary>One spin, drawn whole.</summary>
    /// <param name="stake">What one ball is bet: a level of <see cref="PlinkoGame.BetLevels"/>.</param>
    /// <param name="balls">How many balls it drops: a count of <see cref="PlinkoGame.BallCounts"/>.</param>
    public static PlinkoSpin Spin(IRandomSource random, long stake, int balls, SpinLevers levers)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(levers);
        var totalBet = PlinkoGame.TotalBet(stake, balls);

        var (steps, source) = Lay(random, balls, levers);
        var threshold = LuckyWheel.BarThreshold(balls);
        var falls = Fill(random, stake, steps);
        var barFull = falls.Count(fall => fall.Step == Board.Middle) >= threshold;

        // 🔴 An ordered pop whose balls do not fill the bar would have the client show a pop with no wheel to open it: nothing is
        // drawn (CLAUDE.md rule 16). The order is written with middle-bin balls, so this says the writer and the rules agree.
        if (levers.Pop && !barFull)
        {
            throw new ArgumentException(
                $"A Plinko pop was ordered for a spin of {balls} balls whose bins do not fill the Spin Bonus bar.", nameof(levers));
        }

        // The bar truly counts: the wheel comes when the spin's middle-bin balls reach the bar's mark, and never otherwise.
        // An auto-lost spin takes no wheel, whatever its balls did.
        WheelSlice? wheel = null;
        MiniGameVisit? mini = null;
        if (source != OutcomeSource.AutoLost && barFull)
        {
            // An ordered pop holds the wheel on BONUS - the one slice that opens the mini game, where the jackpot lives.
            wheel = levers.Pop ? LuckyWheel.SliceOf(LuckyWheel.BonusBp, mainGame: true) : LuckyWheel.Spin(LuckyWheel.MainGame, random);
            if (wheel.Value.PayBp == LuckyWheel.BonusBp)
            {
                mini = MiniGameRules.Draw(random, stake, levers.Pop);
            }
        }

        return new PlinkoSpin(
            stake,
            balls,
            totalBet,
            falls,
            wheel,
            wheel is { } slice ? LuckyWheel.Pay(slice, stake) : 0,
            mini,
            falls.Sum(fall => fall.MeterPoints),
            source);
    }

    /// <summary>A visit to the mini game a won "Thử Vận May" opens: no bet, no bins of its own, the same rounds a BONUS slice gives.</summary>
    public static MiniGameVisit TryYourLuck(IRandomSource random, long stake)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!PlinkoGame.IsBetLevel(stake))
        {
            throw new ArgumentOutOfRangeException(nameof(stake), stake, "Plinko has no such bet level.");
        }

        return MiniGameRules.Draw(random, stake);
    }

    /// <summary>Where the spin's balls fall: an operator's order, the auto-lose, or the board.</summary>
    private static (int[] Steps, OutcomeSource Source) Lay(IRandomSource random, int balls, SpinLevers levers)
    {
        if (levers.Steps is { } ordered)
        {
            if (ordered.Count != balls || ordered.Any(step => step is < Board.Middle or >= Board.Steps))
            {
                throw new ArgumentException($"An order of {levers.Steps.Count} bins is not an order for a spin of {balls} balls.", nameof(levers));
            }

            return ([.. ordered], OutcomeSource.Forced);
        }

        if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            return ([.. Enumerable.Range(0, balls).Select(_ => DropLosing(random))], OutcomeSource.AutoLost);
        }

        return ([.. Enumerable.Range(0, balls).Select(_ => Board.Drop(random))], OutcomeSource.Drawn);
    }

    /// <summary>A ball of an auto-lost spin: the middle bin or the 0.2× pair, each by the weight the board gives it.</summary>
    private static int DropLosing(IRandomSource random)
    {
        var total = 0;
        for (var step = Board.Middle; step <= AutoLoseHighestStep; step++)
        {
            total += Board.WeightOf(step);
        }

        var roll = random.NextBelow(total);
        for (var step = Board.Middle; step < AutoLoseHighestStep; step++)
        {
            if (roll < Board.WeightOf(step))
            {
                return step;
            }

            roll -= Board.WeightOf(step);
        }

        return AutoLoseHighestStep;
    }

    /// <summary>
    /// What each ball carries besides its bin: its pay, the meter points it struck a bonus peg for, and its share of the Spin
    /// Bonus bar. Only a ball in the middle bin charges the bar, and the first <paramref name="threshold"/> of them fill it
    /// exactly — the last one takes the remainder, so the parts add up to a whole bar to the last part in a billion.
    /// </summary>
    private static BallFall[] Fill(IRandomSource random, long stake, int[] steps)
    {
        var points = new int[steps.Length];
        for (var index = 0; index < steps.Length; index++)
        {
            points[index] = random.NextBelow(PayRates.Scale) < Meter.HitBp ? Meter.PointsPerHit : 0;
        }

        return Falls(stake, steps, points);
    }

    /// <summary>
    /// A spin's balls, whole, from the bins they fell in and the points they carried: what each pays and its share of the Spin
    /// Bonus bar. Nothing here is drawn, so a spin read back from its row is the spin that was played.
    /// </summary>
    public static BallFall[] Falls(long stake, IReadOnlyList<int> steps, IReadOnlyList<int> points)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count != steps.Count)
        {
            throw new ArgumentException($"A spin of {steps.Count} balls carried {points.Count} ball's points.", nameof(points));
        }

        const int FullBar = 1_000_000_000;
        var threshold = LuckyWheel.BarThreshold(steps.Count);
        var share = FullBar / threshold;
        var falls = new BallFall[steps.Count];
        var middle = 0;
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var charge = 0;
            if (step == Board.Middle)
            {
                middle++;
                charge = middle < threshold ? share : middle == threshold ? FullBar - ((threshold - 1) * share) : 0;
            }

            falls[index] = new BallFall(step, Board.Pay(step, stake), points[index], charge);
        }

        return falls;
    }
}
