using Platform.Core.Ledger;

namespace Games.BanCa;

/// <summary>What one hit did: whether it caught its fish, and the multiplier the catch pays (0 for a miss).</summary>
public readonly record struct CatchOutcome(bool Caught, int Multiplier)
{
    public static CatchOutcome Missed => new(false, 0);

    /// <summary>The money the catch pays a bullet of <paramref name="bet"/>: bet × multiplier, never above the client's exact range.</summary>
    public long PayFor(long bet)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bet);
        if (!Caught)
        {
            return 0;
        }

        var pay = checked(bet * Multiplier);
        return pay <= MoneyLimits.MaxAbsoluteAmount ? pay : throw new OverflowException("A catch pays more than the client can show exactly.");
    }
}

/// <summary>
/// Whether a hit catches its fish (docs/THIET-KE-BAN-CA.md §2.2): the server's draw, never the client's. With a return to
/// player of <c>r</c> parts in ten thousand and a fish worth <c>m</c>, a hit catches with probability r / (10000·m), so each
/// hit is worth exactly r / 10000 of its bet on average, whatever the fish. Integers only: a draw U, uniform in
/// [0, 10000·m), catches exactly when U &lt; r — no rounding anywhere. A ranged fish uses the sum of its multipliers for m and
/// the count of them on the other side; its multiplier is drawn after the catch, each value equally likely.
/// </summary>
public static class CatchOdds
{
    /// <summary>The scale of a return to player: 10000 is 100%.</summary>
    public const int RtpScale = 10_000;

    /// <summary>
    /// No catch pays more than this many bullets — a bound, not a fish (the catalogue's largest is 500): with every bet at
    /// most <see cref="MostBet"/>, a catch's pay is always exact in JavaScript, so a batch never fails on its arithmetic.
    /// </summary>
    public const int MostMultiplier = 10_000;

    /// <summary>The largest bullet a room may offer: <see cref="MostMultiplier"/> of them still fit the client's exact range.</summary>
    public const long MostBet = MoneyLimits.MaxAbsoluteAmount / MostMultiplier;

    /// <summary>One hit of <paramref name="kind"/>, at a return of <paramref name="rtpBasisPoints"/> parts in ten thousand.</summary>
    /// <exception cref="NotSupportedException">The kind's catch is a feature of a later batch (or a boss, which a hit never catches).</exception>
    public static CatchOutcome Decide(FishKind kind, int rtpBasisPoints, IRandomSource random) => Decide(kind, LuckyFish.None, rtpBasisPoints, random);

    /// <summary>
    /// One hit of a fish of <paramref name="kind"/> that pays <paramref name="lucky"/> times its multiplier (<see cref="LuckyFish"/>; 1 for
    /// a fish that is not lucky): it catches as a fish worth that many times as much, and pays the multiplier drawn times them.
    /// </summary>
    public static CatchOutcome Decide(FishKind kind, int lucky, int rtpBasisPoints, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(random);
        var (wins, draws) = Odds(kind, lucky, rtpBasisPoints);
        if (random.NextBelow(draws) >= wins)
        {
            return CatchOutcome.Missed;
        }

        var values = kind.MultiplierValues;
        return new CatchOutcome(true, checked((values.Count == 1 ? values[0] : values[random.NextBelow(values.Count)]) * lucky));
    }

    /// <summary>
    /// One hit on a special fish (<see cref="SpecialFish"/>), worth <paramref name="worth"/> bullets in all — its own and what
    /// its catch brings along: it catches with probability rtp / (10000·worth), exactly — a draw U uniform in [0, 10000·worth)
    /// catches when U &lt; rtp — so the hit is worth the return of its bet on average when the catch pays the worth.
    /// </summary>
    public static bool CatchesWorth(int worth, int rtpBasisPoints, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(worth);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(worth, MostMultiplier);
        ArgumentOutOfRangeException.ThrowIfNegative(rtpBasisPoints);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rtpBasisPoints, RtpScale);
        ArgumentNullException.ThrowIfNull(random);
        return random.NextBelow(RtpScale * worth) < rtpBasisPoints;
    }

    /// <summary>
    /// The exact probability of a catch as the fraction <c>wins / draws</c> the draw uses: <c>draws</c> = 10000 × the sum of
    /// the kind's multipliers, <c>wins</c> = the return × their count.
    /// </summary>
    public static (int Wins, int Draws) Odds(FishKind kind, int rtpBasisPoints) => Odds(kind, LuckyFish.None, rtpBasisPoints);

    /// <summary>
    /// The odds of a fish that pays <paramref name="lucky"/> times its multiplier: <c>draws</c> = 10000 × the sum of the kind's
    /// multipliers × the times, <c>wins</c> = the return × their count — the times' pay balanced by their rarer catch, exactly.
    /// </summary>
    public static (int Wins, int Draws) Odds(FishKind kind, int lucky, int rtpBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentOutOfRangeException.ThrowIfNegative(rtpBasisPoints);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rtpBasisPoints, RtpScale);
        var values = kind.MultiplierValues;
        ArgumentOutOfRangeException.ThrowIfLessThan(lucky, LuckyFish.None);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lucky, LuckyFish.Most);
        if ((long)kind.MaxMultiplier * lucky > MostMultiplier)
        {
            throw new OverflowException($"Fish kind {kind.Kind} times {lucky} pays more than a catch may.");
        }

        var draws = checked(RtpScale * kind.MultiplierSum * lucky);
        var wins = checked((long)rtpBasisPoints * values.Count);
        return draws <= int.MaxValue
            ? ((int)wins, (int)draws)
            : throw new OverflowException($"Fish kind {kind.Kind} is worth more than one draw can weigh.");
    }
}
