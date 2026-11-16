namespace Platform.GameHost.Games.Live.Chat;

/// <summary>
/// Shared chatter helpers for the live games' bots (the owner, 2026-11-16: "chém gió" together, not each alone). The lines themselves are
/// each lane's (its game's slang); this only decides WHETHER a bot replies to another and after how long, and picks one line — so the three
/// games feel of a piece. Not money: a plain <see cref="Random"/> the lane passes (CLAUDE.md rule 15 is for money RNG, not banter).
/// </summary>
public static class LiveBanter
{
    /// <summary>
    /// Whether to reply now — <paramref name="replyPercent"/> in 100 — and, if so, after a random delay in [<paramref name="min"/>,
    /// <paramref name="max"/>]: null for no reply. A reply that lands later feels like someone typing, not an echo.
    /// </summary>
    public static TimeSpan? ReplyAfter(Random rng, int replyPercent, TimeSpan min, TimeSpan max)
    {
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(min, max);
        if (replyPercent <= 0 || rng.Next(100) >= replyPercent)
        {
            return null;
        }

        var span = max - min;
        return min + (span <= TimeSpan.Zero ? TimeSpan.Zero : rng.NextDouble() * span);
    }

    /// <summary>One of <paramref name="options"/>, chosen evenly; the empty list throws.</summary>
    public static T Pick<T>(Random rng, IReadOnlyList<T> options)
    {
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfZero(options.Count);
        return options[rng.Next(options.Count)];
    }
}
