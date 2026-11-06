using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// One desk as this host runs it (docs/THIET-KE-BAN-CA.md §5): its fish world — a pure function of the desk's seed, so any host
/// running the desk tells the same fish — the sockets of its seats on this host, and what the database says of the rest. Every
/// second it reads the desk's open sessions and its recent catches (any host's): a seat that came tells the others 2003, a
/// seat that went 2008. Every tick it tells each socket the world since it was last told (<see cref="BanCaNarration"/>). It holds
/// nothing true: the sessions and the catches are the database's.
/// </summary>
internal sealed class BanCaDesk(BanCaDeskRow row, RoomRules rules, BanCaServices services)
{
    /// <summary>A seat's hold renewed this often while its socket is here (it lapses <see cref="BanCaOptions.SeatHold"/> after).</summary>
    public static readonly TimeSpan HoldRenewal = TimeSpan.FromSeconds(20);

    /// <summary>The database read again this often: the seats and the catches of the other hosts.</summary>
    public static readonly TimeSpan Refresh = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly FishSchedule _world = new(row.Seed, WorldPlans.Core);
    private readonly long _worldStart = row.WorldStartedAt.ToUnixTimeMilliseconds();
    private readonly Dictionary<long, Watch> _watches = [];
    private readonly HashSet<long> _killed = [];
    private readonly ConcurrentQueue<long> _released = new();
    private Dictionary<short, BanCaSeatRow> _seats = [];
    private long _refreshedAt;
    private long _emptySince = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
    private bool _retired;

    public long DeskId => row.Id;

    public bool IsRetired
    {
        get
        {
            lock (_lock)
            {
                return _retired;
            }
        }
    }

    public RoomRules Rules => rules;

    /// <summary>The world's millisecond at a moment of the host's clock.</summary>
    public long WorldAt(long hostMs) => hostMs - _worldStart;

