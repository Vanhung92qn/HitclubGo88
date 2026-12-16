using System.Globalization;

namespace Platform.Infrastructure.Games.Live.Relay;

/// <summary>
/// Which live games a receiving server is handed (docs/cong/THIET-KE-LIVE-DOI-B.md §5.2, step L2d; the relay contract v1 only grows:
/// docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.3). An older receiver applies every row it is handed, and one its database refuses makes it read
/// the same changes again, forever: a game its CHECKs do not admit would stop ALL its live games (this receiver passes such rows over,
/// <see cref="LiveRelayRowFate.NotServed"/>). So:
/// <list type="bullet">
/// <item>A receiver that names no games — every receiver written before this step, a server that runs a copy of its own among them — is
/// handed <see cref="Undeclared"/>: the thirteen games every such database admits (V450), frozen. A live game added later is NOT added
/// there: an old receiver never learns of it.</item>
/// <item>A receiver that names its games (<see cref="QueryName"/>, its own <see cref="LiveFakeFeed.Games"/>, which its CHECKs admit:
/// LiveGameListTests) is handed those of them this source has. A gid the source does not know is dropped, without an error: a newer
/// receiver may name a game an older source has not got.</item>
/// <item>The video tickets also carry Sunwin's 316, which every database's ticket CHECK admits besides the live games (V351, V450).</item>
/// </list>
/// </summary>
public static class LiveRelayGames
{
    /// <summary>The query parameter of <c>GET /gw/live-relay/v1/changes</c> that names the receiver's games: <c>games=305,306,…</c>.</summary>
    public const string QueryName = "games";

    /// <summary>The video ticket of Sunwin's 316: admitted by every database's ticket CHECK, though no live game (V351, V450).</summary>
    public const int SunwinVideoTicketGame = 316;

    /// <summary>The most gids a receiver may name: more is no list of live games, and is refused like a malformed one.</summary>
    public const int MostNamed = 64;

    /// <summary>
    /// The games a receiver that names none is handed: the thirteen live games of V450, which every database since admits. FROZEN — a live
    /// game added after them is never added here (pinned by LiveRelayGamesTests).
    /// </summary>
    public static readonly IReadOnlySet<int> Undeclared = new HashSet<int> { 305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435 };

    /// <summary>What a receiver names: its own live games, in order (<see cref="LiveRelayClient"/>).</summary>
    public static string Declared { get; } = string.Join(',', LiveFakeFeed.Games.Order().Select(game => game.ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// The games of a receiver's <paramref name="value"/> this source has: a comma-separated list of gids, each digits only. False for
    /// anything else — an empty value, an empty item, a sign, a space, a number past a <c>smallint</c>, more than <see cref="MostNamed"/>
    /// items: the endpoint answers 400, as for a cursor that is no cursor.
    /// </summary>
    public static bool TryRead(string? value, out IReadOnlySet<int> games)
    {
        games = new HashSet<int>();
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var items = value.Split(',');
        if (items.Length > MostNamed)
        {
            return false;
        }

        var named = new HashSet<int>();
        foreach (var item in items)
        {
            if (item.Length is 0 or > 5
                || !int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var game)
                || game > short.MaxValue)
            {
                return false;
            }

            named.Add(game);
        }

        named.IntersectWith(LiveFakeFeed.Games);
        games = named;
        return true;
    }

    /// <summary>The games whose video tickets go with <paramref name="games"/>: those, and Sunwin's 316.</summary>
    public static int[] TicketGames(IReadOnlySet<int> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return [.. games.Append(SunwinVideoTicketGame).Distinct().Order()];
    }
}
