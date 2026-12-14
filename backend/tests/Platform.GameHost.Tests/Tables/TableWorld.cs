using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>The lines the tables wrote, in order: a test reads what an operator would.</summary>
internal sealed class RecordingLogger : Microsoft.Extensions.Logging.ILogger
{
    private readonly Lock _lock = new();
    private readonly List<(Microsoft.Extensions.Logging.LogLevel Level, string Line)> _lines = [];

    public IReadOnlyList<(Microsoft.Extensions.Logging.LogLevel Level, string Line)> Lines
    {
        get
        {
            lock (_lock)
            {
                return [.. _lines];
            }
        }
    }

    /// <summary>The Error lines, in order.</summary>
    public IReadOnlyList<string> Errors => [.. Lines.Where(line => line.Level == Microsoft.Extensions.Logging.LogLevel.Error).Select(line => line.Line)];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Assert.Null(exception);
        lock (_lock)
        {
            _lines.Add((logLevel, formatter(state, exception)));
        }
    }
}

/// <summary>
/// What a table handed to the registry writer, in order — and, with a store, written there at once: a registry writer
/// that is never behind. (A writer that IS behind leaves a place's row open for a while: <see cref="Late"/>.)
/// </summary>
/// <remarks>
/// THE LOOK (<see cref="IRegistryWrites.SeatMayExist"/>) is played here as its words say, with the garbage rule's one
/// question (<see cref="TableDirectory.HeldAs"/>): the writer READS the player's open row, asks memory about THAT row's
/// id, and ends it — by id — only when no seat keeps it and its player has no place reserved at its table. A look is
/// never dropped: it is asked again (<see cref="LookAsync"/>) until it ended a row, or found the player's one open row
/// to be a sitting, or found no open row at that table. (The fake store's INSERT has committed before it answers
/// "unknown", so "no open row" is an answer at once here; a real writer keeps such a look for as long as an attempt of
/// that INSERT may still commit.)
/// </remarks>
/// <param name="held">What the host's memory holds of a row. Without it (a world with no directory) nothing is held.</param>
internal sealed class RecordingWrites(FakeTableStore? store = null, Func<SeatRow, RowHeld>? held = null) : IRegistryWrites
{
    private readonly Lock _lock = new();

    /// <summary>The writer is behind from now: what is handed over is recorded and not written.</summary>
    public bool Late { get; set; }
    private readonly List<long> _rows = [];
    private readonly List<SeatKey> _lookedFor = [];
    private readonly List<SeatKey> _looks = [];
    private readonly List<long> _found = [];
    private readonly List<long> _tables = [];
    private readonly List<TableReport> _reports = [];

    /// <summary>The reports handed over, in order.</summary>
    public IReadOnlyList<TableReport> Reports
    {
        get
        {
            lock (_lock)
            {
                return [.. _reports];
            }
        }
    }

    /// <summary>The seat rows handed over as ended, by id, in order.</summary>
    public IReadOnlyList<long> RowsEnded
    {
        get
        {
            lock (_lock)
            {
                return [.. _rows];
            }
        }
    }

    /// <summary>The place and the player of each row handed over as ended, in order (read from the store: a test names a sitting by where it sat).</summary>
    public IReadOnlyList<SeatKey> SeatsEnded => [.. RowsEnded.Select(row => store!.KeyOf(row))];

    /// <summary>The seats whose row MAY exist (a seating whose answer never came): the writer was told to look.</summary>
    public IReadOnlyList<SeatKey> LookedFor
    {
        get
        {
            lock (_lock)
            {
                return [.. _lookedFor];
            }
        }
    }

    /// <summary>The looks the writer still holds: each is asked again.</summary>
    public IReadOnlyList<SeatKey> LooksPending
    {
        get
        {
            lock (_lock)
            {
                return [.. _looks];
            }
        }
    }

    /// <summary>The rows a look ended, by id, in order.</summary>
    public IReadOnlyList<long> RowsFound
    {
        get
        {
            lock (_lock)
            {
                return [.. _found];
            }
        }
    }

    public IReadOnlyList<long> TablesClosed
    {
        get
        {
            lock (_lock)
            {
                return [.. _tables];
            }
        }
    }

    public void SeatEnded(long seatRowId)
    {
        lock (_lock)
        {
            _rows.Add(seatRowId);
        }

        if (store is not null && !Late)
        {
            _ = store.EndSeatAsync(seatRowId, CancellationToken.None);
        }
    }

