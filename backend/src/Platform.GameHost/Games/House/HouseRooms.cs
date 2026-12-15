using System.Collections.Frozen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.House;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.House;

/// <summary>
/// A socket path of house rooms only (docs/HOP-DONG-PHONG-NHA.md §4 — the classic Bầu Cua's <c>ws_bc</c>), as the game that
/// serves it declares it: its endpoint under <c>/ws/</c>, the house games it serves — no other, and never a card table or the
/// card tables' lobby — and its server id.
/// </summary>
/// <param name="ServerId">
/// The path's own server id (the lead, 2026-10-16): the <c>sid</c> its games give in a room row or a quick play's <c>ri</c> —
/// "the asking socket's own server id" (§4) — and the <c>id</c> get-bid gives the path. Never 0 (the lobby's path) nor a table
/// server's slot: the page's GamePlayManager looks a sid up among its servers to open a socket there (GamePlayManager.ts:106-122).
/// </param>
internal sealed record HousePath(string Endpoint, IReadOnlySet<long> Games, long ServerId);

/// <summary>
/// The host's house-banked games on zone "Simms" (docs/HOP-DONG-PHONG-NHA.md): every <see cref="IHouseRoomGame"/> and
/// <see cref="HousePath"/> the host registers, checked once at startup (§5) — a host whose games break a rule does not
/// start — and what the sockets route by: a rid's game and its room commands, a lobby request's game. It knows no game.
/// </summary>
internal sealed class HouseRooms
{
    /// <summary>The lobby requests a house game may answer for its gid (§3): the rooms (300), quick play (307), a new table (308).</summary>
    public static readonly FrozenSet<long> LobbyRequests = new[] { TableWire.TableList, TableWire.QuickPlay, TableWire.CreateTable }.ToFrozenSet();

    private readonly FrozenDictionary<long, Registered> _games;

    // One wire's gids of its house games, each with its canonical gid — on a wire's view of the host's games (ForWire) only.
    private readonly FrozenDictionary<long, long>? _wireGames;

    /// <summary>
    /// Refuses, and so stops the host at startup (§5): a gid outside 1 to 4,700 (the rids of its range would not fit int32),
    /// two games of one gid, a gid that is also a card table game's, a lobby request other than 300, 307 and 308 or one
    /// answered twice, a room command declared twice, an <see cref="QueueClass.Ordered"/> room command with a budget whose
    /// handler does not answer what it refuses (the zone requests' rule), a path that serves no game or a game not registered,
    /// a path whose server id is not positive or is another path's.
    /// </summary>
    public HouseRooms(IEnumerable<IHouseRoomGame> games, IEnumerable<HousePath> paths, IEnumerable<ITableGame> tableGames)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(tableGames);

        var cardGames = tableGames.Select(game => (long)game.GameId).ToHashSet();
        var registered = new Dictionary<long, Registered>();
        foreach (var game in games)
        {
            if (game.GameId is < 1 or > HouseRoomId.LastGameId)
            {
                throw new ArgumentException(
                    $"A house game's gid is 1 to {HouseRoomId.LastGameId}, so that every rid of its range fits int32 (docs/HOP-DONG-PHONG-NHA.md §2), not {game.GameId}.",
                    nameof(games));
            }

            if (cardGames.Contains(game.GameId))
            {
                throw new ArgumentException($"Gid {game.GameId} is a house game's and a card table game's: a lobby request of it could not tell which.", nameof(games));
            }

            var lobby = new Dictionary<long, IHouseLobbyHandler>();
            foreach (var request in game.Lobby)
            {
                if (!LobbyRequests.Contains(request.Command))
                {
                    throw new ArgumentException($"House game {game.GameId} answers lobby request {request.Command}: only 300, 307 and 308 are a house game's.", nameof(games));
                }

                if (!lobby.TryAdd(request.Command, request.Handler ?? throw new ArgumentException($"House game {game.GameId}'s lobby request {request.Command} has no handler.", nameof(games))))
                {
                    throw new ArgumentException($"House game {game.GameId} answers lobby request {request.Command} twice.", nameof(games));
                }
            }

            var commands = new Dictionary<long, HouseRoomCommand>();
            foreach (var command in game.Commands)
            {
                if (!commands.TryAdd(command.Command, command))
                {
                    throw new ArgumentException($"House game {game.GameId} declares room command {command.Command} twice.", nameof(games));
                }

                if (command.Queue == QueueClass.Ordered && command.Budget is not null && command.Handler is not IHouseRoomCommandRefusal)
                {
                    // As a zone request (ZoneCommands): over its budget an Ordered command is dropped unless its handler answers it.
                    throw new ArgumentException(
                        $"House game {game.GameId}'s room command {command.Command} is Ordered and has a budget, and its handler does not answer what it refuses: over it, it would be dropped.",
                        nameof(games));
                }
            }

            if (!registered.TryAdd(game.GameId, new Registered(game, lobby.ToFrozenDictionary(), commands.ToFrozenDictionary())))
            {
                throw new ArgumentException($"Two house games have gid {game.GameId}.", nameof(games));
            }
        }

