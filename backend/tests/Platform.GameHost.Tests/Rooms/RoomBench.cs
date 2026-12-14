using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.IO.Pipelines;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.CardBots;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// The frame's core of ONE host with its loops running — the directory, the rooms, the clock, the pool of round ids —
/// over the fake store and a clock the test moves, with the frame's two toy games: they give ONE command number two
/// meanings (<see cref="LowCardPays.Show"/>, <see cref="TakeTurns.Take"/>). What the gateway's tests put behind a socket.
/// </summary>
internal sealed class TableBench : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly BenchMeters _meters = new();

    /// <param name="games">The games of the bench's tables: the two toy games, unless a test brings its own.</param>
    public TableBench(StagedClock clock, IReadOnlyList<ITableGame>? games = null)
    {
        Clock = clock;
        Store = new FakeTableStore(clock);
        Book = new StandingBook(Store);
        Writes = new RecordingWrites(Store);
        var tableClock = new TableClock(clock);
        Ids = new RoundIdPool(Store, RetryJitter.None, clock, Log);
        Metrics = new TableMetrics(_meters);
        Meter = new MeterRecorder(Metrics.Meter);
        var services = new TableServices(Store, Ids, tableClock, new ScriptedRandom(7, 3, 11, 5), Writes, RetryJitter.None, clock, TablePolicy.Default, Metrics, Log)
        {
            Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
            ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
        };
        Directory = new TableDirectory(TableWorld.Host, games ?? [new LowCardPays(), new TakeTurns()], services);
        // The admin's game bans as a test gives them (gate G2): asked at each sit, through the property, so a host's reader can be given later.
        Rooms = new TableRooms(Directory, Book, Writes, ReadySlots.Contains, clock, TablePolicy.Default, Metrics, Log, (player, game) => GameRefusal?.Invoke(player, game));
        _ = tableClock.RunAsync(_stop.Token);
        _ = Ids.RunAsync(_stop.Token);
    }

    public StagedClock Clock { get; }

    /// <summary>What the bench's sit asks of the admin's game bans (gate G2): nobody banned unless a test says.</summary>
    public Func<long, int, string?>? GameRefusal { get; set; }

    public FakeTableStore Store { get; }

    /// <summary>The seat registry as the gateway and the rooms read it: the store's, with notices and a count of what was asked.</summary>
    public StandingBook Book { get; }

    public RecordingWrites Writes { get; }

    public RecordingLogger Log { get; } = new();

    public TableMetrics Metrics { get; }

    public MeterRecorder Meter { get; }

    public TableDirectory Directory { get; }

    public TableRooms Rooms { get; }

    public RoundIdPool Ids { get; }

    /// <summary>The OTHER table servers' slots that are ready: where a seat row of another slot is sent back to.</summary>
    public HashSet<int> ReadySlots { get; } = [];

    /// <summary>The pool of round ids is full: a table can be dealt.</summary>
    public Task ReadyAsync() => StagedClock.InRealTimeAsync(() => Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled.");

    /// <summary>Until no table has a message waiting or in hand: what reached the tables has been handled.</summary>
    public Task QuietAsync() => StagedClock.InRealTimeAsync(
        () => Directory.Count == 0 || Enumerable.Range(48_000, 400).Select(id => Directory.Find(id)).All(table => table is null || table.Idle),
        () => "The tables never came to rest.");

    /// <summary>The number a stake tile of the lobby stands for: any table of that game, at its first stake, of that size.</summary>
    public static long Pool(int gameId, int seats = 2, bool createNew = false) => new PoolNumber(gameId, 0, seats, createNew).Encode();

    public async ValueTask DisposeAsync()
    {
        Directory.Dispose();
        await _stop.CancelAsync();
        _stop.Dispose();
        Meter.Dispose();
        _meters.Dispose();
    }

    private sealed class BenchMeters : System.Diagnostics.Metrics.IMeterFactory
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

/// <summary>
/// The seat registry of seam 1 as the fake store answers it, with what the fake leaves out and a gateway test needs:
/// notices a player has not read (the fake store's standing never carries any), and a look at every read.
/// </summary>
internal sealed class StandingBook(FakeTableStore store) : ISeatRegistry
{
    private readonly Lock _lock = new();
    private readonly Dictionary<long, List<PlayerNotice>> _notices = [];
    private readonly List<long> _standings = [];
    private readonly List<ImmutableArray<long>> _marked = [];
    private long _lastNotice = 77_000;
    private int _unavailable;
    private int _reading;
    private int _poolReads;

    /// <summary>The players whose standing was read, in order.</summary>
    public IReadOnlyList<long> Standings
    {
        get
        {
            lock (_lock)
            {
                return [.. _standings];
            }
        }
    }

    /// <summary>Each call that marked notices shown, with the ids it named.</summary>
    public IReadOnlyList<ImmutableArray<long>> Marked
    {
        get
        {
            lock (_lock)
            {
                return [.. _marked];
            }
        }
    }

    /// <summary>Called inside every read of a standing and every seat row ended: a test looks at the database door from in there.</summary>
    public Action<string>? Inside { get; set; }

    /// <summary>The next reads of a standing answer "unavailable", this many times.</summary>
    public void FailStandings(int times) => Volatile.Write(ref _unavailable, times);

    /// <summary>
    /// While set, a read of a standing does not answer before this task has ended — or before its caller gives it up: a
    /// store that hangs, and honours the token it was given.
    /// </summary>
    public Task? Hold { get; set; }

    /// <summary>
    /// With <see cref="Hold"/>: the read does not come back when its caller gives it up either — a statement on a
    /// connection that died without a reset.
    /// </summary>
    public bool Deaf { get; set; }

    /// <summary>While set, a read of a standing throws this: a store with a fault of its own.</summary>
    public Exception? Throw { get; set; }

    /// <summary>While set, marking notices shown throws this.</summary>
    public Exception? ThrowAtMarks { get; set; }

    /// <summary>Reads of a standing in flight now.</summary>
    public int Reading => Volatile.Read(ref _reading);

    /// <summary>What a read of a game's pools answers, when set (the fake store answers none); null: no answer.</summary>
    public Func<int, ImmutableArray<PoolCount>?>? Pools { get; set; }

    /// <summary>Reads of a game's pools so far.</summary>
    public int PoolReads => Volatile.Read(ref _poolReads);

    /// <summary>Words <paramref name="playerId"/> must read: its id.</summary>
    public long Notify(long playerId, string body)
    {
        lock (_lock)
        {
            if (!_notices.TryGetValue(playerId, out var waiting))
            {
                _notices[playerId] = waiting = [];
            }

            waiting.Add(new PlayerNotice(++_lastNotice, body));
            return _lastNotice;
        }
    }

    public async Task<StoreAnswer<PlayerStanding>> ReadStandingAsync(long playerId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _standings.Add(playerId);
        }

        Inside?.Invoke("standing");
        if (Throw is { } fault)
        {
            throw fault;
        }

        if (Hold is { } held)
        {
            Interlocked.Increment(ref _reading);
            try
            {
                await (Deaf ? held : held.WaitAsync(cancellationToken));
            }
            finally
            {
                Interlocked.Decrement(ref _reading);
            }
        }

        if (Volatile.Read(ref _unavailable) > 0 && Interlocked.Decrement(ref _unavailable) >= 0)
        {
            return new StoreAnswer<PlayerStanding>.Unavailable();
        }

        if (await store.ReadStandingAsync(playerId, cancellationToken) is not StoreAnswer<PlayerStanding>.Done { Value: var standing })
        {
            return new StoreAnswer<PlayerStanding>.Unavailable();
        }

        lock (_lock)
        {
            return new StoreAnswer<PlayerStanding>.Done(standing with { Notices = _notices.TryGetValue(playerId, out var waiting) ? [.. waiting] : [] });
        }
    }

    public Task<StoreAnswer<int>> MarkNoticesShownAsync(ImmutableArray<long> noticeIds, CancellationToken cancellationToken)
    {
        if (ThrowAtMarks is { } fault)
        {
            throw fault;
        }

        lock (_lock)
        {
            _marked.Add(noticeIds);
            var marked = _notices.Values.Sum(waiting => waiting.RemoveAll(notice => noticeIds.Contains(notice.Id)));
            return Task.FromResult<StoreAnswer<int>>(new StoreAnswer<int>.Done(marked));
        }
    }

    public Task<StoreAnswer<bool>> EndSeatAsync(long seatRowId, CancellationToken cancellationToken)
    {
        Inside?.Invoke("end seat");
        return store.EndSeatAsync(seatRowId, cancellationToken);
    }

    public Task<TableOpening> OpenTableAsync(SlotClaim claim, int gameId, long stake, int seats, CancellationToken cancellationToken) =>
        store.OpenTableAsync(claim, gameId, stake, seats, cancellationToken);

    public Task<Seating> SeatAsync(SlotClaim claim, SeatKey seat, CancellationToken cancellationToken) => store.SeatAsync(claim, seat, cancellationToken);

    public Task<StoreAnswer<bool>> CloseTableAsync(long tableId, CancellationToken cancellationToken) => store.CloseTableAsync(tableId, cancellationToken);

    public Task<StoreAnswer<long>> RecordReportAsync(TableReport report, CancellationToken cancellationToken) => store.RecordReportAsync(report, cancellationToken);

    public Task<StoreAnswer<ImmutableArray<TableCount>>> ReadTablesAsync(int gameId, CancellationToken cancellationToken) =>
        store.ReadTablesAsync(gameId, cancellationToken);

    public Task<StoreAnswer<ImmutableArray<PoolCount>>> ReadPoolsAsync(int gameId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _poolReads);
        if (Pools is not { } scripted)
        {
            return store.ReadPoolsAsync(gameId, cancellationToken);
        }

        return Task.FromResult<StoreAnswer<ImmutableArray<PoolCount>>>(scripted(gameId) is { } pools
            ? new StoreAnswer<ImmutableArray<PoolCount>>.Done(pools)
            : new StoreAnswer<ImmutableArray<PoolCount>>.Unavailable());
    }
}

