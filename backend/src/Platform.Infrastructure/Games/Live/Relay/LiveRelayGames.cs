using System.Globalization;

namespace Platform.Infrastructure.Games.Live.Relay;

/// <summary>
/// Which live games a receiving server asks its source for (docs/cong/THIET-KE-LIVE-DOI-B.md §5.2, step L2d; the relay contract v1 only
/// grows: docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.3): its own <see cref="LiveFakeFeed.Games"/>, named in each read. A source that reads the list
/// hands only those games; one that ignores it hands every game it has, and the receiver passes the others over
/// (<see cref="LiveRelayRowFate.NotServed"/>).
/// </summary>
public static class LiveRelayGames
{
    /// <summary>The query parameter of <c>GET /gw/live-relay/v1/changes</c> that names the receiver's games: <c>games=313,320,…</c>.</summary>
    public const string QueryName = "games";

    /// <summary>What a receiver names: its own live games, in order (<see cref="LiveRelayClient"/>).</summary>
    public static string Declared { get; } = string.Join(',', LiveFakeFeed.Games.Order().Select(game => game.ToString(CultureInfo.InvariantCulture)));
}
