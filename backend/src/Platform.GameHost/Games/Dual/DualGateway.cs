using System.Collections.Frozen;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Protocol.Dual;

namespace Platform.GameHost.Games.Dual;

/// <summary>
/// The Dual socket's gateway (docs/HOP-DONG-DUAL.md): the requests of every <see cref="IDualGame"/> on zone "ShakeDisk",
/// checked once at startup, each behind the gid guard. The transport, the logins, the kicks, the budgets and the drain are
/// the realtime stack's, as for every zone (SocketSession); the gateway adds what two games on one socket need — a plugin is
/// one game's, a request reaches that game alone, and a game watches its own plugins only. It knows no game.
/// </summary>
internal sealed partial class DualGateway
{
    public const string Zone = DualWire.Zone;

    /// <summary>One line per window for the requests dropped for naming another game; a client never sends a gid.</summary>
    public static readonly TimeSpan MisroutedLogWindow = TimeSpan.FromSeconds(10);

    private readonly LogThrottle _misrouted;
    private readonly ILogger<DualGateway> _logger;

    /// <summary>Refuses, and so stops the host at startup: two games of one gid, a plugin of two games, a request on a plugin its game does not declare.</summary>
    public DualGateway(IEnumerable<IDualGame> games, TimeProvider time, ILogger<DualGateway> logger)
    {
        ArgumentNullException.ThrowIfNull(games);
        _logger = logger;
        _misrouted = new LogThrottle(time, MisroutedLogWindow);

        var declared = new List<ZoneCommand>();
        var gameIds = new HashSet<long>();
        var owners = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var game in games)
        {
            if (game.GameId <= 0)
            {
                throw new ArgumentException($"A Dual game's id is positive, not {game.GameId}.", nameof(games));
            }

            if (!gameIds.Add(game.GameId))
            {
                throw new ArgumentException($"Two Dual games have gid {game.GameId}.", nameof(games));
            }

            if (game.Plugins.Count == 0)
            {
                throw new ArgumentException($"Dual game {game.GameId} declares no plugin.", nameof(games));
            }

            foreach (var plugin in game.Plugins)
            {
                if (string.IsNullOrEmpty(plugin))
                {
                    throw new ArgumentException($"Dual game {game.GameId} declares an empty plugin.", nameof(games));
                }

                if (!owners.TryAdd(plugin, game.GameId))
                {
                    throw new ArgumentException($"Plugin {plugin} is declared by Dual game {owners[plugin]} and by Dual game {game.GameId}.", nameof(games));
                }
            }

            var scope = new GameScope(this, game.GameId, game.Plugins.ToFrozenSet(StringComparer.Ordinal));
            foreach (var command in game.Commands)
            {
                if (!scope.Plugins.Contains(command.Plugin))
                {
                    throw new ArgumentException(
                        $"Dual game {game.GameId} declares cmd {command.Command} on plugin {command.Plugin}, which it does not declare.", nameof(games));
                }

                declared.Add(new ZoneCommand(
                    Zone,
                    command.Plugin,
                    command.Command,
                    command.Queue,
                    command.Budget,
                    command.RequiresLogin,
                    command.Handler is IZoneCommandRefusal ? new GuardedRefusal(scope, command.Handler) : new Guarded(scope, command.Handler),
                    // A bet (part B2, gate G1): the game is the scope's, its refusal the Dual error frame every game of the socket shows.
                    command.Stakes ? new ZoneStake(_ => (int)scope.GameId, (game, words) => DualFrames.Error(game, words)) : null,
                    // A line of chat (part B3, gate C5): the scope's game; its refusal the same Dual error frame — every Dual game's own
                    // error is this frame (RongHoFrames.Error…), the one its bets and its chat's other refusals are told in.
                    command.Chats ? new ZoneChat(_ => (int)scope.GameId, (game, words) => DualFrames.Error(game, words)) : null));
            }
        }