/// <summary>
/// The tables of a host as a test scripts them (<see cref="ITableRooms"/>): it answers a join, a leave and a login as the
/// test says, keeps every call, and hands the test the watches the gateway made — so that a test can tell a socket what
/// no table of the frame would ever tell it.
/// </summary>
internal sealed class ScriptedRooms : ITableRooms
{
    /// <summary>
    /// The commands of the game every scripted table plays: "ready" and one move, both waited for in order and with the
    /// frame's own budgets — and a chat line, which may be dropped while the socket's work queue is busy, with a budget
    /// as large as that queue: what the queue does with a line is seen without the budget in its way.
    /// </summary>
    public static readonly RoomCommandTable Commands = new(
        GameId: 91,
        new Dictionary<long, RoomCommand>
        {
            [TableWire.Ready] = new(TableWire.Ready, QueueClass.Ordered, TableCommands.ReadyBudget),
            [900] = new(900, QueueClass.Ordered, TableCommands.MoveBudget),
            [TableWire.Chat] = new(TableWire.Chat, QueueClass.Droppable, new RequestBudget("scripted.chat", Burst: 16, TimeSpan.FromSeconds(2), PerPlayer: true)),
        }.ToFrozenDictionary());

    private long _lastTable = 3_000;

    public ConcurrentQueue<RoomJoinRequest> Joins { get; } = new();

