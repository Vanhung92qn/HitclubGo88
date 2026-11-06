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
/// running the desk tells the same fish — the sockets of its seats on this host and their shooting seats (<see cref="BanCaSeat"/>),
/// and what the database says of the rest. Every second it reads the desk's open sessions and its recent catches (any host's): a
/// seat that came tells the others 2003, a seat that went 2008. Every tick it tells each socket the world since it was last told
/// (<see cref="BanCaNarration"/>). It decides whether a hit can catch its fish now; the catches themselves are the database's.
/// Lock order: a seat's lock, then the desk's — the desk never calls a seat under its own.
/// </summary>
internal sealed class BanCaDesk(BanCaDeskRow row, RoomRules rules, BanCaServices services, ILoggerFactory loggers, CancellationToken stopping)
{
    /// <summary>A seat's hold renewed this often while its socket is here (it lapses <see cref="BanCaOptions.SeatHold"/> after).</summary>
    public static readonly TimeSpan HoldRenewal = TimeSpan.FromSeconds(20);

    /// <summary>The database read again this often: the seats and the catches of the other hosts.</summary>
    public static readonly TimeSpan Refresh = TimeSpan.FromSeconds(1);

    /// <summary>The catches' draws: a cryptographic generator (CLAUDE.md rule 15); the world's generator decides no money.</summary>
    private static readonly CryptoRandomSource Draws = new();

    private readonly Lock _lock = new();
    private readonly FishSchedule _world = new(row.Seed, WorldPlans.Core);
    private readonly long _worldStart = row.WorldStartedAt.ToUnixTimeMilliseconds();
    private readonly Dictionary<long, Watch> _watches = [];
    private readonly Dictionary<long, BanCaSeat> _players = [];
    private readonly Dictionary<long, long> _dying = [];
    private readonly HashSet<long> _killed = [];
    private readonly ConcurrentQueue<long> _released = new();
    private Dictionary<short, BanCaSeatRow> _seats = [];
    private long _refreshedAt;
    private long _emptySince = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
    private bool _retired;

    public long DeskId => row.Id;

    public RoomRules Rules => rules;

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

    /// <summary>The world's millisecond at a moment of the host's clock.</summary>
    public long WorldAt(long hostMs) => hostMs - _worldStart;

    /// <summary>
    /// A seat's socket sits down (3001): the desk reads its seats and catches and the session's own state, tells the socket 2001
    /// then 2002, and the others 2003 if the seat is new to them; the session shoots through its <see cref="BanCaSeat"/> — a new
    /// one, or the one it had here, told BEFORE the 2002 that its client drops its bullets with it. The socket is bound to its seat
    /// before its first frame: the client fires as soon as it has the 2002. Retired meanwhile: the caller opens the desk again. A
    /// session closed since its ticket admitted the socket is told 2008: its client goes back to the lobby.
    /// </summary>
    public async Task<(bool Retired, BanCaSeat? Seat)> AttachAsync(BanCaDeskSocket socket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(socket);
        var hostNow = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        var (seats, kills) = await ReadAsync(WorldAt(hostNow), background: false, cancellationToken).ConfigureAwait(false);
        var session = await services.Database.BoundedAsync(ct => services.Store.ReadAsync(socket.SessionId, ct), cancellationToken).ConfigureAwait(false);
        var flying = await services.Database.BoundedAsync(ct => services.Store.ReadFlyingAsync(socket.SessionId, ct), cancellationToken).ConfigureAwait(false);

        // The session's seat here, if it has one: its bullets in flight go back before the 2002 that drops them — a fire sent after
        // that 2002 is the client's own and stays.
        BanCaSeat? had;
        lock (_lock)
        {
            _players.TryGetValue(socket.SessionId, out had);
        }

        if (had is { IsOver: false })
        {
            had.Resync();
        }

        BanCaDeskSocket? replaced = null;
        BanCaSeat? started = null;
        BanCaSeat? player = null;
        List<BanCaSeat> gone;
        lock (_lock)
        {
            if (_retired)
            {
                return (true, null);
            }

            gone = Apply(seats, kills, hostNow);
            if (session is not { Open: true } || !_seats.TryGetValue(socket.Seat, out var mine) || mine.SessionId != socket.SessionId)
            {
                socket.Send(BanCaFrames.Exit(socket.Seat));
            }
            else
            {
                if (_watches.TryGetValue(socket.SessionId, out var old) && !ReferenceEquals(old.Socket, socket))
                {
                    replaced = old.Socket;
                }

                _watches[socket.SessionId] = new Watch(socket) { ToldUntil = WorldAt(hostNow), HeldAt = hostNow };
                if (_players.TryGetValue(socket.SessionId, out var current) && !current.IsOver)
                {
                    player = current;
                }
                else
                {
                    player = new BanCaSeat(this, session, flying, services, loggers.CreateLogger<BanCaSeat>());
                    _players[socket.SessionId] = player;
                    started = player;
                }

                socket.Seated(this, player);
                socket.Send(
                    BanCaFrames.GameLogin(socket.Seat, row.Id, (int)row.Room, rules.Bets, BanCaFrames.NoDragonJackpots),
                    Board(hostNow, socket.SessionId));
            }
        }

        foreach (var seat in gone)
        {
            seat.Stop();
        }

        if (player is null)
        {
            return (false, null);
        }

        started?.Start(stopping);

        // Another socket of the same session (the client reconnected before the old one was seen to drop): the newest wins.
        replaced?.Close(Closing.Replaced);
        await services.Database.BoundedAsync(ct => services.Store.HoldAsync(socket.SessionId, services.Options.SeatHold, ct), cancellationToken).ConfigureAwait(false);
        return (false, player);
    }

