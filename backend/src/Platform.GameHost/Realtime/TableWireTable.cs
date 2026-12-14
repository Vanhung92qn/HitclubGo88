using System.Collections.Frozen;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Realtime;

/// <summary>A card game a wire serves: the gid its client names it by, and the canonical id the tables, the ledger and the admin know.</summary>
/// <param name="ClientGameId">The client's gid: <c>gid</c> of 300, 307, 308, 311; <c>rs[].gid</c>, <c>ri.gid</c>, <c>lr.gid</c>.</param>
/// <param name="GameId">The canonical id (docs/cong/README.md §5).</param>
internal readonly record struct TableWireGame(int ClientGameId, int GameId);

/// <summary>
/// The card games one wire serves, each under the gid its client names it by, and the kind of that wire's table frames
/// (docs/cong/go88/THIET-KE-BAN-CHOI.md §3.2): registered ONCE with the wire's socket dialect (<see cref="Dialects.SocketDialects"/>).
/// Sunwin's names every game by its own id; the generation-B wire's gid 2 is Sâm 2002. A gid not in the table is a game the wire does
/// not serve — the lobby answers it as a game with no table — and a game not in it is never named to its client.
/// </summary>
internal sealed class TableWireTable
{
    private readonly FrozenDictionary<int, int> _byClient;
    private readonly FrozenDictionary<int, int> _byGame;

    public TableWireTable(TableWireKind kind, IReadOnlyList<TableWireGame> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        var byClient = new Dictionary<int, int>();
        var byGame = new Dictionary<int, int>();
        foreach (var game in games)
        {
            if (game.ClientGameId <= 0 || game.GameId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(games), game, "A gid and a game id are above 0.");
            }

            if (!byClient.TryAdd(game.ClientGameId, game.GameId))
            {
                throw new ArgumentException($"Two games under the client's gid {game.ClientGameId}.", nameof(games));
            }

            if (!byGame.TryAdd(game.GameId, game.ClientGameId))
            {
                throw new ArgumentException($"The game {game.GameId} under two gids.", nameof(games));
            }
        }

        Kind = kind;
        Games = games;
        _byClient = byClient.ToFrozenDictionary();
        _byGame = byGame.ToFrozenDictionary();
    }

    /// <summary>How the wire's table frames are drawn (<see cref="TableWireKind"/>).</summary>
    public TableWireKind Kind { get; }

    /// <summary>Every game, in the order given.</summary>
    public IReadOnlyList<TableWireGame> Games { get; }

    /// <summary>The canonical id of the gid a request names; null for a gid this wire does not serve.</summary>
    public int? CanonicalOf(long clientGameId) =>
        clientGameId is > 0 and <= int.MaxValue && _byClient.TryGetValue((int)clientGameId, out var gameId) ? gameId : null;

    /// <summary>The gid a frame names a canonical id by; null for a game this wire does not serve.</summary>
    public int? ClientOf(long gameId) =>
        gameId is > 0 and <= int.MaxValue && _byGame.TryGetValue((int)gameId, out var clientGameId) ? clientGameId : null;
}