    public ConcurrentQueue<RoomLeaveRequest> Leaves { get; } = new();

    public ConcurrentQueue<RoomBookRequest> Bookings { get; } = new();

    public ConcurrentQueue<(long PlayerId, long RoomId)> Unbooked { get; } = new();

    public ConcurrentQueue<(RoomBinding Binding, long Command, JsonObject Body)> Told { get; } = new();

    public ConcurrentQueue<RoomBinding> DetachedBindings { get; } = new();

    public ConcurrentQueue<PlayerStanding> Standings { get; } = new();

    /// <summary>Every binding this script handed out with a "joined", in order.</summary>
    public ConcurrentQueue<RoomBinding> Bound { get; } = new();

    /// <summary>What a join is answered; by default it is accepted at a table of its own (a pool) or at the table it named.</summary>
    public Func<RoomJoinRequest, CancellationToken, ValueTask<RoomJoin>>? OnJoin { get; set; }

    public Func<RoomLeaveRequest, CancellationToken, ValueTask<RoomLeave>> OnLeave { get; set; } = (_, _) => ValueTask.FromResult(RoomLeave.Left);

    /// <summary>What a booking is answered; by default it is refused, as by a host whose tables do not buy in.</summary>
    public Func<RoomBookRequest, CancellationToken, ValueTask<RoomBooking>> OnBook { get; set; } =
        (_, _) => ValueTask.FromResult<RoomBooking>(new RoomBooking.Refused(TableWords.TableGone));

