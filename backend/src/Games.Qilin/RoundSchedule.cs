namespace Games.Qilin;

/// <summary>
/// How long the parts of a round last (owner Q5, 2026-11-06; docs/THIET-KE-QILIN.md §13). Betting is the client's countdown
/// (at most 28 s, QilinGameUIManager.ts:671). After the close the client plays its result — 1.5 s wait, the dice, 2 s, the
/// shaker out, the qilin's walk at 0.25 s a tile, the minislot — and holds the payout frame until the qilin stops
/// (QilinPayoutController.ts:115-126). The settlement comes after the longest of those, and the next round after a rest.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan betting, TimeSpan reveal, TimeSpan rest, TimeSpan jackpotRest)
    {
        Positive(betting, nameof(betting));
        Positive(reveal, nameof(reveal));
        Positive(rest, nameof(rest));
        if (jackpotRest < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(jackpotRest), jackpotRest, "A pop never shortens the rest.");
        }

        Betting = betting;
        Reveal = reveal;
        Rest = rest;
        JackpotRest = jackpotRest;
    }

    /// <summary>
    /// The owner's numbers (Q5): 28 s of betting, the settlement 13.5 s after the close (the longest result the client plays),
    /// 6 s of rest, 3 s more after a pop — about 48 s a round. To tune on the real client.
    /// </summary>
    public static RoundSchedule Default { get; } = new(
        betting: TimeSpan.FromSeconds(28),
        reveal: TimeSpan.FromSeconds(13.5),
        rest: TimeSpan.FromSeconds(6),
        jackpotRest: TimeSpan.FromSeconds(3));

    /// <summary>From the opening (904) to betting's close (907).</summary>
    public TimeSpan Betting { get; }

    /// <summary>From the close (907) to the settlement (908).</summary>
    public TimeSpan Reveal { get; }

    /// <summary>From the settlement to the next round's opening.</summary>
    public TimeSpan Rest { get; }

    /// <summary>How much longer a round that popped the jackpot rests.</summary>
    public TimeSpan JackpotRest { get; }

    /// <summary>The instants of a round opening at <paramref name="opensAt"/>, as if it does not pop.</summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt)
    {
        var closes = opensAt + Betting;
        var settles = closes + Reveal;
        return new RoundTimes(opensAt, closes, settles, settles + Rest);
    }

    /// <summary>When a round that closed at <paramref name="closedAt"/> settles and ends; a pop rests longer.</summary>
    public (DateTimeOffset Settles, DateTimeOffset Ends) AfterClose(DateTimeOffset closedAt, bool jackpot)
    {
        var settles = closedAt + Reveal;
        return (settles, settles + Rest + (jackpot ? JackpotRest : TimeSpan.Zero));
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
/// A round's instants: betting from <see cref="Opens"/> until <see cref="Closes"/>, the result played until
/// <see cref="Settles"/> — when the money moves and the payout is told — and the round over at <see cref="Ends"/>.
/// </summary>
public readonly record struct RoundTimes(DateTimeOffset Opens, DateTimeOffset Closes, DateTimeOffset Settles, DateTimeOffset Ends);
