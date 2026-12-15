using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Slots;

/// <summary>
/// The jackpots of one reading: every one by game, and for the lobby those of the open games this host's wire serves, each row under
/// the gid its client names the game by. A game it does not serve is never listed, open or not: a canonical id with no gid in this
/// client (Kim Cương AnyTwo, 2202, on Sunwin's wire) never reaches it, and on the generation-B wire 2202's rows go out as 202
/// (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1, §4 step 1). With them the lobby's other rows the wire tells (<see cref="ILobbyJackpotRows"/>),
/// and the jackpots it reads by tile and key (<see cref="Keyed"/>; none on Sunwin's wire).
/// </summary>
internal sealed class SlotBoardState
{
    private readonly Dictionary<short, SlotJackpotShown[]> _byGame;

    public SlotBoardState(
        long version, IReadOnlyList<SlotPool> pools, IReadOnlyList<LobbyJackpotShown> others, IReadOnlyList<LobbyKeyedJackpot> keyed, SlotWireTable wires)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(keyed);
        ArgumentNullException.ThrowIfNull(wires);
        Version = version;
        Pools = pools;
        Others = others;
        Keyed = keyed;
        _byGame = pools.GroupBy(pool => pool.GameId).ToDictionary(game => game.Key, game => game.Select(Shown).ToArray());
        Open = [.. pools.Where(pool => pool.Open).SelectMany(pool => wires.Serving(pool.GameId) is { } wire
            ? [new SlotJackpotShown(wire.ClientGameId, pool.Stake, pool.Amount)]
            : Array.Empty<SlotJackpotShown>())];
    }

    public long Version { get; }

    public IReadOnlyList<SlotPool> Pools { get; }

    /// <summary>The lobby's rows (10000): the open games this wire serves, each under its client's gid.</summary>
    public IReadOnlyList<SlotJackpotShown> Open { get; }

    /// <summary>The lobby's rows of other games (10000), after the slots' (<see cref="ILobbyJackpotRows"/>): none on Sunwin's wire.</summary>
    public IReadOnlyList<LobbyJackpotShown> Others { get; }

    /// <summary>The lobby's jackpots read by tile and key (<see cref="ILobbyJackpotRows.ReadKeyedAsync"/>): none on Sunwin's wire.</summary>
    public IReadOnlyList<LobbyKeyedJackpot> Keyed { get; }

    /// <summary>Whether the lobby has a row to be told.</summary>
    public bool AnyForTheLobby => Open.Count > 0 || Others.Count > 0 || Keyed.Count > 0;

    /// <summary>
    /// The lobby's 10000s of this reading, sent together: the rows' (<c>Js</c>) if any, then the keyed jackpots' (<c>JsKt</c>) if any, a
    /// frame of their own (<see cref="SlotFrames.LobbyKeyedJackpots"/>). With nothing keyed, the one frame the lobby was always told.
    /// </summary>
    public System.Text.Json.Nodes.JsonArray[] LobbyFrames()
    {
        var frames = new List<System.Text.Json.Nodes.JsonArray>(2);
        if (Open.Count > 0 || Others.Count > 0)
        {
            frames.Add(SlotFrames.LobbyJackpots(Open, Others));
        }

        if (Keyed.Count > 0)
        {
            frames.Add(SlotFrames.LobbyKeyedJackpots(Keyed));
        }

        return [.. frames];
    }

    public IReadOnlyList<SlotJackpotShown> Of(short gameId) => _byGame.GetValueOrDefault(gameId) ?? [];

    private static SlotJackpotShown Shown(SlotPool pool) => new(pool.GameId, pool.Stake, pool.Amount);
}

/// <summary>
/// The jackpots as this host last read them, and the zones to tell when they change. For display: money reads its pool under
/// its lock. The pool is read on a timer, not told by each spin: after a COMMIT nothing may wait or throw (CLAUDE.md §3.3), and
/// a spin on another host moves the same pools.
/// </summary>
internal sealed class SlotBoard(SlotPoolReader reader, ILobbyJackpotRows lobbyRows, SlotWireTable wires, TimeProvider time)
{
    /// <summary>How old a reading a subscription may be answered from, and how often the pump reads while a zone watches.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    private readonly Lock _lock = new();
    private readonly HashSet<SlotJackpotWatch> _watches = [];
    private SlotBoardState? _state;
    private long _readAt;

    /// <summary>The versions this host's wire serves.</summary>
    public SlotWireTable Wires => wires;

    public bool AnyWatching
    {
        get
        {
            lock (_lock)
            {
                return _watches.Count > 0;
            }
        }
    }

    public void Add(SlotJackpotWatch watch)
    {
        lock (_lock)
        {
            _watches.Add(watch);
        }
    }

    public void Remove(SlotJackpotWatch watch)
    {
        lock (_lock)
        {
            _watches.Remove(watch);
        }
    }