    public Func<PlayerStanding, TableLastRoom?> OnLastRoom { get; set; } = _ => null;

    public Func<long, long, bool> OnIsSeatedAt { get; set; } = (_, _) => false;

    /// <summary>The synchronization context and the task scheduler each join was called under.</summary>
    public ConcurrentQueue<(SynchronizationContext? Context, TaskScheduler Scheduler)> CalledUnder { get; } = new();

    /// <summary>A "joined" for <paramref name="request"/>: a new binding of its player at <paramref name="tableId"/>, as a table would make it.</summary>
    public RoomJoin.Joined Accept(RoomJoinRequest request, long? tableId = null, int seat = 0, long? playerId = null)
    {
        var binding = new RoomBinding(tableId ?? (request.RoomId < TableWire.FirstPoolNumber ? request.RoomId : Interlocked.Increment(ref _lastTable)), seat, playerId ?? request.Session.PlayerId);
        Bound.Enqueue(binding);
        return new RoomJoin.Joined(binding, Commands);
    }

    public ValueTask<TableLastRoom?> LastRoomAsync(PlayerStanding standing, CancellationToken cancellationToken)
    {
        Standings.Enqueue(standing);
        return ValueTask.FromResult(OnLastRoom(standing));
    }

    public ValueTask<RoomJoin> JoinAsync(RoomJoinRequest request, CancellationToken cancellationToken)
    {
        Joins.Enqueue(request);
        CalledUnder.Enqueue((SynchronizationContext.Current, TaskScheduler.Current));
        return OnJoin is { } scripted ? scripted(request, cancellationToken) : ValueTask.FromResult<RoomJoin>(Accept(request));
    }

    public ValueTask<RoomLeave> LeaveAsync(RoomLeaveRequest request, CancellationToken cancellationToken)
    {
        Leaves.Enqueue(request);
        return OnLeave(request, cancellationToken);
    }

    public ValueTask<RoomBooking> BookAsync(RoomBookRequest request, CancellationToken cancellationToken)
    {
        Bookings.Enqueue(request);
        return OnBook(request, cancellationToken);
    }

    public void Unbook(long playerId, long roomId) => Unbooked.Enqueue((playerId, roomId));

    public void Command(RoomBinding binding, long command, JsonObject body) => Told.Enqueue((binding, command, body));

    public bool IsSeatedAt(long playerId, long tableId) => OnIsSeatedAt(playerId, tableId);

    public void Detached(RoomBinding binding) => DetachedBindings.Enqueue(binding);
}

/// <summary>
/// The slots and the games' switches as the lobby reads them (<see cref="ITableSlots.ReadServingAsync"/>), as a test sets
/// them: by default this host's slot 1 marked serving, held and swept under epoch 1 (<see cref="TableWorld.Host"/>), its
/// heartbeat just sent — as after the first <c>tables-switch</c> of a deployment —, slot 2 nobody's, every game of the
/// tests open. Nothing else of the slots is served here.
/// </summary>
internal sealed class ScriptedServing : ITableSlots
{
    private int _reads;

    public ImmutableArray<SlotRow> Slots { get; set; } =
        [Slot(1, SlotState.Serving, epoch: 1, held: true, swept: true), Slot(2, SlotState.Stopped, epoch: 0, held: false, swept: false)];