        Declared = declared;
    }

    /// <summary>The games' requests on zone "ShakeDisk", for <see cref="ZoneCommands.ForHost"/>.</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; }

    /// <summary>
    /// A request that names a gid must name its plugin's game (docs/HOP-DONG-DUAL.md §2.4). The client never sends one —
    /// the plugin names the game — so one without it goes through; one naming another, or naming none readable, is dropped
    /// before its game sees it.
    /// </summary>
    private bool NamesAnotherGame(long gameId, ZoneRequest request)
    {
        if (!request.Body.TryGetPropertyValue("gid", out var named))
        {
            return false;
        }

        if (FrameValues.TryInteger(named, out var gid) && gid == gameId)
        {
            return false;
        }

        if (_misrouted.TryWrite(out var heldBack))
        {
            Misrouted(_logger, gameId, named?.ToJsonString() ?? "null", heldBack);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A Dual request to game {GameId}'s plugin named gid {Named}: dropped; {HeldBack} more dropped for it since the last line")]
    private static partial void Misrouted(ILogger logger, long gameId, string named, long heldBack);

    /// <summary>One game as the gateway guards it: its gid, its plugins, the zone's watches as it may touch them.</summary>
    private sealed class GameScope(DualGateway gateway, long gameId, FrozenSet<string> plugins)
    {
        // One view per zone: a game keys what it keeps of a socket by the watches it is handed (TaiXiuNarrator._sockets) —
        // a new view per request would be a new socket each time.
        private readonly ConditionalWeakTable<IZoneWatches, GameWatches> _views = new();

        public long GameId => gameId;

        public FrozenSet<string> Plugins => plugins;

        public bool NamesAnotherGame(ZoneRequest request) => gateway.NamesAnotherGame(gameId, request);

        public ZoneRequest Scoped(ZoneRequest request) =>
            request.Watches is { } zone ? request with { Watches = _views.GetValue(zone, z => new GameWatches(this, z)) } : request;
    }

    private class Guarded(GameScope scope, IZoneCommandHandler handler) : IZoneCommandHandler
    {
        protected GameScope Scope => scope;

        protected IZoneCommandHandler Handler => handler;

        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            scope.NamesAnotherGame(request) ? Task.FromResult<Closing?>(null) : handler.HandleAsync(scope.Scoped(request), cancellationToken);
    }

    /// <summary>A guarded handler that answers what it refuses: the session's type test still sees it as one.</summary>
    private sealed class GuardedRefusal(GameScope scope, IZoneCommandHandler handler) : Guarded(scope, handler), IZoneCommandRefusal
    {
        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            Scope.NamesAnotherGame(request) ? null : ((IZoneCommandRefusal)Handler).Refuse(Scope.Scoped(request), why);
    }

    /// <summary>
    /// The zone's watches as one game sees them: any of its own plugins — a room's request may leave the game's other
    /// rooms (server-58, request A) — and never another game's: touching one is a bug, thrown.
    /// </summary>
    private sealed class GameWatches(GameScope scope, IZoneWatches zone) : IZoneWatches
    {
        public WebSocketMessageType PushCodec => zone.PushCodec;

        public void Watch(IZoneWatch watch)
        {
            ArgumentNullException.ThrowIfNull(watch);
            Own(watch.Plugin);
            zone.Watch(watch);
        }

        public void Unwatch(string plugin)
        {
            Own(plugin);
            zone.Unwatch(plugin);
        }

        public bool IsWatching(string plugin)
        {
            Own(plugin);
            return zone.IsWatching(plugin);
        }

        public IZoneWatch? Watching(string plugin)
        {
            Own(plugin);
            return zone.Watching(plugin);
        }

        public bool Waiting(IZoneWatch watch)
        {
            ArgumentNullException.ThrowIfNull(watch);
            Own(watch.Plugin);
            return zone.Waiting(watch);
        }

        private void Own(string plugin)
        {
            if (!scope.Plugins.Contains(plugin))
            {
                throw new InvalidOperationException($"Dual game {scope.GameId} touched the watch of plugin {plugin}, which is not its own.");
            }
        }
    }
}
