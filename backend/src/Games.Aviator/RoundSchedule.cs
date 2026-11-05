namespace Games.Aviator;

/// <summary>
/// How long the fixed parts of a round last (docs/THIET-KE-AVIATOR.md §3.4, the owner's Q2), copied into the round's row when
/// it opens. The flight between take-off and the crash is the crash point's own. The client counts these by itself: it takes
/// <see cref="Betting"/> and <see cref="Rest"/> from the table (<c>tfb</c>, <c>tFS</c>; AviatorController.ts:198-199) and its
/// take-off animation is a fixed 3 s (AviatorController.ts:91).
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan betting, TimeSpan takeOff, TimeSpan crashToEnd, TimeSpan rest)
    {
        Positive(betting, nameof(betting));
        Positive(takeOff, nameof(takeOff));
        Positive(crashToEnd, nameof(crashToEnd));
        Positive(rest, nameof(rest));
        Betting = betting;
        TakeOff = takeOff;
        CrashToEnd = crashToEnd;
        Rest = rest;
    }

    /// <summary>The client's own numbers (AviatorController.ts:87-91), and one second to watch the bird die before the end.</summary>
    public static RoundSchedule Default { get; } = new(
        betting: TimeSpan.FromSeconds(8),
        takeOff: TimeSpan.FromSeconds(3),
        crashToEnd: TimeSpan.FromSeconds(1),
        rest: TimeSpan.FromSeconds(3));

    /// <summary>
    /// How much longer a round that popped the jackpot rests after its end: the client counts its rest and its jackpot's time then
    /// (<c>tFS</c> + <c>tfjp</c>, AviatorGamePlay.ts:165), and a round opened before that cuts the jackpot short (AviatorJackpotObject.ts:173-177).
    /// The client's own number (AviatorController.ts:95), sent as <c>tfjp</c>.
    /// </summary>
    public static readonly TimeSpan JackpotRest = TimeSpan.FromSeconds(7);

    /// <summary>From the round's opening to betting's close.</summary>
    public TimeSpan Betting { get; }

    /// <summary>From betting's close to the flight.</summary>
    public TimeSpan TakeOff { get; }

    /// <summary>From the crash to the end of the round (frame 907).</summary>
    public TimeSpan CrashToEnd { get; }

    /// <summary>From the end of the round to the next one's opening: the client's count before it bets again.</summary>
    public TimeSpan Rest { get; }

    private static void Positive(TimeSpan value, string name)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(name, value, "A part of a round lasts some time.");
        }
    }
}