    public ImmutableArray<GameSwitch> Games { get; set; } =
        [new GameSwitch(LowCardPays.Id, Open: true), new GameSwitch(TakeTurns.Id, Open: true), new GameSwitch(1, Open: true)];

    /// <summary>The read gives no answer.</summary>
    public bool Unavailable { get; set; }

    public int Reads => Volatile.Read(ref _reads);

    /// <param name="heartbeat">How old its last heartbeat is; by default just sent when held, never otherwise.</param>
    public static SlotRow Slot(int slot, SlotState state, long epoch, bool held, bool swept, int openTables = 0, TimeSpan? heartbeat = null) =>
        new(slot, state, epoch, held, swept, heartbeat ?? (held ? TimeSpan.Zero : TimeSpan.MaxValue), openTables);

    public Task<StoreAnswer<TableServing>> ReadServingAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        return Task.FromResult<StoreAnswer<TableServing>>(Unavailable
            ? new StoreAnswer<TableServing>.Unavailable()
            : new StoreAnswer<TableServing>.Done(new TableServing(Slots, Games)));
    }

    public Task<StoreAnswer<SlotClaimed>> ClaimAsync(int slot, Guid incarnation, CancellationToken cancellationToken) => throw NotServed();

    public Task<StoreAnswer<SlotSweep>> SweepEarlierEpochsAsync(int slot, long epoch, SweepNotices notices, CancellationToken cancellationToken) => throw NotServed();

    public Task<StoreAnswer<DoubtSweep>> SweepRoundsInDoubtAsync(TimeSpan closedFor, string voidedNotice, string quarantinedNotice, CancellationToken cancellationToken) =>
        throw NotServed();

    public Task<StoreAnswer<bool>> MarkSweptAsync(int slot, long epoch, CancellationToken cancellationToken) => throw NotServed();

    public Task<StoreAnswer<StackSweep>> CashOutStrandedAsync(CancellationToken cancellationToken) => throw NotServed();

    public Task<StoreAnswer<SlotBeat>> BeatAsync(SlotClaim claim, CancellationToken cancellationToken) => throw NotServed();

    public Task<StoreAnswer<bool>> MarkStoppedAsync(SlotClaim claim, CancellationToken cancellationToken) => throw NotServed();

    public Task<StoreAnswer<bool>> ReleaseAsync(SlotClaim claim, CancellationToken cancellationToken) => throw NotServed();

    private static NotSupportedException NotServed() => new("The lobby reads the slots; it claims, sweeps and beats nothing.");
}

/// <summary>The table host's door as a test sets it: one answer for every slot, and a count of how often it was asked.</summary>
internal sealed class ScriptedDoor : ITableDoor
{
    private int _answer = (int)SlotPathAnswer.Serve;
    private int _asked;

    public SlotPathAnswer Answer
    {
        get => (SlotPathAnswer)Volatile.Read(ref _answer);
        set => Volatile.Write(ref _answer, (int)value);
    }

    public int Asked => Volatile.Read(ref _asked);

    public ConcurrentQueue<int> Slots { get; } = new();

    public SlotPathAnswer AnswerFor(int slot)
    {
        Interlocked.Increment(ref _asked);
        Slots.Enqueue(slot);
        return Answer;
    }
}

/// <summary>
/// The identity service of these tests: the signature <c>sg_&lt;player&gt;</c> is player's login <c>9000 + player</c>, and
/// <c>sg_&lt;player&gt;_&lt;login&gt;</c> another login of that player. A login a test ended is refused, with its reason.
/// </summary>
internal sealed class RoomIdentity : IIdentityService
{
    private int _authentications;
    private int _handles;

    public ConcurrentDictionary<long, LoginEnd> Ended { get; } = new();

    /// <summary>Signatures looked up so far: each is one read of the database.</summary>
    public int Authentications => Volatile.Read(ref _authentications);

    /// <summary>The verified numbers (stored form) a socket's session carries, as the identity service reads them at each LogIn.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<long, string> Phones { get; } = new();