    public void SeatMayExist(SeatKey seat)
    {
        lock (_lock)
        {
            _lookedFor.Add(seat);
            _looks.Add(seat);
        }

        // A writer that is not behind looks at once — and again whenever it is asked to, for as long as it holds the look.
        if (store is not null && !Late)
        {
            _ = LookAsync();
        }
    }

    public void TableClosed(long tableId)
    {
        lock (_lock)
        {
            _tables.Add(tableId);
        }

        if (store is not null && !Late)
        {
            _ = store.CloseTableAsync(tableId, CancellationToken.None);
        }
    }

    public void Reported(TableReport report)
    {
        lock (_lock)
        {
            _reports.Add(report);
        }
    }

    /// <summary>
    /// ONE pass of the writer over the looks it holds. For each: the player's open row is READ; when it is at the
    /// look's table and memory holds nothing of it, it is ended by its id and the look is over; when a seat keeps it,
    /// the look is over (the player has one open row at most, and that one is a sitting); when the player has a place
    /// reserved there, or the read or the ending got no answer, the look stays and is asked again.
    /// </summary>
    public async Task LookAsync()
    {
        foreach (var look in LooksPending)
        {
            if (await store!.ReadStandingAsync(look.PlayerId, CancellationToken.None) is not StoreAnswer<PlayerStanding>.Done { Value: var standing })
            {
                continue;
            }

            var over = true;
            if (standing.Seat is { } row && row.Key.TableId == look.TableId)
            {
                switch (held?.Invoke(row) ?? RowHeld.No)
                {
                    case RowHeld.BySeat:
                    case RowHeld.NotOurs:
                        break;
                    case RowHeld.ByReservation:
                        over = false;
                        break;
                    default:
                        over = await store.EndSeatAsync(row.Id, CancellationToken.None) is StoreAnswer<bool>.Done;
                        if (over)
                        {
                            lock (_lock)
                            {
                                _found.Add(row.Id);
                            }
                        }

                        break;
                }
            }

            if (over)
            {
                lock (_lock)
                {
                    _looks.Remove(look);
                }
            }
        }
    }

    /// <summary>
    /// The writer catches up: everything handed over is written now, in the order it was handed over — again for what was
    /// written already, as a writer that sends "at least once" does — and every look it holds is asked. It is not late
    /// any more.
    /// </summary>
    public async Task CatchUpAsync()
    {
        Late = false;
        foreach (var row in RowsEnded)
        {
            await store!.EndSeatAsync(row, CancellationToken.None);
        }

        foreach (var table in TablesClosed)
        {
            await store!.CloseTableAsync(table, CancellationToken.None);
        }

        await LookAsync();
    }
}

/// <summary>A join back that waits in a table's lane: the new socket's session and watch, and the ask the table will answer.</summary>
internal sealed record PendingJoin(Session Session, RecordingWatch Watch, TableAsk<RoomJoin.Joined> Ask);

/// <summary>A player at a table, as a test holds it: its session, its binding and what its socket was told.</summary>
/// <param name="Machine">The machine's watch, when a bot sits here (<see cref="IMachineWatch"/>): what the whole-truth pushes are read from (part F); null for a person.</param>
internal sealed record TestSeat(Session Session, RoomBinding Binding, RecordingWatch Watch, RecordingMachineWatch? Machine = null)
{
    public long PlayerId => Session.PlayerId;

    public int Place => Binding.Seat;

    public string Uid => TableWire.Uid(Session.PlayerId);

    /// <summary>The words of every error (cmd 1) the socket read, in order.</summary>
    public IReadOnlyList<string> Errors => [.. Watch.Of(TableWire.Error).Select(body => (string)body["mgs"]!)];

    /// <summary>The words of the leave frame the socket read last, or null when it read none.</summary>
    public string? LeaveWords => Watch.Frames.LastOrDefault(frame => (long)frame[0]! == TableWire.LeaveRoomResponse) is { } frame ? (string)frame[5]! : null;
}

/// <summary>
/// ONE host's frame core as a test drives it: a clock the test moves, the fake store, and tables whose turns the test
/// takes by hand (<see cref="DrainAsync"/>) — every message is handled on the test's own thread, in the lanes' order, so a
/// test says exactly what happened before what. Nothing waits on real time.
/// </summary>
internal sealed class TableWorld : IAsyncDisposable
{
    public static readonly SlotClaim Host = new(Slot: 1, Epoch: 1, Guid.Parse("7c1f6f0e-1b1c-4a53-9d3a-2f6f6b1d9a11"));