    /// <summary>
    /// A seat's socket sits down (3001): the desk reads its seats and catches, tells the socket 2001 then 2002, and the others 2003
    /// if the seat is new to them. False when the desk was retired meanwhile: the caller opens it again. A session closed since its
    /// ticket admitted the socket is told 2008: its client goes back to the lobby.
    /// </summary>
    public async Task<bool> AttachAsync(BanCaDeskSocket socket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(socket);
        var hostNow = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        var (seats, kills) = await ReadAsync(WorldAt(hostNow), background: false, cancellationToken).ConfigureAwait(false);
        BanCaDeskSocket? replaced = null;
        lock (_lock)
        {
            if (_retired)
            {
                return false;
            }

            Apply(seats, kills, hostNow);
            if (!_seats.TryGetValue(socket.Seat, out var mine) || mine.SessionId != socket.SessionId)
            {
                socket.Send(BanCaFrames.Exit(socket.Seat));
                return true;
            }

            if (_watches.TryGetValue(socket.SessionId, out var old) && !ReferenceEquals(old.Socket, socket))
            {
                replaced = old.Socket;
            }

            var watch = new Watch(socket) { ToldUntil = WorldAt(hostNow), HeldAt = hostNow };
            _watches[socket.SessionId] = watch;
            socket.Send(
                BanCaFrames.GameLogin(socket.Seat, row.Id, (int)row.Room, rules.Bets, BanCaFrames.NoDragonJackpots),
                Board(hostNow, socket.SessionId));
        }

        // Another socket of the same session (the client reconnected before the old one was seen to drop): the newest wins.
        replaced?.Close(Closing.Replaced);
        await services.Database.BoundedAsync(ct => services.Store.HoldAsync(socket.SessionId, services.Options.SeatHold, ct), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>The socket is gone: the seat stays, held <see cref="BanCaOptions.SeatHold"/> from now (written by the next tick).</summary>
    public void Detach(BanCaDeskSocket socket)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(socket.SessionId, out var watch) && ReferenceEquals(watch.Socket, socket))
            {
                _watches.Remove(socket.SessionId);
                _released.Enqueue(socket.SessionId);
                if (_watches.Count == 0)
                {
                    _emptySince = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
                }
            }
        }
    }

    /// <summary>2008 from the player: the session closes — its escrow back to the main account — and every seat hears 2008, the leaver too.</summary>
    public async Task ExitAsync(BanCaDeskSocket socket, CancellationToken cancellationToken)
    {
        await services.Database.BoundedAsync(ct => services.Store.CloseAsync(socket.SessionId, ct), cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            if (_seats.TryGetValue(socket.Seat, out var seat) && seat.SessionId == socket.SessionId)
            {
                _seats.Remove(socket.Seat);
                Tell(BanCaFrames.Exit(socket.Seat));
            }
            else
            {
                socket.Send(BanCaFrames.Exit(socket.Seat));
            }

            _watches.Remove(socket.SessionId);
        }
    }

    /// <summary>2052: the app hidden — the client drops the world's frames, none are sent until it shows again.</summary>
    public void Hide(BanCaDeskSocket socket)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(socket.SessionId, out var watch) && ReferenceEquals(watch.Socket, socket))
            {
                watch.Hidden = true;
            }
        }
    }

    /// <summary>2038 after a 2052: a full 2002 — the one frame that puts the fish back where they are (docs §5.2).</summary>
    public void Show(BanCaDeskSocket socket)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(socket.SessionId, out var watch) && ReferenceEquals(watch.Socket, socket) && watch.Hidden)
            {
                var hostNow = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
                watch.Hidden = false;
                watch.ToldUntil = WorldAt(hostNow);
                socket.Send(Board(hostNow, socket.SessionId));
            }
        }
    }

    /// <summary>
    /// One turn of the desk: the database read again when due, then each socket told the world since its last turn; the holds
    /// of the seats here renewed when due, and of the seats whose socket left.
    /// </summary>
    public async Task TickAsync(long hostNow, CancellationToken cancellationToken)
    {
        var worldNow = WorldAt(hostNow);
        if (hostNow - _refreshedAt >= Refresh.TotalMilliseconds)
        {
            var (seats, kills) = await ReadAsync(worldNow, background: true, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                Apply(seats, kills, hostNow);
            }
        }

        var holds = new List<long>();
        lock (_lock)
        {
            foreach (var watch in _watches.Values)
            {
                if (!watch.Hidden)
                {
                    var frames = BanCaNarration.Between(_world, _worldStart, watch.ToldUntil, worldNow, _killed);
                    if (frames.Count > 0)
                    {
                        watch.Socket.Send([.. frames]);
                    }

                    watch.ToldUntil = worldNow;
                }

                if (hostNow - watch.HeldAt >= HoldRenewal.TotalMilliseconds)
                {
                    watch.HeldAt = hostNow;
                    holds.Add(watch.Socket.SessionId);
                }
            }
        }

        while (_released.TryDequeue(out var sessionId))
        {
            holds.Add(sessionId);
        }

        foreach (var sessionId in holds)
        {
            await services.Database.BackgroundAsync(ct => services.Store.HoldAsync(sessionId, services.Options.SeatHold, ct), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Retired when no socket sat here for <paramref name="idleFor"/>: its world stops being told; a new socket opens it again.</summary>
    public bool TryRetire(long hostNow, TimeSpan idleFor)
    {
        lock (_lock)
        {
            if (_watches.Count == 0 && _released.IsEmpty && hostNow - _emptySince >= idleFor.TotalMilliseconds)
            {
                _retired = true;
            }

            return _retired;
        }
    }

    /// <summary>The seats and recent catches: on the gate's background lane for a tick, as a socket's own work for a sitting down.</summary>
    private async Task<(IReadOnlyList<BanCaSeatRow> Seats, IReadOnlyList<long> Kills)> ReadAsync(long worldNow, bool background, CancellationToken cancellationToken)
    {
        var from = BanCaNarration.RecentFishFrom(_world, worldNow);
        Func<CancellationToken, Task<IReadOnlyList<BanCaSeatRow>>> seats = ct => services.Store.ReadSeatsAsync(row.Id, ct);
        Func<CancellationToken, Task<IReadOnlyList<long>>> kills = ct => services.Store.ReadKillsAsync(row.Id, from, ct);
        return background
            ? (await services.Database.BackgroundAsync(seats, cancellationToken).ConfigureAwait(false),
               await services.Database.BackgroundAsync(kills, cancellationToken).ConfigureAwait(false))
            : (await services.Database.BoundedAsync(seats, cancellationToken).ConfigureAwait(false),
               await services.Database.BoundedAsync(kills, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// What the database says now, under the lock: the catches added (those of old phases forgotten), a seat that went told
    /// 2008 — its own socket too, which then leaves — and a seat that came told 2003 to the others.
    /// </summary>
    private void Apply(IReadOnlyList<BanCaSeatRow> seats, IReadOnlyList<long> kills, long hostNow)
    {
        _refreshedAt = hostNow;
        var from = BanCaNarration.RecentFishFrom(_world, WorldAt(hostNow));
        _killed.RemoveWhere(fishId => fishId < from);
        _killed.UnionWith(kills);

        var fresh = seats.ToDictionary(seat => seat.Seat);
        foreach (var (seat, was) in _seats)
        {
            if (!fresh.TryGetValue(seat, out var now) || now.SessionId != was.SessionId)
            {
                Tell(BanCaFrames.Exit(seat));
                _watches.Remove(was.SessionId);
            }
        }

        foreach (var (seat, now) in fresh)
        {
            if (!_seats.TryGetValue(seat, out var was) || was.SessionId != now.SessionId)
            {
                var shown = BanCaFrames.PlayerEnter(Shown(now, selfSessionId: 0));
                foreach (var watch in _watches.Values.Where(watch => watch.Socket.SessionId != now.SessionId))
                {
                    watch.Socket.Send(shown);
                }
            }
        }

        _seats = fresh;
    }

    private JsonObject Board(long hostNow, long selfSessionId) =>
        BanCaFrames.Board(
            hostNow,
            BanCaNarration.Room(_world, _worldStart, WorldAt(hostNow), _killed),
            [.. _seats.Values.Select(seat => Shown(seat, selfSessionId))]);

    private BanCaSeatShown Shown(BanCaSeatRow seat, long selfSessionId) =>
        new(seat.Seat, seat.PlayerId, seat.DisplayName, Cc30Rest.AvatarOf(seat.PlayerId), seat.Holds, seat.SessionId == selfSessionId ? 0 : rules.LeastBet);

    /// <summary>One frame to every socket of the desk here.</summary>
    private void Tell(JsonObject frame)
    {
        foreach (var watch in _watches.Values)
        {
            watch.Socket.Send(frame);
        }
    }

    /// <summary>A seat's socket on this host and what it was told.</summary>
    private sealed class Watch(BanCaDeskSocket socket)
    {
        public BanCaDeskSocket Socket { get; } = socket;

        /// <summary>The world's millisecond the socket was told up to.</summary>
        public long ToldUntil { get; set; }

        public bool Hidden { get; set; }

        /// <summary>When its seat's hold was last renewed (the host's clock).</summary>
        public long HeldAt { get; set; }
    }
}

/// <summary>
/// The desks this host runs: one opened when a socket of its first seat sits down here, told every <see cref="TickMs"/>, retired
/// once nobody sat here for <see cref="IdleFor"/>. One loop for them all, as the host's other narrators; a desk whose turn
/// fails is told again at the next.
/// </summary>
internal sealed partial class BanCaDesks(BanCaServices services, TimeProvider time, ILoggerFactory loggers) : BackgroundService
{
    public const int TickMs = 100;

    public static readonly TimeSpan IdleFor = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<long, BanCaDesk> _desks = new();
    private readonly ILogger _logger = loggers.CreateLogger<BanCaDesks>();

    public int Count => _desks.Count;

    /// <summary>The desk of a session, open on this host: read from the database the first time (its world needs only its row).</summary>
    public async Task<BanCaDesk> OpenAsync(long deskId, CancellationToken cancellationToken)
    {
        if (_desks.TryGetValue(deskId, out var open) && !open.IsRetired)
        {
            return open;
        }

        var row = await services.Database.BoundedAsync(ct => services.Store.ReadDeskAsync(deskId, ct), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No desk {deskId}.");
        var rooms = await services.Database.BoundedAsync(services.Store.ReadRoomsAsync, cancellationToken).ConfigureAwait(false);
        var desk = new BanCaDesk(row, Rooms.Of(rooms, row.Room), services);
        return _desks.AddOrUpdate(deskId, desk, (_, found) => found.IsRetired ? desk : found);
    }

    /// <summary>A retired desk is forgotten: the next opening reads it again.</summary>
    public void Forget(BanCaDesk desk) => _desks.TryRemove(new KeyValuePair<long, BanCaDesk>(desk.DeskId, desk));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(TickMs), time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            var hostNow = time.GetUtcNow().ToUnixTimeMilliseconds();
            foreach (var desk in _desks.Values)
            {
                try
                {
                    await desk.TickAsync(hostNow, stoppingToken).ConfigureAwait(false);
                    if (desk.TryRetire(hostNow, IdleFor))
                    {
                        Forget(desk);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // The desk is told again at the next turn: what it did not tell stays owed (its sockets' marks did not move).
                    Log.TurnFailed(_logger, desk.DeskId, ex.GetType().Name, DatabaseWork.Describe(ex));
                }
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá desk {DeskId}: a turn failed ({Kind}: {Reason}); the next turn tries again")]
        public static partial void TurnFailed(ILogger logger, long deskId, string kind, string reason);
    }
}