    /// <summary>The socket is gone: the seat stays — and writes what it holds — held <see cref="BanCaOptions.SeatHold"/> from now.</summary>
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

    /// <summary>
    /// The player leaves (2008), or is sent away: the seat writes what waits, the session closes — its bullets in flight refunded,
    /// its escrow back to the main account — and every seat hears 2008, the leaver too.
    /// </summary>
    public async Task ExitAsync(long sessionId, short seat, CancellationToken cancellationToken)
    {
        BanCaSeat? player;
        lock (_lock)
        {
            _players.TryGetValue(sessionId, out player);
        }

        if (player is not null)
        {
            await player.EndAsync().ConfigureAwait(false);
        }

        await services.Database.BoundedAsync(ct => services.Store.CloseAsync(sessionId, ct), cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            _players.Remove(sessionId);
            ReleaseAll(sessionId);
            if (_seats.TryGetValue(seat, out var shown) && shown.SessionId == sessionId)
            {
                _seats.Remove(seat);
                Tell(BanCaFrames.Exit(seat));
            }
            else if (_watches.TryGetValue(sessionId, out var watch))
            {
                watch.Socket.Send(BanCaFrames.Exit(seat));
            }

            _watches.Remove(sessionId);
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

    /// <summary>
    /// 2038 after a 2052: a full 2002 — the one frame that puts the fish back where they are (docs §5.2). The bullets the client
    /// drops with it are refunded first: a fire sent after the 2002 is the client's own and stays.
    /// </summary>
    public void Show(BanCaDeskSocket socket)
    {
        BanCaSeat? player = null;
        lock (_lock)
        {
            if (!_watches.TryGetValue(socket.SessionId, out var watch) || !ReferenceEquals(watch.Socket, socket) || !watch.Hidden)
            {
                return;
            }

            _players.TryGetValue(socket.SessionId, out player);
        }

        player?.Resync();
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
    /// Whether a hit on <paramref name="fishId"/> now can catch it, and the draw: the fish of this world, within its window, not
    /// caught nor dying, of a kind a plain bullet catches (special fish: plan step G; bosses: H) — then <see cref="CatchOdds"/>
    /// at the room's return on a cryptographic draw. A catch makes the fish dying for every other hit here until its batch says.
    /// </summary>
    public (int Kind, CatchOutcome Outcome) Decide(long fishId, long sessionId, long hostNow)
    {
        lock (_lock)
        {
            if (_world.Find(fishId) is not { } sighting)
            {
                return (0, CatchOutcome.Missed);
            }

            var worldNow = WorldAt(hostNow);
            if (_killed.Contains(fishId) || _dying.ContainsKey(fishId) || worldNow < sighting.FromMs || worldNow > sighting.UntilMs
                || !FishKinds.Exists(sighting.Kind) || FishKinds.Of(sighting.Kind).Role is not (FishRole.Fixed or FishRole.Ranged))
            {
                return (sighting.Kind, CatchOutcome.Missed);
            }

            var outcome = CatchOdds.Decide(FishKinds.Of(sighting.Kind), rules.RtpBasisPoints, Draws);
            if (outcome.Caught)
            {
                _dying[fishId] = sessionId;
            }

            return (sighting.Kind, outcome);
        }
    }

    /// <summary>The batch with the catch committed: the fish is dead, here and in the database.</summary>
    public void Caught(long fishId, long sessionId)
    {
        lock (_lock)
        {
            if (_dying.TryGetValue(fishId, out var by) && by == sessionId)
            {
                _dying.Remove(fishId);
            }

            _killed.Add(fishId);
        }
    }

    /// <summary>The catch did not stand (another host's came first, the batch failed): the fish is alive again for the hits here.</summary>
    public void Release(long fishId, long sessionId)
    {
        lock (_lock)
        {
            if (_dying.TryGetValue(fishId, out var by) && by == sessionId)
            {
                _dying.Remove(fishId);
            }
        }
    }

    /// <summary>One frame to every socket of the desk here.</summary>
    public void TellAll(JsonObject frame)
    {
        lock (_lock)
        {
            Tell(frame);
        }
    }

    /// <summary>One frame to every socket here but the session's own (the shooter's echo of 2005 is dropped by its client).</summary>
    public void TellOthers(JsonObject frame, long sessionId)
    {
        lock (_lock)
        {
            foreach (var (session, watch) in _watches)
            {
                if (session != sessionId && !watch.Hidden)
                {
                    watch.Socket.Send(frame);
                }
            }
        }
    }

    /// <summary>One frame to the session's socket here, if it has one.</summary>
    public void TellSession(long sessionId, JsonObject frame)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(sessionId, out var watch))
            {
                watch.Socket.Send(frame);
            }
        }
    }