    private readonly CancellationTokenSource _stop = new();
    private readonly List<TableActor> _tables = [];
    private readonly OwnMeters _meters = new();
    private readonly TableServices _services;
    private long _lastLogin = 5_000;

    private TableWorld(ITableGame game, long stake, int seats, TablePolicy policy, IRandomSource random, TableDealer? dealer, global::Platform.Protocol.Tables.TableWireKind wire)
    {
        Store = new FakeTableStore(Time);
        Writes = new RecordingWrites(Store);
        Game = game;
        Stake = stake;
        Places = seats;
        Random = random;
        Clock = new TableClock(Time);
        Ids = new RoundIdPool(Store, RetryJitter.None, Time, Log);
        Metrics = new TableMetrics(_meters);
        Meter = new MeterRecorder(Metrics.Meter);
        _services = new TableServices(Store, Ids, Clock, random, Writes, RetryJitter.None, Time, policy, Metrics, Log) { GameIsOpen = _ => GameSeenOpen, Wire = wire, ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line, Dealer = dealer ?? TableDealer.Plain, ChatRefusal = (player, gameId) => Muted.Contains((player, gameId)) ? Platform.Core.Identity.IdentityMessages.ChatBanned : null };
        Table = Open();
    }

    public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));

    public FakeTableStore Store { get; }

    public TableClock Clock { get; }

    public RoundIdPool Ids { get; }

    public RecordingWrites Writes { get; }

    public RecordingLogger Log { get; } = new();

    public TableMetrics Metrics { get; }

    public MeterRecorder Meter { get; }

    public ITableGame Game { get; }

    public IRandomSource Random { get; }

    public long Stake { get; }

    public int Places { get; }

    /// <summary>What the HOST last read of the games' switches (its cache: <see cref="TableServices.GameIsOpen"/>). Open by default.</summary>
    public bool GameSeenOpen { get; set; } = true;

    /// <summary>The chat bans the HOST last read (<see cref="TableServices.ChatRefusal"/>, part B3): (player, game), told "khoá chat" for good.</summary>
    public HashSet<(long PlayerId, int GameId)> Muted { get; } = [];

    /// <summary>The world's first table.</summary>
    public TableActor Table { get; }

    /// <summary>Every table that reported its end, with "fenced".</summary>
    public List<(TableActor Table, bool Fenced)> Ended { get; } = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <param name="withIds">False: the pool of round ids is never filled — the database was away from the start.</param>
    /// <param name="wire">The host's wire (TableServices.Wire): Sunwin's unless a test draws the generation-B one.</param>
    public static async Task<TableWorld> CreateAsync(
        ITableGame game, long stake, int seats, TablePolicy? policy = null, IRandomSource? random = null, bool withIds = true, TableDealer? dealer = null,
        global::Platform.Protocol.Tables.TableWireKind wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin)
    {
        var world = new TableWorld(game, stake, seats, policy ?? TablePolicy.Default, random ?? new ScriptedRandom(7, 3, 11, 5), dealer, wire);
        if (withIds)
        {
            await world.FillIdsAsync();
        }

        return world;
    }

    /// <summary>The database is there (again): the pool of round ids starts drawing, and is full when this returns.</summary>
    public async Task FillIdsAsync()
    {
        _ = Ids.RunAsync(_stop.Token);
        await StagedClock.InRealTimeAsync(() => Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled.");
    }

    /// <summary>Another table of the same game on this host.</summary>
    public TableActor Open()
    {
        var id = Store.OpenTable(Host, Game.GameId, Stake, Places);
        var table = new TableActor(new TableIdentity(id, Game, Stake, Places, Host), _services, (ended, fenced) => Ended.Add((ended, fenced)));
        _tables.Add(table);
        return table;
    }

    /// <summary>Every table takes its turns until nothing waits. A table that waits for the store or for a pause keeps this from returning: see <see cref="TurnAsync"/>.</summary>
    public async Task DrainAsync()
    {
        foreach (var table in _tables)
        {
            await table.DrainAsync(_stop.Token);
        }
    }

    /// <summary>
    /// The first table takes its turns on its own, for a test that makes the store slow or lose answers: the task ends
    /// when nothing waits any more. The test moves the clock or opens the store's gate meanwhile.
    /// </summary>
    public Task TurnAsync(TableActor? table = null) => (table ?? Table).DrainAsync(_stop.Token).AsTask();

    /// <summary>
    /// Lets <paramref name="turn"/> run through every pause it sleeps (a hold, a settlement or a void sent again): each
    /// time the table is asleep on the clock, the clock moves by the longest pause there is. Says how many pauses it took.
    /// </summary>
    public async Task<int> ThroughPausesAsync(Task turn)
    {
        var pauses = 0;
        while (true)
        {
            await Time.AsleepAsync(1, done: () => turn.IsCompleted, describe: () => "The table neither ended its turn nor slept on the clock.");
            if (turn.IsCompleted)
            {
                await turn;
                return pauses;
            }

            pauses++;
            Time.Advance(TablePolicy.Default.MoneyRetryMost);
        }
    }

    /// <summary>The clock moves, the deadlines that came due are told, and every table takes its turns.</summary>
    public async Task AdvanceAsync(TimeSpan by)
    {
        Time.Advance(by);
        Clock.FireDue();
        await DrainAsync();
    }

    /// <summary>
    /// From now on measuring <paramref name="instrument"/> THROWS — a listener of the host's meters that fails (an
    /// exporter, the in-process reader): .NET calls a meter's listeners in line, so its exception comes out of the very
    /// statement that measured.
    /// </summary>
    public IDisposable FailingMeter(string instrument)
    {
        var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (published, self) =>
        {
            if (ReferenceEquals(published.Meter, Metrics.Meter) && published.Name == instrument)
            {
                self.EnableMeasurementEvents(published);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, _, _, _) => throw new InvalidOperationException("The meter's listener threw (scripted by the test)."));
        listener.SetMeasurementEventCallback<long>((_, _, _, _) => throw new InvalidOperationException("The meter's listener threw (scripted by the test)."));
        listener.Start();
        return listener;
    }

    /// <summary>The quiet after the snapshots told so far is over: a seat's clock is what its game asked for, no longer.</summary>
    public Task PastQuietAsync() => AdvanceAsync(TablePolicy.Default.SnapshotQuiet);

    /// <summary>A player sits down as a join does it: a reservation, the seat's row, the confirmation. Null when the table had no place.</summary>
    /// <param name="machine">One of the platform's bots sits down: its watch is a machine's (<see cref="IMachineWatch"/>).</param>
    public async Task<TestSeat?> TrySitAsync(long playerId, long balance = 1_000_000, TableActor? at = null, bool machine = false)
    {
        var table = at ?? Table;
        Store.Fund(playerId, balance);
        var reserve = new TableAsk<Reservation>();
        Assert.Equal(Delivery.Taken, table.TryPost(new Reserve(playerId, reserve)));
        await table.DrainAsync(_stop.Token);
        if ((await AnswerOfAsync(reserve)).Answer is not { } reservation)
        {
            return null;
        }

        var seated = Assert.IsType<Seating.Seated>(await Store.SeatAsync(Host, new SeatKey(table.TableId, reservation.Seat, playerId), Ct));
        var session = new Session(playerId, ++_lastLogin, "user" + playerId, "player" + playerId);
        var watch = new RecordingWatch(Time);
        var confirm = new TableAsk<RoomJoin.Joined>();
        var machineWatch = machine ? new RecordingMachineWatch(watch, playerId) : null;
        ISeatWatch told = machineWatch ?? (ISeatWatch)watch;
        Assert.Equal(Delivery.Taken, table.TryPost(new Confirm(reservation.Id, seated.SeatRowId, session, new PlayerBalances(playerId, balance, 1, 0, 0), told, confirm)));
        await table.DrainAsync(_stop.Token);
        var joined = (await AnswerOfAsync(confirm)).Answer;
        return joined is null ? null : new TestSeat(session, joined.Binding, watch, machineWatch);
    }

    public async Task<TestSeat> SitAsync(long playerId, long balance = 1_000_000, TableActor? at = null, bool machine = false) =>
        await TrySitAsync(playerId, balance, at, machine) ?? throw new Xunit.Sdk.XunitException($"Player {playerId} found no place.");

    /// <summary>A room command from the seat's socket.</summary>
    public async Task SayAsync(TestSeat seat, long command, JsonObject? body = null, TableActor? at = null)
    {
        Post(seat, command, body, at);
        await DrainAsync();
    }

    /// <summary>A room command from the seat's socket, left waiting in the table's lane.</summary>
    public Delivery Post(TestSeat seat, long command, JsonObject? body = null, TableActor? at = null)
    {
        body ??= [];
        body["cmd"] = command;

        // As the gateway hands it over: the client's object, decoded from the wire (an integer is a long there).
        var decoded = (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(body))!;
        return (at ?? Table).TryPost(new RoomCommandReceived(seat.Binding, command, decoded));
    }

    public Task ReadyAsync(TestSeat seat) => SayAsync(seat, TableWire.Ready);

    /// <summary>The seat's socket ended: the gateway kills its watch and tells the table.</summary>
    public async Task DetachAsync(TestSeat seat, TableActor? at = null)
    {
        seat.Watch.Cancel();
        (at ?? Table).Post(new BindingDetached(seat.Binding));
        await DrainAsync();
    }

    /// <summary>The watch of the last join back, answered or not: what a join that FAILED was told is read here.</summary>
    public RecordingWatch? LastJoinBack { get; private set; }

    /// <summary>The player comes back on a new socket (a new login). Null when the table has no seat for it.</summary>
    public async Task<TestSeat?> TryRejoinAsync(TestSeat seat, TableActor? at = null)
    {
        var pending = PostRejoin(seat, at);
        await DrainAsync();
        return await JoinedAsync(pending);
    }

    /// <summary>A join back left WAITING in the table's lane, behind whatever waits there already: nothing takes a turn.</summary>
    public PendingJoin PostRejoin(TestSeat seat, TableActor? at = null)
    {
        var session = seat.Session with { LoginId = ++_lastLogin };
        var watch = new RecordingWatch(Time);
        LastJoinBack = watch;
        var ask = new TableAsk<RoomJoin.Joined>();
        Assert.Equal(Delivery.Taken, (at ?? Table).TryPost(new Rejoin(session, watch, ask)));
        return new PendingJoin(session, watch, ask);
    }

    /// <summary>What a table that has taken its turns answered a join back: the seat on its new socket, or null.</summary>
    public async Task<TestSeat?> JoinedAsync(PendingJoin pending) =>
        (await AnswerOfAsync(pending.Ask)).Answer is { } joined ? new TestSeat(pending.Session, joined.Binding, pending.Watch) : null;

    public async Task<TestSeat> RejoinAsync(TestSeat seat, TableActor? at = null) =>
        await TryRejoinAsync(seat, at) ?? throw new Xunit.Sdk.XunitException($"Player {seat.PlayerId} has no seat to come back to.");

    /// <summary>A LeaveRoom from the seat's own socket (or, with <paramref name="unbound"/>, from another socket of the player that is bound to nothing).</summary>
    public async Task<Asked<LeaveAnswer>> LeaveAsync(TestSeat seat, bool unbound = false, TableActor? at = null)
    {
        var ask = PostLeave(seat.Session, unbound ? null : seat.Binding, at);
        await DrainAsync();
        return await AnswerOfAsync(ask);
    }

    /// <summary>A LeaveRoom left WAITING in the table's lane: nothing takes a turn.</summary>
    public TableAsk<LeaveAnswer> PostLeave(Session session, RoomBinding? binding, TableActor? at = null)
    {
        var ask = new TableAsk<LeaveAnswer>();
        Assert.Equal(Delivery.Taken, (at ?? Table).TryPost(new Leave(session, binding, ask)));
        return ask;
    }

    /// <summary>
    /// What a table that has taken its turns said to <paramref name="ask"/>. An asker trusts a table that took its ask up
    /// and waits for the answer without an end; here an ask taken up and never answered is a failure, said at once.
    /// </summary>
    public async Task<Asked<T>> AnswerOfAsync<T>(TableAsk<T> ask)
    {
        var asked = ask.WithinAsync(TimeSpan.Zero, Time, Ct);
        Assert.True(asked.IsCompleted, "The table took the ask up and never answered it: whoever asked would wait for good.");
        return await asked;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _stop.Dispose();
        Meter.Dispose();
        _meters.Dispose();
    }

    /// <summary>The meters of ONE world: gone with it, so that thousands of worlds do not leave thousands of meters behind.</summary>
    private sealed class OwnMeters : System.Diagnostics.Metrics.IMeterFactory
    {
        private readonly List<System.Diagnostics.Metrics.Meter> _meters = [];

        public System.Diagnostics.Metrics.Meter Create(System.Diagnostics.Metrics.MeterOptions options)
        {
            var meter = new System.Diagnostics.Metrics.Meter(options);
            _meters.Add(meter);
            return meter;
        }

        public void Dispose()
        {
            foreach (var meter in _meters)
            {
                meter.Dispose();
            }
        }
    }
}
