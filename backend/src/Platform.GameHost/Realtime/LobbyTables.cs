using System.Collections.Concurrent;
using System.Collections.Immutable;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Log = Platform.GameHost.Realtime.SocketLog;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The card tables as the LOBBY reads them (docs/THIET-KE-P6.md §5.8; step P6.6), on a host that holds tables: which
/// table server takes new seats, whether a game is open, how many sit in each pool of a game — or at each open table of a
/// game that lists its tables (docs/THIET-KE-VI-BAN.md §8 K4) —, and where one player stands — for the stake's tiles
/// (cmd 313, 308) and the table list (cmd 300). The lobby touches no table: it reads.
/// </summary>
/// <remarks>
/// <para><b>Shared reads, each at most once a period, whoever asks.</b> The slots and the games' switches
/// (<see cref="ITableSlots.ReadServingAsync"/>) at most once every <see cref="ServingFor"/>; a game's pools
/// (<see cref="ISeatRegistry.ReadPoolsAsync"/>), or its open tables (<see cref="ISeatRegistry.ReadTablesAsync"/>), at most
/// once every <see cref="PoolsFor"/> a game. Every asker of a
/// period gets the same answer, and one read is in flight at the most: a herd of lobbies costs one statement. Neither
/// read decides money — a join reads the player again, and the hold the switch and the table, in its transaction.</para>
/// <para><b>Where a player stands</b> is read for each tile, through the gateway's database door and its lanes for
/// standing reads (<see cref="DatabaseWork.StandingAsync"/>), as a LogIn's read: one statement, within one budget.</para>
/// </remarks>
/// <param name="slot">The table server this host is (<c>Tables:Slot</c>).</param>
/// <param name="slots">The slots as the store reads them.</param>
/// <param name="rooms">This host's tables and its slot's door; its registry reads a player's standing and a game's pools.</param>
/// <param name="wires">
/// The games the host's wire serves, under the gids its client names them by (<see cref="TableWireTable"/>). Null names every game by
/// its own id (a host of the tests).
/// </param>
internal sealed class LobbyTables(
    int slot,
    ITableSlots slots,
    RoomServices rooms,
    IEnumerable<ITableGame> games,
    DatabaseWork database,
    RealtimeMetrics metrics,
    TimeProvider time,
    ILogger logger,
    TableWireTable? wires = null)
{
    /// <summary>How old the slots and switches a lobby answers from may be.</summary>
    public static readonly TimeSpan ServingFor = TimeSpan.FromSeconds(1);

    /// <summary>How old a game's pools may be in the table list (docs/THIET-KE-P6.md §5.8: once every 2 s a game).</summary>
    public static readonly TimeSpan PoolsFor = TimeSpan.FromSeconds(2);

    /// <summary>A table server with this many tables open takes no new seat (<see cref="TableDirectory.DefaultMostTables"/>).</summary>
    public const int MostOpenTables = TableDirectory.DefaultMostTables;

    private readonly Dictionary<long, ITableGame> _games = games.ToDictionary(game => (long)game.GameId);
    private readonly ConcurrentDictionary<int, Cached<PoolsRead>> _pools = new();
    private readonly ConcurrentDictionary<int, Cached<TablesRead>> _tables = new();
    private readonly LogThrottle _servingUnread = new(time, AdmissionLog.Window);
    private Cached<TableServing>? _serving;

    public int OwnSlot => slot;

    public RoomServices Rooms => rooms;

    /// <summary>A game this host's tables serve, by its canonical id, or null.</summary>
    public ITableGame? Game(long gameId) => _games.GetValueOrDefault(gameId);

    /// <summary>
    /// The game a request names by its client's gid (<c>gid</c> of 300, 307, 308, 311; <see cref="TableWireTable.CanonicalOf"/>), or null:
    /// a gid the wire does not serve, or a game this host's tables do not serve. Never the game whose canonical id the gid happens to be.
    /// </summary>
    public ITableGame? GameNamed(long clientGameId) =>
        (wires is null ? clientGameId : (long?)wires.CanonicalOf(clientGameId)) is { } gameId ? Game(gameId) : null;

    /// <summary>
    /// The gid a frame names a game by (<c>rs[].gid</c>, <c>ri.gid</c>; <see cref="TableWireTable.ClientOf"/>). A game the wire does not
    /// serve keeps its own id: no lobby answer names one — each answers a game <see cref="GameNamed"/> found, or a seat of the
    /// portal's own database, whose games are its wire's.
    /// </summary>
    public long ClientGameIdOf(long gameId) => wires?.ClientOf(gameId) ?? gameId;

    /// <summary>How the host's wire draws its table frames (<see cref="TableWireTable.Kind"/>); Sunwin's without a table.</summary>
    public TableWireKind Wire => wires?.Kind ?? TableWireKind.Sunwin;

    /// <summary>The slots and the games' switches, no older than <see cref="ServingFor"/>; null when the store did not answer.</summary>
    public Task<TableServing?> ServingAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _serving) is not { } serving)
        {
            Interlocked.CompareExchange(ref _serving, new Cached<TableServing>(ReadServingAsync, ServingFor, keepLastOnFailure: false, time), null);
            serving = _serving!;
        }

        return serving.GetAsync(cancellationToken);
    }

    /// <summary>The pools of <paramref name="gameId"/> with players seated, no older than <see cref="PoolsFor"/> — or the last read, when this one failed; none before any.</summary>
    public async Task<ImmutableArray<PoolCount>> PoolsAsync(int gameId, CancellationToken cancellationToken)
    {
        var pools = _pools.GetOrAdd(gameId, game => new Cached<PoolsRead>(token => ReadPoolsAsync(game), PoolsFor, keepLastOnFailure: true, time));
        return (await pools.GetAsync(cancellationToken))?.Pools ?? [];
    }

    /// <summary>The open tables of <paramref name="gameId"/>, no older than <see cref="PoolsFor"/> — or the last read, when this one failed; none before any.</summary>
    public async Task<ImmutableArray<TableCount>> TablesAsync(int gameId, CancellationToken cancellationToken)
    {
        var tables = _tables.GetOrAdd(gameId, game => new Cached<TablesRead>(token => ReadTablesAsync(game), PoolsFor, keepLastOnFailure: true, time));
        return (await tables.GetAsync(cancellationToken))?.Tables ?? [];
    }

    /// <summary>Whether <paramref name="gameId"/> may start rounds, as <paramref name="serving"/> read its switch: no row is closed.</summary>
    public static bool IsOpen(TableServing serving, int gameId)
    {
        ArgumentNullException.ThrowIfNull(serving);
        return serving.Games.Any(game => game.GameId == gameId && game.Open);
    }

    /// <summary>
    /// The table server a NEW seat goes to, or null: none can take one now. The slot the deployment marks serving, READY
    /// (<see cref="Lives"/>), below its most open tables. No slot marked serving: none — the first <c>tables-switch</c> of
    /// a deployment runs before anybody plays, and a host whose slot is not serving refuses the join.
    /// </summary>
    public static int? SlotForNewSeats(TableServing serving)
    {
        ArgumentNullException.ThrowIfNull(serving);
        return serving.Slots.FirstOrDefault(row => row.State == SlotState.Serving && Lives(row) && row.OpenTables < MostOpenTables)?.Slot;
    }

    /// <summary>
    /// Whether a seat of ANOTHER slot is at a table that lives: its slot READY (<see cref="Lives"/>), under the epoch the
    /// seat's table was opened in. (A seat of this host's own slot is asked of this host's tables, which hold it.)
    /// </summary>
    public static bool SeatLives(TableServing serving, SeatRow seat)
    {
        ArgumentNullException.ThrowIfNull(serving);
        ArgumentNullException.ThrowIfNull(seat);
        return serving.Slots.FirstOrDefault(row => row.Slot == seat.Slot) is { } row && Lives(row) && row.Epoch == seat.TableEpoch;
    }

    /// <summary>Whether the host of <paramref name="slot"/> lives (<see cref="Lives"/>): a table of it is listed, and booked on its socket.</summary>
    public static bool SlotLives(TableServing serving, int slot)
    {
        ArgumentNullException.ThrowIfNull(serving);
        return serving.Slots.FirstOrDefault(row => row.Slot == slot) is { } row && Lives(row);
    }

    /// <summary>
    /// A slot whose host lives: held by a process, swept, and beating — a heartbeat no older than the store's own rule of a
    /// READY slot (<see cref="CardTableStore.HeartbeatFreshFor"/>, what a switch to it requires). A host that has gone
    /// silent gets no player: its sockets would find nobody behind the path.
    /// </summary>
    private static bool Lives(SlotRow row) => row.Held && row.Swept && row.HeartbeatAge <= CardTableStore.HeartbeatFreshFor;

    /// <summary>
    /// Where <paramref name="playerId"/> stands, with the room its seat is sent back to when this host's tables say so
    /// (<see cref="ITableRooms.LastRoomAsync"/>, which ends a garbage row of this host under the same permit) — or null:
    /// not read within its budget, for any reason.
    /// </summary>
    public async Task<(PlayerStanding Standing, TableLastRoom? LastRoom)?> StandingAsync(long playerId, ILogger session, CancellationToken cancellationToken)
    {
        try
        {
            var read = await database.StandingAsync(
                async token =>
                {
                    if (await rooms.Registry.ReadStandingAsync(playerId, token) is not StoreAnswer<PlayerStanding>.Done { Value: var standing })
                    {
                        throw new TimeoutException("The seat registry gave no answer.");
                    }

                    if (standing.Seat is null)
                    {
                        return (standing, null);
                    }

                    // A row sent back nowhere may have been garbage, ended in that call — at a table of the table stack with
                    // its chips cashed out: what the player stands on is read again (review rs-vb1, L8).
                    var lastRoom = await rooms.Rooms.LastRoomAsync(standing, token);
                    if (lastRoom is null && await rooms.Registry.ReadStandingAsync(playerId, token) is StoreAnswer<PlayerStanding>.Done { Value: var after })
                    {
                        standing = after;
                    }

                    return (standing, lastRoom);
                },
                cancellationToken);
            metrics.StandingRead(StandingReadOutcome.Read);
            return read;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            metrics.StandingRead(StandingReadOutcome.Unread);
            Log.TileStandingUnread(session, ex);
            return null;
        }
    }

    /// <summary>A notice a tile's answer carried is in the send queue: marked shown. Any failure is a line — the words are read once more.</summary>
    public async Task MarkShownAsync(long noticeId, ILogger session, CancellationToken cancellationToken)
    {
        try
        {
            await database.BoundedAsync(token => rooms.Registry.MarkNoticesShownAsync([noticeId], token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.NoticesNotMarked(session, DatabaseWork.Describe(ex));
        }
    }

    private async Task<TableServing?> ReadServingAsync()
    {
        try
        {
            using var budget = new CancellationTokenSource(DatabaseWork.DatabaseBudget, time);
            if (await slots.ReadServingAsync(budget.Token) is StoreAnswer<TableServing>.Done { Value: var serving })
            {
                return serving;
            }

            Unread("no answer from the store");
        }
        catch (Exception ex)
        {
            Unread(DatabaseWork.Describe(ex));
        }

        return null;
    }

    private void Unread(string failure)
    {
        if (_servingUnread.TryWrite(out var heldBack))
        {
            Log.ServingUnread(logger, failure, heldBack);
        }
    }

    private async Task<PoolsRead?> ReadPoolsAsync(int gameId)
    {
        try
        {
            return await database.BoundedAsync(token => rooms.Registry.ReadPoolsAsync(gameId, token), CancellationToken.None)
                is StoreAnswer<ImmutableArray<PoolCount>>.Done { Value: var pools }
                ? new PoolsRead(pools)
                : null;
        }
        catch (Exception ex)
        {
            // The table list shows the counts it read last; the next period reads again.
            Log.PoolsUnread(logger, gameId, DatabaseWork.Describe(ex));
            return null;
        }
    }

    private sealed record PoolsRead(ImmutableArray<PoolCount> Pools);

    private async Task<TablesRead?> ReadTablesAsync(int gameId)
    {
        try
        {
            return await database.BoundedAsync(token => rooms.Registry.ReadTablesAsync(gameId, token), CancellationToken.None)
                is StoreAnswer<ImmutableArray<TableCount>>.Done { Value: var tables }
                ? new TablesRead(tables)
                : null;
        }
        catch (Exception ex)
        {
            // The table list shows the tables it read last; the next period reads again.
            Log.TablesUnread(logger, gameId, DatabaseWork.Describe(ex));
            return null;
        }
    }

    private sealed record TablesRead(ImmutableArray<TableCount> Tables);

    /// <summary>
    /// One value read at most once a period, whoever asks: a read in flight is shared, and an asker that gives up does not
    /// cancel it for the others (it has its own budget). <paramref name="read"/> never throws: null is "not read".
    /// </summary>
    private sealed class Cached<T>(Func<CancellationToken, Task<T?>> read, TimeSpan fresh, bool keepLastOnFailure, TimeProvider time)
        where T : class
    {
        private readonly Lock _gate = new();
        private Task<T?>? _reading;
        private T? _last;
        private long _readAt;
        private bool _read;

        public Cached(Func<Task<T?>> read, TimeSpan fresh, bool keepLastOnFailure, TimeProvider time)
            : this(_ => read(), fresh, keepLastOnFailure, time)
        {
        }

        public Task<T?> GetAsync(CancellationToken cancellationToken)
        {
            TaskCompletionSource<T?>? mine = null;
            Task<T?> reading;
            lock (_gate)
            {
                if (_read && time.GetElapsedTime(_readAt) < fresh)
                {
                    return Task.FromResult(_last);
                }

                if (_reading is null)
                {
                    mine = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _reading = mine.Task;
                }

                reading = _reading;
            }

            if (mine is not null)
            {
                _ = FillAsync(mine);
            }

            return reading.WaitAsync(cancellationToken);
        }

        private async Task FillAsync(TaskCompletionSource<T?> mine)
        {
            var value = await read(CancellationToken.None);
            T? answer;
            lock (_gate)
            {
                if (value is not null || !keepLastOnFailure)
                {
                    _last = value;
                }

                answer = _last;
                _readAt = time.GetTimestamp();
                _read = true;
                _reading = null;
            }

            mine.SetResult(answer);
        }
    }
}