    /// <summary>The session's socket told 3000 <c>{code}</c> and closed: the seat could not go on.</summary>
    public void KickSeat(long sessionId, int code)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(sessionId, out var watch))
            {
                watch.Socket.Kick(code, Closing.ServerError);
            }
        }
    }

    /// <summary>
    /// One turn of the desk: the database read again when due, then each socket told the world since its last turn; the holds of
    /// the seats here renewed when due, and of the seats whose socket left; a seat that has not fired for
    /// <see cref="BanCaOptions.IdleKick"/> sent away (2019) and paid back.
    /// </summary>
    public async Task TickAsync(long hostNow, CancellationToken cancellationToken)
    {
        var worldNow = WorldAt(hostNow);
        var gone = new List<BanCaSeat>();
        if (hostNow - _refreshedAt >= Refresh.TotalMilliseconds)
        {
            var (seats, kills) = await ReadAsync(worldNow, background: true, cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                gone = Apply(seats, kills, hostNow);
            }
        }

        foreach (var seat in gone)
        {
            seat.Stop();
        }

        var holds = new List<long>();
        List<BanCaSeat> players;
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

            players = [.. _players.Values];
        }

        while (_released.TryDequeue(out var sessionId))
        {
            holds.Add(sessionId);
        }

        foreach (var sessionId in holds)
        {
            await services.Database.BackgroundAsync(ct => services.Store.HoldAsync(sessionId, services.Options.SeatHold, ct), cancellationToken).ConfigureAwait(false);
        }

        foreach (var idle in players.Where(player => hostNow - player.LastFireAt >= services.Options.IdleKick.TotalMilliseconds))
        {
            // 2019 before anything else: the client closes for good, shows 207, and goes back to the lobby (gfNetworkSocket.ts:224-227).
            TellSession(idle.SessionId, BanCaFrames.SentAwayIdle());
            await ExitAsync(idle.SessionId, idle.Seat, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The host drains: every seat here writes what waits and stops; the sessions stay open for the other colour.</summary>
    public async Task DrainAsync()
    {
        List<BanCaSeat> players;
        lock (_lock)
        {
            players = [.. _players.Values];
        }

        await Task.WhenAll(players.Select(player => player.EndAsync())).ConfigureAwait(false);
    }

    /// <summary>Retired when no socket sat here for <paramref name="idleFor"/>: its world stops being told; a new socket opens it again.</summary>
    public bool TryRetire(long hostNow, TimeSpan idleFor)
    {
        lock (_lock)
        {
            if (_watches.Count == 0 && _players.Count == 0 && _released.IsEmpty && hostNow - _emptySince >= idleFor.TotalMilliseconds)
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
    /// What the database says now, under the lock: the catches added (those of old phases forgotten), a seat that went told 2008 —
    /// its own socket too, which then leaves — and its shooting seat returned to be stopped (outside the lock); a seat that came
    /// told 2003 to the others.
    /// </summary>
    private List<BanCaSeat> Apply(IReadOnlyList<BanCaSeatRow> seats, IReadOnlyList<long> kills, long hostNow)
    {
        _refreshedAt = hostNow;
        var from = BanCaNarration.RecentFishFrom(_world, WorldAt(hostNow));
        _killed.RemoveWhere(fishId => fishId < from);
        _killed.UnionWith(kills);
        foreach (var fishId in kills)
        {
            _dying.Remove(fishId);
        }

        var gone = new List<BanCaSeat>();
        var fresh = seats.ToDictionary(seat => seat.Seat);
        foreach (var (seat, was) in _seats)
        {
            if (!fresh.TryGetValue(seat, out var now) || now.SessionId != was.SessionId)
            {
                Tell(BanCaFrames.Exit(seat));
                _watches.Remove(was.SessionId);
                if (_players.Remove(was.SessionId, out var player))
                {
                    gone.Add(player);
                }

                ReleaseAll(was.SessionId);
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
        return gone;
    }

    private void ReleaseAll(long sessionId)
    {
        foreach (var fishId in _dying.Where(pair => pair.Value == sessionId).Select(pair => pair.Key).ToList())
        {
            _dying.Remove(fishId);
        }
    }

    private JsonObject Board(long hostNow, long selfSessionId) =>
        BanCaFrames.Board(
            hostNow,
            BanCaNarration.Room(_world, _worldStart, WorldAt(hostNow), _killed),
            [.. _seats.Values.Select(seat => Shown(seat, selfSessionId))]);

    /// <summary>
    /// A seat as the frames show it: what it holds — its shooting seat's escrow when it shoots here, the database's otherwise —
    /// and its gun's level, 0 for the player's own seat (the client takes the level it remembers).
    /// </summary>
    private BanCaSeatShown Shown(BanCaSeatRow seat, long selfSessionId)
    {
        _players.TryGetValue(seat.SessionId, out var player);
        return new BanCaSeatShown(
            seat.Seat,
            seat.PlayerId,
            seat.DisplayName,
            Cc30Rest.AvatarOf(seat.PlayerId),
            player?.Escrow ?? seat.Holds,
            seat.SessionId == selfSessionId ? 0 : player?.BulletLevel ?? rules.LeastBet);
    }

    /// <summary>One frame to every socket of the desk here, under the lock.</summary>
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
/// once nobody sat here for <see cref="IdleFor"/>. One loop for them all, as the host's other narrators; a desk whose turn fails is
/// told again at the next. A participant of the drain BEFORE the sockets: every seat writes what waits, then the sockets go.
/// </summary>
internal sealed partial class BanCaDesks(BanCaServices services, TimeProvider time, ILoggerFactory loggers) : BackgroundService, IDrainParticipant
{
    public const int TickMs = 100;

    public static readonly TimeSpan IdleFor = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<long, BanCaDesk> _desks = new();
    private readonly CancellationTokenSource _stopping = new();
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
        var desk = new BanCaDesk(row, Rooms.Of(rooms, row.Room), services, loggers, _stopping.Token);
        return _desks.AddOrUpdate(deskId, desk, (_, found) => found.IsRetired ? desk : found);
    }

    /// <summary>A retired desk is forgotten: the next opening reads it again.</summary>
    public void Forget(BanCaDesk desk) => _desks.TryRemove(new KeyValuePair<long, BanCaDesk>(desk.DeskId, desk));

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_desks.Values.Select(desk => desk.DrainAsync())).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Dispose()
    {
        _stopping.Dispose();
        base.Dispose();
    }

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
