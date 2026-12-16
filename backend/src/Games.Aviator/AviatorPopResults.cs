namespace Games.Aviator;

/// <summary>
/// What a popping round records of its crash in its pop's results — game.jackpot_pop.results, a <c>smallint[]</c> every game's pops share
/// (V031) — and how it is read back: the ONE place that writes or reads them (the lead, 2026-12-16). A version whose rates a smallint holds
/// (Sun Phung, ×100 at most) records its crash as one number, as it always has: {10000}. One whose rates pass it (Classic, ×2,000) records
/// its whole multiplier and its hundredths: {1197, 27} for ×1,197.27 — nothing lost, nothing wrapped. Both ways a shape the version does
/// not write is refused, never guessed at.
/// </summary>
public static class AviatorPopResults
{
    /// <summary>The results <paramref name="version"/> records for a pop whose round crashed at <paramref name="crashRate"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A crash its curve cannot reach.</exception>
    public static IReadOnlyList<int> Of(AviatorVersion version, int crashRate)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (crashRate < RateCurve.Least || crashRate > version.Curve.Cap)
        {
            throw new ArgumentOutOfRangeException(nameof(crashRate), crashRate, $"A crash between {RateCurve.Least} and the curve's cap {version.Curve.Cap}.");
        }

        return Split(version) ? [crashRate / 100, crashRate % 100] : [crashRate];
    }

    /// <summary>The crash a pop of <paramref name="version"/> recorded in <paramref name="results"/>.</summary>
    /// <exception cref="InvalidOperationException">Results the version does not write: none, of another shape, or past its curve.</exception>
    public static int CrashOf(AviatorVersion version, IReadOnlyList<int>? results)
    {
        ArgumentNullException.ThrowIfNull(version);
        var crash = (Split(version), results) switch
        {
            (true, [var whole, var hundredths and >= 0 and <= 99]) when whole >= 1 => (long)whole * 100 + hundredths,
            (false, [var rate]) => rate,
            _ => -1L,
        };
        return crash >= RateCurve.Least && crash <= version.Curve.Cap
            ? (int)crash
            : throw new InvalidOperationException(
                $"An Aviator pop's results {(results is null ? "(none)" : "{" + string.Join(",", results) + "}")} are not a crash its version records.");
    }

    // A rate a smallint cannot hold is recorded in two parts.
    private static bool Split(AviatorVersion version) => version.Curve.Cap > short.MaxValue;
}