    /// <summary>The players' emails (V492), read at each socket LogIn as the numbers are.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<long, string> Emails { get; } = new();

    /// <summary>Handles checked at a socket's opening so far.</summary>
    public int Handles => Volatile.Read(ref _handles);

    public static string Signature(long playerId, long? loginId = null) => loginId is { } login ? $"sg_{playerId}_{login}" : $"sg_{playerId}";

    public static long LoginOf(long playerId) => 9_000 + playerId;

    public static Session SessionOf(long playerId, long? loginId = null) => new(playerId, loginId ?? LoginOf(playerId), "user" + playerId, "player" + playerId);

    public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _authentications);
        return Task.FromResult(Read(signature) is { } session && !Ended.ContainsKey(session.LoginId)
            ? session with { Phone = Phones.GetValueOrDefault(session.PlayerId), Email = Emails.GetValueOrDefault(session.PlayerId) }
            : null);
    }

    public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) =>
        Task.FromResult(Read(signature) is { } session ? Ended.GetValueOrDefault(session.LoginId, LoginEnd.None) : LoginEnd.Unknown);

    public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<long, LoginEnd>>(loginIds.Distinct().ToDictionary(id => id, id => Ended.GetValueOrDefault(id, LoginEnd.None)));

    public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => Task.FromResult(loginIds.Count);

    public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _handles);
        return Task.FromResult(true);
    }

    public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

    private static Session? Read(string signature)
    {
        var parts = signature.Split('_');
        if (parts.Length is not (2 or 3) || parts[0] != "sg" || !long.TryParse(parts[1], out var playerId))
        {
            return null;
        }

        return parts.Length == 2 ? SessionOf(playerId) : long.TryParse(parts[2], out var loginId) ? SessionOf(playerId, loginId) : null;
    }
}

/// <summary>The ledger's balances as the lobby's balance reader asks them: the fake store's main balances, and how often they were read.</summary>
internal sealed class RoomLedger(FakeTableStore store) : ILedgerAccounts
{
    private int _reads;
    private long _sequence = 100;

    /// <summary>Balance reads so far: a LogIn that reads its player's standing with the tables makes none.</summary>
    public int Reads => Volatile.Read(ref _reads);

    public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        return Task.FromResult<IReadOnlyList<PlayerBalances>>(
            [.. playerIds.Order().Select(id => new PlayerBalances(id, store.MainOf(id), Interlocked.Increment(ref _sequence), Safe: 0, SafeSeq: 0))]);
    }

    public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

/// <summary>The cluster bus of a host under test: the test delivers its events.</summary>
internal sealed class RoomBus : IClusterBus
{
    private readonly ConcurrentQueue<IClusterSubscriber> _subscribers = new();

    public void Publish(ClusterEvent clusterEvent) => throw new NotSupportedException("The game host tells the cluster nothing here.");

    public Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The game host tells the cluster nothing here.");

    public IDisposable Subscribe(IClusterSubscriber handler)
    {
        _subscribers.Enqueue(handler);
        return new Unsubscribed();
    }

    /// <summary>As the bus would: to each subscriber in turn, returning once they all handled it.</summary>
    public async Task DeliverAsync(ClusterEvent clusterEvent)
    {
        foreach (var subscriber in _subscribers)
        {
            await subscriber.OnEventAsync(clusterEvent, TestContext.Current.CancellationToken);
        }
    }

    private sealed class Unsubscribed : IDisposable
    {
        public void Dispose()
        {
        }
    }
}

/// <summary>The lines a host or a session wrote, for what a test cannot see from the client's side.</summary>
internal sealed class RoomLogs : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<(LogLevel Level, string Text)> _lines = new();

    public IReadOnlyList<string> AtLevel(LogLevel level) => [.. _lines.Where(line => line.Level == level).Select(line => line.Text)];

    /// <summary>The Error lines, in order.</summary>
    public IReadOnlyList<string> Errors => [.. _lines.Where(line => line.Level >= LogLevel.Error).Select(line => line.Text)];

    public int Count(Func<string, bool> matches) => _lines.Count(line => matches(line.Text));

    public ILogger CreateLogger(string categoryName) => this;

    public void Dispose()
    {
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _lines.Enqueue((logLevel, formatter(state, exception)));
    }
}

