namespace Games.TaiXiu;

/// <summary>
/// What a round is played under, copied into its row when it opens: a change of configuration applies from the next
/// round, never to one already taking bets (docs/THIET-KE-P5.md §4.3). Values decided by the owner on 2026-10-09: E2
/// (rake), E3 (durations), E4 (minimum stake).
/// </summary>
public sealed record RoundParameters
{
    /// <summary>
    /// The client shakes the dice for 6 s after the result frame before it reveals them (TaiXiuGameView.ts:609-622), and
    /// counts <c>tFP / 1000 − 6</c> seconds after that: the paying phase must outlast the shake.
    /// </summary>
    public static readonly TimeSpan ClientRevealDelay = TimeSpan.FromSeconds(6);

    public RoundParameters(TimeSpan betting, TimeSpan paying, int rakeBasisPoints, long minimumStake)
    {
        // tFB and tFP travel in milliseconds and the client divides them by 1000 without rounding (TaiXiuMessageHandler.ts:
        // 66-69): anything but whole seconds shows a fraction on its countdown.
        if (betting <= TimeSpan.Zero || betting.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(betting), betting, "Betting lasts a positive whole number of seconds.");
        }

        if (paying <= ClientRevealDelay || paying.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(paying), paying, $"Paying lasts a whole number of seconds, longer than the client's {ClientRevealDelay.TotalSeconds:0} s shake.");
        }

        if (rakeBasisPoints is < 0 or > BasisPoints.Whole)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 10,000 basis points of the winnings.");
        }

        if (minimumStake < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumStake), minimumStake, "The minimum stake is at least 1.");
        }

        Betting = betting;
        Paying = paying;
        RakeBasisPoints = rakeBasisPoints;
        MinimumStake = minimumStake;
    }

    /// <summary>How long a round takes bets (the client's <c>tFB</c>).</summary>
    public TimeSpan Betting { get; }

    /// <summary>From the close of betting to the next round (the client's <c>tFP</c>).</summary>
    public TimeSpan Paying { get; }

    /// <summary>The rake, in basis points of each winner's matched stake.</summary>
    public int RakeBasisPoints { get; }

    /// <summary>The smallest bet taken; the client has no minimum of its own (TaiXiuGameView.ts:328-346).</summary>
    public long MinimumStake { get; }
}

/// <summary>Ratios are integers in basis points (CLAUDE.md rule 8).</summary>
public static class BasisPoints
{
    public const int Whole = 10_000;
}
