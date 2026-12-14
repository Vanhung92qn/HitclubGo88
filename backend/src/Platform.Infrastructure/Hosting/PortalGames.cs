namespace Platform.Infrastructure.Hosting;

/// <summary>
/// The games only some portals serve — a portal's own versions, canonical id 2000 + the Sunwin gid of their family (docs/cong/README.md
/// §5) — that this portal's hosts serve. ONE table decides it, in the portal layer (<c>WireDialects.GamesOf</c>, by the wire the portal's
/// client speaks): the game host composes exactly these, and the admin shows a page for such a game only when it is here
/// (<c>GET /api/admin/portal-games</c>). The games every portal's hosts serve are not in it. The common way for every generation-B game's
/// admin page (docs/cong/README.md).
/// </summary>
public sealed class PortalGames
{
    public PortalGames(IEnumerable<short> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        Ids = [.. ids.Distinct().Order()];
    }

    /// <summary>No game of a portal's own.</summary>
    public static PortalGames None { get; } = new([]);

    /// <summary>The canonical ids, ascending.</summary>
    public IReadOnlyList<short> Ids { get; }

    /// <summary>Whether this portal's hosts serve the game.</summary>
    public bool Serves(short gameId) => Ids.Contains(gameId);
}