/// <summary>The frames a client of the card-game socket sends, as the real client writes them (GamePlayManager.ts:94-102, 221-227, 329-360).</summary>
internal static class ClientFrames
{
    public static JsonArray LogIn(string zone, string signature) =>
        [1, zone, "", "", new JsonObject { ["info"] = """{"username":"x"}""", ["signature"] = signature, ["pid"] = 4, ["subi"] = true }];

    public static JsonArray LogOut(string zone) => [2, zone];

    public static JsonArray Join(long roomId) => [3, TableWire.Zone, roomId, ""];

    public static JsonArray Leave(long roomId) => [4, TableWire.Zone, roomId];

    public static JsonArray Room(long roomId, long command, JsonObject? body = null)
    {
        body ??= [];
        body["cmd"] = command;
        return [5, TableWire.Zone, roomId, body];
    }

    public static JsonArray Ping(long id) => [7, TableWire.Zone, id, 0];

    /// <summary>One frame a table tells, in both codecs, as the frame's audience encodes it.</summary>
    public static WireFrame Wire(JsonArray frame) => new(WireCodec.EncodeMessagePack(frame), WireCodec.EncodeJson(frame), (long)frame[0]!);

    /// <summary>A frame of a scripted table that carries one number: <c>[5, {cmd, n}]</c>.</summary>
    public static WireFrame Told(long command, long number) => Wire([TableWire.ExtensionResponse, new JsonObject { ["cmd"] = command, ["n"] = number }]);
}

