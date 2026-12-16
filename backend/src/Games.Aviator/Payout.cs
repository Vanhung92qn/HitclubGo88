namespace Games.Aviator;

/// <summary>What a bet comes back as, in whole coins (docs/THIET-KE-AVIATOR.md §3.3).</summary>
public static class Payout
{
    /// <summary>The most a number on the wire may be: the client is JavaScript (CLAUDE.md rule 13).</summary>
    public const long MostOnTheWire = (1L << 53) - 1;

    /// <summary>
    /// What a stake returns at <paramref name="rate"/>, the stake included: rounded DOWN. The stake sits in the round's escrow
    /// and the house adds the rest, so the part rounded away never leaves <c>house_capital</c>: no coin evaporates. A rate is
    /// at most the family's ceiling (<see cref="RateCurve.Ceiling"/>), as the database holds it: a version's own cap is its curve's.
    /// </summary>
    public static long Won(long stake, int rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stake);
        ArgumentOutOfRangeException.ThrowIfLessThan(rate, RateCurve.Least);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, RateCurve.Ceiling);
        var won = (Int128)stake * rate / RateCurve.Least;
        return won <= MostOnTheWire
            ? (long)won
            : throw new OverflowException($"A stake of {stake} at {rate} returns more than the wire can carry.");
    }

    /// <summary>An automatic cash-out at <paramref name="autoRate"/> wins when the bird reaches it: on the crash point itself too.</summary>
    public static bool AutoWins(int autoRate, int crashRate) => autoRate <= crashRate;

    /// <summary>A hand cash-out wins strictly before the crash; the rate it is paid is then always below the crash point.</summary>
    public static bool HandWins(long flownMs, long crashMs) => flownMs < crashMs;
}
