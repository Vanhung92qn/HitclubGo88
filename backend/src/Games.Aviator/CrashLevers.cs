namespace Games.Aviator;

/// <summary>
/// The admin's levers on where the bird dies (docs/THIET-KE-AVIATOR.md §15). Pure: what is drawn, set or staked comes in; the
/// database applies the answer under the round's lock.
/// </summary>
public static class CrashLevers
{
    /// <summary>How far ahead of the bird a crash may be moved in flight: the driver reads the round every 100 ms, so it sees the new point in time.</summary>
    public const long LeastLeadMs = 1_000;

    /// <summary>How far ahead of the bird a crash-now aims: the lead, and a quarter of a second for the way to the database.</summary>
    public const long CrashNowLeadMs = LeastLeadMs + 250;

    /// <summary>The lowest point auto-lose lowers a crash to: ×1.01, a bird that does leave the ground.</summary>
    public const int LeastAutoLose = 101;

    /// <summary>
    /// Whether the admin may set a crash point of <paramref name="rate"/> for a round of <paramref name="version"/>: on its curve, and no
    /// higher than an ordinary round of it flies (<see cref="AviatorVersion.OrdinaryCeiling"/>).
    /// </summary>
    public static bool IsCrashRate(int rate, AviatorVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return rate >= RateCurve.Least && rate <= version.OrdinaryCeiling;
    }

    /// <summary>Whether a flight that has flown <paramref name="flownMs"/> may crash at <paramref name="crashMs"/> instead: only ahead of the bird, by the lead.</summary>
    public static bool CanMoveTo(long flownMs, long crashMs) => crashMs >= flownMs + LeastLeadMs;

    /// <summary>The crash of a bird told to crash now after <paramref name="flownMs"/>: the first rate past the lead, no higher than an ordinary round of <paramref name="version"/> flies.</summary>
    public static int CrashNowRate(long flownMs, AviatorVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return Math.Min(version.Curve.AtMs(flownMs + CrashNowLeadMs) + 1, version.OrdinaryCeiling);
    }

    /// <summary>Whether auto-lose strikes this round: <paramref name="roll"/> is a fair draw in [0, 100).</summary>
    public static bool Strikes(int percent, int roll) => roll < percent;

    /// <summary>
    /// The crash auto-lose lays over <paramref name="drawn"/>: just below the wallets' lowest automatic rate, so that no automatic
    /// cash-out is reached; ×1.01 when a bet has no automatic rate (<paramref name="anyHand"/>), or a distant rate would let its hand
    /// leave high. Never above what was drawn, never below <see cref="LeastAutoLose"/>: a rate of ×1.01 itself is still paid, and a
    /// hand can still leave before the point.
    /// </summary>
    public static int AutoLose(int drawn, IEnumerable<int> autoRates, bool anyHand)
    {
        ArgumentNullException.ThrowIfNull(autoRates);
        var lowest = anyHand ? LeastAutoLose : autoRates.DefaultIfEmpty(LeastAutoLose).Min();
        return Math.Min(drawn, Math.Max(LeastAutoLose, lowest - 1));
    }
}