/// <summary>
/// The client's end of one socket: what it sends, and EVERYTHING it was sent — decoded, and byte for byte. One codec for
/// its whole life, as the real client: MessagePack in binary frames, or JSON in text frames.
/// </summary>
internal sealed class RoomClient(WebSocket socket, bool json, long playerId) : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly List<JsonArray> _seen = [];
    private readonly List<byte[]> _bytes = [];

    public WebSocket Socket { get; } = socket;

    public bool Json { get; } = json;

    public long PlayerId { get; } = playerId;

    public string Uid => TableWire.Uid(PlayerId);

    /// <summary>Every frame read off the socket so far, in order.</summary>
    public IReadOnlyList<JsonArray> Seen => _seen;

    /// <summary>The bytes of every frame read off the socket so far, in order.</summary>
    public IReadOnlyList<byte[]> SeenBytes => _bytes;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Task SendAsync(JsonArray frame) => Json
        ? Socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, true, Ct)
        : Socket.SendAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary, true, Ct);

    /// <summary>The next frame, in the client's own codec — any other frame type fails here.</summary>
    public async Task<JsonArray> NextAsync()
    {
        var (type, bytes) = await ReadAsync();
        Assert.True(
            type == (Json ? WebSocketMessageType.Text : WebSocketMessageType.Binary),
            $"Expected a {(Json ? "text" : "binary")} frame, got {type} (close {Socket.CloseStatus}: {Socket.CloseStatusDescription}).");
        var frame = Assert.IsType<JsonArray>(Json ? WireCodec.DecodeJson(bytes, maxNodes: 4_096) : WireCodec.DecodeMessagePack(bytes, maxNodes: 4_096));
        _seen.Add(frame);
        _bytes.Add(bytes);
        return frame;
    }

    /// <summary>The next frame, which must be an extension frame of <paramref name="command"/>: its body.</summary>
    public async Task<JsonObject> NextAsync(long command)
    {
        var frame = await NextAsync();
        Assert.True(CommandOf(frame) == command, $"Expected cmd {command}, got {frame.ToJsonString()}.");
        return (JsonObject)frame[1]!;
    }

    /// <summary>
    /// Everything the socket's WORK loop had queued for this client by now: a LogOut of a zone nobody logged in is sent
    /// behind it, and its answer read — the work loop handles one frame at a time, so whatever it sent before comes first.
    /// (A ping proves nothing: the read loop answers it, ahead of the work loop.)
    /// </summary>
    public async Task<IReadOnlyList<JsonArray>> FlushAsync()
    {
        await SendAsync(ClientFrames.LogOut("MiniGame"));
        var before = _seen.Count;
        while (true)
        {
            var frame = await NextAsync();
            if (frame.ToJsonString() == "[2,true,0]")
            {
                _seen.RemoveAt(_seen.Count - 1);
                _bytes.RemoveAt(_bytes.Count - 1);
                return [.. _seen.Skip(before)];
            }
        }
    }

    /// <summary>The socket's close, as the server sent it: its status and reason. Frames read on the way are kept in <see cref="Seen"/>.</summary>
    public async Task<(WebSocketCloseStatus? Status, string? Reason)> ClosedAsync()
    {
        while (true)
        {
            var (type, bytes) = await ReadAsync();
            if (type == WebSocketMessageType.Close)
            {
                return (Socket.CloseStatus, Socket.CloseStatusDescription);
            }

            _seen.Add(Assert.IsType<JsonArray>(Json ? WireCodec.DecodeJson(bytes, maxNodes: 4_096) : WireCodec.DecodeMessagePack(bytes, maxNodes: 4_096)));
            _bytes.Add(bytes);
        }
    }

    /// <summary>The bodies of the extension frames of <paramref name="command"/> read so far, in order.</summary>
    public IReadOnlyList<JsonObject> Of(long command) => [.. _seen.Where(frame => CommandOf(frame) == command).Select(frame => (JsonObject)frame[1]!)];

    /// <summary>The frames of response type <paramref name="type"/> read so far (3: JoinRoom's answers, 4: LeaveRoom's and the server's own).</summary>
    public IReadOnlyList<JsonArray> OfType(long type) => [.. _seen.Where(frame => (long)frame[0]! == type)];

    /// <summary>What was read so far, as a line: each extension frame by its command, each other frame by its type in brackets.</summary>
    public string Trail => string.Join(' ', _seen.Select(frame => CommandOf(frame) is { } command ? command.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"[{frame[0]}]"));

    public static long? CommandOf(JsonArray frame) =>
        (long)frame[0]! == TableWire.ExtensionResponse && frame.Count > 1 && frame[1] is JsonObject body && FrameValues.TryInteger(body["cmd"], out var command) ? command : null;

    public void Dispose()
    {
        Socket.Abort();
        Socket.Dispose();
    }

    private async Task<(WebSocketMessageType Type, byte[] Bytes)> ReadAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Patience);
        var buffer = new byte[64 * 1024];
        var length = 0;
        while (true)
        {
            var result = await Socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
            length += result.Count;
            if (result.EndOfMessage || result.MessageType == WebSocketMessageType.Close)
            {
                return (result.MessageType, buffer[..length]);
            }
        }
    }
}

/// <summary>Two ends of one WebSocket in memory: what a session built without a host serves, and what its client holds.</summary>
internal static class SocketPair
{
    public static (WebSocket Server, WebSocket Client) Create()
    {
        var toServer = new Pipe();
        var toClient = new Pipe();
        var server = WebSocket.CreateFromStream(
            new TwoWay(toServer.Reader.AsStream(), toClient.Writer.AsStream()), new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.Zero });
        var client = WebSocket.CreateFromStream(
            new TwoWay(toClient.Reader.AsStream(), toServer.Writer.AsStream()), new WebSocketCreationOptions { IsServer = false, KeepAliveInterval = TimeSpan.Zero });
        return (server, client);
    }

    /// <summary>A stream that reads from one pipe and writes to another.</summary>
    private sealed class TwoWay(Stream incoming, Stream outgoing) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => outgoing.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => outgoing.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => incoming.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => incoming.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            incoming.ReadAsync(buffer, offset, count, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => outgoing.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => outgoing.WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            outgoing.WriteAsync(buffer, offset, count, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                incoming.Dispose();
                outgoing.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
