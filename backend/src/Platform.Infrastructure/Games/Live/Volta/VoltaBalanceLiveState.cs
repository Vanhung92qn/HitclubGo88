namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The Volta S tile's current match (gid 325, the <c>volta_balance</c> variant), shared between its feed provider and the
/// video broker — the same role as <see cref="VoltaLiveState"/> for gid 313, as its own type so DI keeps the two tiles'
/// current matches apart. Reuses <see cref="VoltaLiveMatchView"/>. One immutable snapshot swapped atomically.
/// </summary>
public sealed class VoltaBalanceLiveState
{
    private volatile VoltaLiveMatchView? _current;

    /// <summary>The current (most recent live) match, or null before the first one is seen.</summary>
    public VoltaLiveMatchView? Current => _current;

    /// <summary>Replace the current match (called by the feed websocket when a live event carries its clip).</summary>
    public void Set(VoltaLiveMatchView match) => _current = match;
}