        _games = registered.ToFrozenDictionary();

        var endpoints = new Dictionary<string, HousePath>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (string.IsNullOrEmpty(path.Endpoint) || path.Endpoint.Contains('/', StringComparison.Ordinal))
            {
                throw new ArgumentException($"A house path's endpoint is one segment under /ws/, not '{path.Endpoint}'.", nameof(paths));
            }

            if (path.Games.Count == 0)
            {
                throw new ArgumentException($"House path {path.Endpoint} serves no game.", nameof(paths));
            }

            if (path.ServerId < 1)
            {
                throw new ArgumentException($"House path {path.Endpoint}'s server id is {path.ServerId}: 0 is the lobby's path, and an id is never negative.", nameof(paths));
            }

            foreach (var gameId in path.Games)
            {
                if (!_games.ContainsKey(gameId))
                {
                    throw new ArgumentException($"House path {path.Endpoint} serves gid {gameId}, which is no house game of this host.", nameof(paths));
                }
            }

            if (!endpoints.TryAdd(path.Endpoint, path))
            {
                throw new ArgumentException($"House path {path.Endpoint} is declared twice.", nameof(paths));
            }

            if (endpoints.Values.Count(other => other.ServerId == path.ServerId) > 1)
            {
                throw new ArgumentException($"Two house paths have server id {path.ServerId}.", nameof(paths));
            }
        }

        Paths = [.. endpoints.Values];
    }

    /// <summary>A wire's view (<see cref="ForWire"/>): the games it names, checked once already, and no path of house rooms only.</summary>
    private HouseRooms(FrozenDictionary<long, Registered> games, FrozenDictionary<long, long> wireGames)
    {
        _games = games;
        _wireGames = wireGames;
        Paths = [];
    }

    /// <summary>Whether the host has a house game at all: without one, nothing of the zone "Simms" changes.</summary>
    public bool Any => _games.Count > 0;

    /// <summary>The paths of house rooms only the games declared.</summary>
    public IReadOnlyList<HousePath> Paths { get; }

    /// <summary>The house game of <paramref name="gameId"/>, or null.</summary>
    public IHouseRoomGame? Game(long gameId) => _games.TryGetValue(gameId, out var registered) ? registered.Game : null;

    /// <summary>The house room a lobby LogIn of <paramref name="playerId"/> sends its page back to, with its game, or null (<see cref="IHouseRoomGame.AwayRoom"/>).</summary>
    public (long RoomId, long GameId)? AwayRoom(long playerId)
    {
        foreach (var registered in _games.Values)
        {
            if (registered.Game.AwayRoom(playerId) is { } roomId)
            {
                return (roomId, registered.Game.GameId);
            }
        }

        return null;
    }

    /// <summary>The room command <paramref name="command"/> of the house game of <paramref name="gameId"/>, or null.</summary>
    public HouseRoomCommand? Command(long gameId, long command) =>
        _games.TryGetValue(gameId, out var registered) && registered.Commands.TryGetValue(command, out var declared) ? declared : null;

    /// <summary>What answers lobby request <paramref name="command"/> for <paramref name="gameId"/>, when a house game does.</summary>
    public IHouseLobbyHandler? Lobby(long gameId, long command) =>
        _games.TryGetValue(gameId, out var registered) && registered.Lobby.TryGetValue(command, out var handler) ? handler : null;

    /// <summary>
    /// The handler of lobby request <paramref name="command"/> (300, 307 or 308) on a host with house games: the house game a
    /// request's gid names answers it — on a path of house rooms only, one of <paramref name="games"/> — and
    /// <paramref name="lobby"/>, the lobby's own, every other.
    /// </summary>
    public IZoneCommandHandler LobbyDispatch(long command, IZoneCommandHandler lobby, IReadOnlySet<long>? games = null)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        return LobbyRequests.Contains(command)
            ? new HouseLobbyDispatch(this, command, lobby, games)
            : throw new ArgumentOutOfRangeException(nameof(command), command, "Only 300, 307 and 308 are a house game's.");
    }

    /// <summary>
    /// The host's house games as a wire that names them by gids of its own reaches them (the generation-B clients';
    /// docs/cong/go88/HOP-DONG-XOC-DIA.md §1, §2): only the games <paramref name="gameIds"/> names — the wire's gid each, its
    /// canonical gid the value —, no path of house rooms only, a rid's game and its room commands as the host's own view finds them
    /// (the rooms are of the canonical gid's range), and a lobby request's gid read through the table (<see cref="WireLobbyDispatch"/>).
    /// The host's own view — Sunwin's, whose gids are canonical — is untouched. Refuses, and so stops the host at startup: a wire gid
    /// out of 1 to 32,767 or one the wire's card tables name (<paramref name="cards"/>: a lobby request could not tell which), a
    /// canonical gid of no house game of this host, or named twice.
    /// </summary>
    public HouseRooms ForWire(IReadOnlyDictionary<long, long> gameIds, TableWireTable cards)
    {
        ArgumentNullException.ThrowIfNull(gameIds);
        ArgumentNullException.ThrowIfNull(cards);
        var games = new Dictionary<long, Registered>();
        foreach (var (wireGameId, gameId) in gameIds)
        {
            if (wireGameId is < 1 or > short.MaxValue)
            {
                throw new ArgumentException($"A wire's gid is 1 to {short.MaxValue}, not {wireGameId}.", nameof(gameIds));
            }

            if (cards.CanonicalOf(wireGameId) is { } card)
            {
                throw new ArgumentException($"The wire's gid {wireGameId} names a house game ({gameId}) and a card table game ({card}): a lobby request of it could not tell which.", nameof(gameIds));
            }

            if (!_games.TryGetValue(gameId, out var registered))
            {
                throw new ArgumentException($"The wire's gid {wireGameId} names {gameId}, which is no house game of this host.", nameof(gameIds));
            }

            if (!games.TryAdd(gameId, registered))
            {
                throw new ArgumentException($"The wire names house game {gameId} twice.", nameof(gameIds));
            }
        }

        return new HouseRooms(games.ToFrozenDictionary(), gameIds.ToFrozenDictionary());
    }

    /// <summary>The canonical gid of the house game a wire's view names <paramref name="wireGameId"/>; null for none — and always on the host's own view.</summary>
    public long? GameNamed(long wireGameId) => _wireGames is not null && _wireGames.TryGetValue(wireGameId, out var gameId) ? gameId : null;

    /// <summary>
    /// On a wire's view, the handler of lobby request <paramref name="command"/> (300, 307 or 308): the house game whose wire gid the
    /// request's gid is answers it, <paramref name="lobby"/> — the wire's own — every other.
    /// </summary>
    public IZoneCommandHandler WireLobbyDispatch(long command, IZoneCommandHandler lobby)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        if (_wireGames is null)
        {
            throw new InvalidOperationException("Only a wire's view of the house games reads a lobby request's gid through a table: the host's own reads it as it is (LobbyDispatch).");
        }

        return LobbyRequests.Contains(command)
            ? new HouseWireLobbyDispatch(this, command, lobby)
            : throw new ArgumentOutOfRangeException(nameof(command), command, "Only 300, 307 and 308 are a house game's.");
    }

    private sealed record Registered(
        IHouseRoomGame Game, FrozenDictionary<long, IHouseLobbyHandler> Lobby, FrozenDictionary<long, HouseRoomCommand> Commands);

    /// <summary>
    /// A lobby request answered by the house game of its gid, or by the lobby's own handler. Always an
    /// <see cref="IZoneCommandRefusal"/>: a request of a house game's gid that is not served is the game's to answer or drop;
    /// one of another gid is refused as the lobby's own handler refuses it — or, when that one answers no refusal, dropped,
    /// as before (SocketSession.ZonePluginAsync).
    /// </summary>
    private sealed class HouseLobbyDispatch(HouseRooms rooms, long command, IZoneCommandHandler lobby, IReadOnlySet<long>? games)
        : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            HouseOf(request) is { } house
                ? house.HandleAsync(new HouseLobbyRequest(request, request.ServerId), cancellationToken)
                : lobby.HandleAsync(request, cancellationToken);

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            HouseOf(request) is { } house
                ? house.Refuse(new HouseLobbyRequest(request, request.ServerId), why)
                : (lobby as IZoneCommandRefusal)?.Refuse(request, why);

        private IHouseLobbyHandler? HouseOf(ZoneRequest request) =>
            FrameValues.TryInteger(request.Body["gid"], out var gameId) && (games is null || games.Contains(gameId)) ? rooms.Lobby(gameId, command) : null;
    }

    /// <summary>
    /// A lobby request of a wire whose gids are its own (<see cref="WireLobbyDispatch"/>): answered by the house game its gid names
    /// through the wire's table, or by the wire's own handler — refused, or dropped, as <see cref="HouseLobbyDispatch"/> does.
    /// </summary>
    private sealed class HouseWireLobbyDispatch(HouseRooms rooms, long command, IZoneCommandHandler lobby) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            HouseOf(request) is { } house
                ? house.HandleAsync(new HouseLobbyRequest(request, request.ServerId), cancellationToken)
                : lobby.HandleAsync(request, cancellationToken);

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            HouseOf(request) is { } house
                ? house.Refuse(new HouseLobbyRequest(request, request.ServerId), why)
                : (lobby as IZoneCommandRefusal)?.Refuse(request, why);

        private IHouseLobbyHandler? HouseOf(ZoneRequest request) =>
            FrameValues.TryInteger(request.Body["gid"], out var wireGameId) && rooms.GameNamed(wireGameId) is { } gameId ? rooms.Lobby(gameId, command) : null;
    }
}