    /// <summary>The newest reading: this one if young enough, else a new one.</summary>
    public async Task<SlotBoardState> CurrentAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_state is { } state && time.GetElapsedTime(_readAt) < Every)
            {
                return state;
            }
        }

        return await ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the jackpots, the lobby's other rows and keyed jackpots after them; if any moved, the zones watching are told to take their turn.
    /// </summary>
    public async Task<SlotBoardState> ReadAsync(CancellationToken cancellationToken)
    {
        var pools = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var others = await lobbyRows.ReadAsync(cancellationToken).ConfigureAwait(false);
        var keyed = await lobbyRows.ReadKeyedAsync(cancellationToken).ConfigureAwait(false);
        SlotJackpotWatch[] toTell = [];
        SlotBoardState state;
        lock (_lock)
        {
            _readAt = time.GetTimestamp();
            if (_state is { } known && known.Pools.SequenceEqual(pools) && known.Others.SequenceEqual(others) && known.Keyed.SequenceEqual(keyed))
            {
                return known;
            }

            state = new SlotBoardState((_state?.Version ?? 0) + 1, pools, others, keyed, wires);
            _state = state;
            toTell = [.. _watches];
        }

        foreach (var watch in toTell)
        {
            watch.Changed(state);
        }

        return state;
    }
}

/// <summary>Reads the jackpots every <see cref="SlotBoard.Every"/> while a zone watches. A read that fails is tried at the next tick; zones keep what they show.</summary>
internal sealed partial class SlotJackpotPump(SlotBoard board, TimeProvider time, ILogger<SlotJackpotPump> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SlotBoard.Every, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                if (!board.AnyWatching)
                {
                    continue;
                }

                try
                {
                    await board.ReadAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    LogReadFailed(logger, ex.Message);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The jackpots could not be read: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, string reason);
}

/// <summary>
/// A minigame zone following the jackpots: the games it subscribed to (1304, only those that moved), or the lobby's icons
/// (10000). Told from the pump's thread, taken on the socket's work loop; what it holds is the newest state, so a zone
/// that missed a turn loses nothing: the next one shows the jackpots as they stand.
/// </summary>
internal sealed class SlotJackpotWatch : IZoneWatch
{
    private readonly SlotBoard _board;
    private readonly IZoneWatches _zones;
    private readonly bool _lobby;
    private readonly HashSet<short> _games = [];
    private readonly Dictionary<short, long[]> _shown = [];
    private SlotBoardState? _latest;
    private long _toldVersion;
    private bool _disposed;

    public SlotJackpotWatch(string plugin, SlotBoard board, IZoneWatches zones, bool lobby)
    {
        Plugin = plugin;
        _board = board;
        _zones = zones;
        _lobby = lobby;
        board.Add(this);
    }

    public string Plugin { get; }

    /// <summary>Work loop: the zone follows this game from now on, and was just answered with this reading of it.</summary>
    public void Follow(short gameId, SlotBoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _games.Add(gameId);
        _shown[gameId] = Amounts(state.Of(gameId));
        Volatile.Write(ref _latest, state);
    }

    /// <summary>Work loop: the lobby's zone was just answered with this reading.</summary>
    public void Told(SlotBoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _toldVersion = state.Version;
        Volatile.Write(ref _latest, state);
    }

    /// <summary>Any thread: the jackpots moved. Queues the zone's turn; one that cannot be queued is made up for by the next.</summary>
    public void Changed(SlotBoardState state)
    {
        Volatile.Write(ref _latest, state);
        _zones.Waiting(this);
    }

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        if (_disposed || Volatile.Read(ref _latest) is not { } state)
        {
            return new ValueTask<Outgoing[]>([]);
        }

        if (_lobby)
        {
            if (state.Version == _toldVersion || !state.AnyForTheLobby)
            {
                return new ValueTask<Outgoing[]>([]);
            }

            _toldVersion = state.Version;
            return new ValueTask<Outgoing[]>(Encode(_zones.PushCodec, state.LobbyFrames()));
        }

        var frames = new List<System.Text.Json.Nodes.JsonArray>();
        foreach (var game in _games)
        {
            var jackpots = state.Of(game);
            var amounts = Amounts(jackpots);
            if (!_shown.TryGetValue(game, out var shown) || !shown.SequenceEqual(amounts))
            {
                _shown[game] = amounts;
                // Each version as its client reads 1304, under its client's gid: a big slot's rows name their gid (docs/HOP-DONG-SLOT-LON.md §8).
                frames.Add(_board.Wires.Serving(game)?.Jackpots(jackpots) ?? SlotFrames.Jackpots(game, jackpots));
            }
        }

        return new ValueTask<Outgoing[]>(frames.Count == 0 ? [] : Encode(_zones.PushCodec, [.. frames]));
    }

    public void Queued()
    {
    }

    public void Dispose()
    {
        _disposed = true;
        _board.Remove(this);
    }

    private static long[] Amounts(IReadOnlyList<SlotJackpotShown> jackpots) => [.. jackpots.Select(jackpot => jackpot.Jackpot)];
}
