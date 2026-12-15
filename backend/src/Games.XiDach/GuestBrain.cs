namespace Games.XiDach;

/// <summary>
/// How a virtual guest plays its hand at a public table (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q28): from its own cards alone — a
/// guest looks at nothing a player could not, and less (CLAUDE.md rule 17) — it draws under 15, draws at 15 one time in two, and stands from
/// 16; it takes 2 to 7 s over each decision; and a hand still open when "chống non" is due draws to 16 and stands. Pure: the random source is
/// the caller's — cryptographic, since the cards a guest draws change those the dealer then draws, and so the round's money (rule 15).
/// </summary>
public static class GuestBrain
{
    /// <summary>Under this a guest draws; at it, one time in two; above it, it stands.</summary>
    public const int Unsure = 15;

    /// <summary>What a guest's hand still open when "chống non" is due draws to (<see cref="XiDachTimings.AutoDrawLead"/> before the draw ends).</summary>
    public const int AutoDrawTarget = AutoDraw.LeastTarget;

    /// <summary>The least a guest takes over a decision.</summary>
    public static readonly TimeSpan LeastPause = TimeSpan.FromSeconds(2);

    /// <summary>The most a guest takes over a decision.</summary>
    public static readonly TimeSpan MostPause = TimeSpan.FromSeconds(7);

    /// <summary>
    /// Whether a guest holding <paramref name="own"/> draws another card: under <see cref="Unsure"/> always, at it one time in two, above it
    /// never — and never when the hand may not draw (a natural, 21, five cards, bust).
    /// </summary>
    public static bool Draws(IReadOnlyList<Card> own, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(random);
        var hand = Hand.Of(own);
        if (!hand.CanDraw || hand.Total > Unsure)
        {
            return false;
        }

        if (hand.Total < Unsure)
        {
            return true;
        }

        var coin = random.NextBelow(2);
        return coin is 0 or 1 ? coin == 0 : throw new InvalidOperationException($"The random source drew {coin}, outside [0, 2).");
    }

    /// <summary>How long a guest takes over its next decision: <see cref="LeastPause"/> to <see cref="MostPause"/>, in tenths of a second.</summary>
    public static TimeSpan Pause(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var tenths = (int)((MostPause - LeastPause).TotalSeconds * 10);
        var pick = random.NextBelow(tenths + 1);
        return pick >= 0 && pick <= tenths
            ? LeastPause + TimeSpan.FromSeconds(pick / 10.0)
            : throw new InvalidOperationException($"The random source drew {pick}, outside [0, {tenths}].");
    }
}
