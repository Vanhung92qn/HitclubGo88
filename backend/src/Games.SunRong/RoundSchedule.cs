namespace Games.SunRong;

/// <summary>
/// How long the parts of a round last (owner Q2, 2026-11-05; docs/THIET-KE-SUN-RONG.md §3.5). Betting and the rest after the
/// result are the server's choice; the spin is the client's own: it turns the wheel <see cref="SpinDelay"/> after the frame
/// that starts it, for <see cref="StopStyles.SpinOf"/> of the round's style, and the result frame must not reach it before the
/// wheel rests. So the round's settlement and end are planned for the slowest spin when it opens, then fixed once, at its close,
/// from the instant it closed, its style and whether it pops the jackpot.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan betting, TimeSpan result)
    {
        Positive(betting, nameof(betting));
        Positive(result, nameof(result));
        Betting = betting;
        Result = result;
    }

    /// <summary>
    /// The owner's numbers (Q2): 25 s of betting — the client's rules picture shows its countdown at 22, so the original bet for
    /// at least that long —, then the spin, then 7 s to show the result: about a minute a round.
    /// </summary>
    public static RoundSchedule Default { get; } = new(betting: TimeSpan.FromSeconds(25), result: TimeSpan.FromSeconds(7));

    /// <summary>The client starts its wheel a second after the frame that starts the spin (SDBViewController.ts:493-495).</summary>
    public static readonly TimeSpan SpinDelay = TimeSpan.FromSeconds(1);

    /// <summary>After the wheel rests, before the result: the frame's way to the client and the narrator's read.</summary>
    public static readonly TimeSpan SettleMargin = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// How much longer a round that popped the jackpot rests: the client shows its jackpot words for 16.7 s
    /// (SDBViewController.ts:1047-1060), and the next round's start puts the dragons back to betting (SDBAnimHandler.ts:66-73).
    /// </summary>
    public static readonly TimeSpan JackpotRest = TimeSpan.FromSeconds(10);

    /// <summary>The longest a round can take from its close to its settlement: the slowest style.</summary>
    public static TimeSpan LongestSpin { get; } = SpinDelay + StopStyles.StraightSpin + SettleMargin;

    /// <summary>From the round's opening to betting's close: the client counts it down (<c>timeBetCountdown</c>).</summary>
    public TimeSpan Betting { get; }

    /// <summary>From the settlement (the result frame) to the next round's opening.</summary>
    public TimeSpan Result { get; }

    /// <summary>The instants of a round that opens at <paramref name="opensAt"/>, its close not yet known: the slowest spin.</summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt)
    {
        var closes = opensAt + Betting;
        var settles = closes + LongestSpin;
        return new RoundTimes(opensAt, closes, settles, settles + Result);
    }

    /// <summary>
    /// When a round that closed at <paramref name="closedAt"/> settles and ends: its wheel rests <see cref="SpinDelay"/> plus its
    /// style's spin after the close, the result follows <see cref="SettleMargin"/> later, and a pop rests longer.
    /// </summary>
    public (DateTimeOffset Settles, DateTimeOffset Ends) AfterClose(DateTimeOffset closedAt, int stopStyle, bool jackpot)
    {
        var settles = closedAt + SpinDelay + StopStyles.SpinOf(stopStyle) + SettleMargin;
        return (settles, settles + Result + (jackpot ? JackpotRest : TimeSpan.Zero));
    }

    private static void Positive(TimeSpan value, string name)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(name, value, "A part of a round lasts some time.");
        }
    }
}

/// <summary>
/// A round's instants: betting from <see cref="Opens"/> until <see cref="Closes"/>, the wheel turning until
/// <see cref="Settles"/> — when the money moves and the result is told — and the round over at <see cref="Ends"/>.
/// </summary>
public readonly record struct RoundTimes(DateTimeOffset Opens, DateTimeOffset Closes, DateTimeOffset Settles, DateTimeOffset Ends);
