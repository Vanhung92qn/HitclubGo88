namespace Platform.GameHost.CardBots;

/// <summary>
/// When a bot that owns a table whose owner starts (Tiến Lên, Sâm, Phỏm) begins the round (docs/THIET-KE-BOT-GAME-BAI.md §4.7;
/// the owner 2026-10-29, "chờ 4–9 s"): once every other seat is ready — at once at a full table; else not before
/// <see cref="Least"/> to <see cref="Most"/> after the first "ready" it saw, as an owner who waits for one more player does.
/// Never later than the table's own patience with an owner that does not start (15 s, <c>TablePolicy.OwnerIdle</c>) allows.
/// </summary>
/// <param name="nextBelow">The bot's random source: a whole number from 0 up to, not including, the one given.</param>
internal sealed class CardBotOwnerPatience(Func<int, int> nextBelow)
{
    /// <summary>The least an owner waits, from the first "ready" it saw, before it starts a table that is not full.</summary>
    public static readonly TimeSpan Least = TimeSpan.FromSeconds(4);

    /// <inheritdoc cref="Least"/>
    public static readonly TimeSpan Most = TimeSpan.FromSeconds(9);

    private DateTimeOffset? _readySince;
    private TimeSpan _waits;

    /// <summary>Whether the owner starts now.</summary>
    /// <param name="anyReady">Another seat is ready.</param>
    /// <param name="allReady">Every other seat is ready, and there is one at least.</param>
    /// <param name="full">The table has no place left — or its size is not known.</param>
    public bool Starts(DateTimeOffset now, bool anyReady, bool allReady, bool full)
    {
        if (!anyReady)
        {
            _readySince = null;
            return false;
        }

        if (_readySince is not { } since)
        {
            _readySince = since = now;
            _waits = Least + TimeSpan.FromMilliseconds(nextBelow((int)(Most - Least).TotalMilliseconds + 1));
        }

        return allReady && (full || now >= since + _waits);
    }
}
