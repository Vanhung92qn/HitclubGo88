using System.Collections.Immutable;
using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>How the fake store answers ONE call of a round's money, in place of what the call would really do.</summary>
public enum Scripted
{
    /// <summary>Nothing was applied: the database could not be used.</summary>
    Unavailable,

    /// <summary>Nothing was applied, and the answer says nobody knows (no COMMIT was sent: another attempt holds the key).</summary>
    UnknownNotApplied,

    /// <summary>The call IS applied — and its answer is lost: "unknown", a COMMIT sent.</summary>
    UnknownApplied,

    /// <summary>Refused by the brake: nothing was applied.</summary>
    Invalid,

    /// <summary>The key is held by another intent.</summary>
    Conflict,

    /// <summary>The call throws: it says nothing about its key.</summary>
    Throws,

    /// <summary>The call IS applied, and then throws.</summary>
    AppliedThenThrows,

    /// <summary>The call IS applied — and answers that an EARLIER attempt applied it ("replayed"), though this is the first.</summary>
    AppliedAsAReplay,

    /// <summary>A hold refused "for some seats" that names NO seat: what the contract says cannot be.</summary>
    RefusedNamingNoSeat,
}

/// <summary>One call the fake store took: what, for which round, and the request as it came.</summary>
internal sealed record StoreCall(string What, long RoundId, object? Request);

/// <summary>
/// The card tables' store in memory, for the frame's core (docs/THIET-KE-P6.md §9, P6.4a): <see cref="ITableMoney"/> and
/// <see cref="ISeatRegistry"/> with the outcomes their contract names — idempotent by key, the intent compared, the game's
/// switch and the table read inside the hold, the brakes — over main balances and table stacks it keeps itself. A test
/// scripts single answers (<see cref="Scripted"/>), makes a call wait (<see cref="Gate"/>), and reads what was called.
/// </summary>
/// <remarks>
/// It proves what the table DOES with each outcome. It proves nothing about PostgreSQL: no transaction, no lock, no
/// constraint, no concurrency of two processes is in it (the real store's tests, step P6.2a, and the slice P6.L do that).
/// Of <see cref="ITableSlots"/> it has ONE method, the resolver of rounds in doubt, written as the contract words it; the
/// slots themselves (claim, sweep of earlier epochs, heartbeat) are not faked and throw.
/// </remarks>
/// <param name="time">The database's clock: when a table's row was closed. Without one a table is closed "at the beginning of time".</param>
internal sealed class FakeTableStore(TimeProvider? time = null) : ITableMoney, ISeatRegistry, ITableSlots
{
    private readonly Lock _lock = new();
    private readonly Dictionary<long, Account> _accounts = [];
    private readonly Dictionary<long, TableRow> _tables = [];
    private readonly List<SeatRowState> _seats = [];
    private readonly Dictionary<long, RoundRow> _rounds = [];
    private readonly Dictionary<string, object> _keys = [];
    private readonly Dictionary<long, HoldRefusal> _refusedHolds = [];
    private readonly Dictionary<(long SeatRowId, int Number), object> _buyIns = [];
    private readonly HashSet<long> _deadLogins = [];
    private readonly Dictionary<int, bool> _switches = [];
    private readonly Dictionary<string, Queue<Scripted>> _scripts = [];
    private readonly List<StoreCall> _calls = [];
    private readonly List<(long PlayerId, string Body)> _notices = [];
    private readonly Dictionary<string, int> _arrivals = [];
    private readonly Dictionary<string, int> _registryFaults = [];
    private readonly List<TableReport> _reports = [];
    private long _lastTable = 48_210;
    private long _lastSeatRow = 310_000;
    private long _lastRound = 7_000;
    private long _lastTransaction = 900_000;
    private long _epoch = 1;
    private TaskCompletionSource? _gate;

    /// <summary>Every call taken so far, in order.</summary>
    public IReadOnlyList<StoreCall> Calls
    {
        get
        {
            lock (_lock)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>What the house's rake account received.</summary>
    public long HouseRake { get; private set; }

    /// <summary>The house's capital: what it paid into rounds (Cào Rùa's bonus) takes it below zero, as the ledger's may go.</summary>
    public long HouseCapital { get; private set; }

    /// <summary>
    /// While set, every call of a round's money waits for <see cref="Gate"/>'s release before it does anything — the
    /// database is slow. <see cref="Arrived"/> completes when a call reaches the gate.
    /// </summary>
    public TaskCompletionSource? Gate
    {
        get => _gate;
        set
        {
            Arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _gate = value;
        }
    }

    /// <summary>With <see cref="Gate"/>: only the calls this says yes to wait there (which call, of which round, the how-manieth of its kind).</summary>
    public Func<string, long, int, bool>? GateOnly { get; set; }

    /// <summary>The rows a settlement answers, in place of the ones it wrote: a store that lies about what it settled.</summary>
    public Func<ImmutableArray<SettledSeat>, ImmutableArray<SettledSeat>>? SettledRowsAs { get; set; }

    /// <summary>Completes when a call reaches the <see cref="Gate"/> set last.</summary>
    public TaskCompletionSource Arrived { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Until a call stands at the gate — with a bound: a table that never makes the call a test waits for is a failure
    /// of that test, said in seconds, not a run that never ends.
    /// </summary>
    public async Task ArrivedAsync()
    {
        try
        {
            await Arrived.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        }
        catch (TimeoutException)
        {
            throw new Xunit.Sdk.XunitException("The call the test waits for never reached the store: the table did not make it.");
        }
    }

    /// <summary>Draws of round ids answered "unavailable" from now on.</summary>
    public bool RoundIdsUnavailable { get; set; }

    /// <summary>Drawing round ids THROWS this: what the contract says never happens, for a loop that must say so when it does.</summary>
    public Exception? RoundIdsThrow { get; set; }

    /// <summary>Every statement of the seat registry answered "unavailable" from now on.</summary>
    public bool RegistryUnavailable { get; set; }

    /// <summary>
    /// The next <paramref name="times"/> calls of ONE statement of the seat registry — "open table", "seat", "end seat",
    /// "close table", "standing", "report" — get no answer; the statement is NOT applied. Every other statement answers
    /// as ever.
    /// </summary>
    public void RegistryFails(string what, int times = 1)
    {
        lock (_lock)
        {
            _registryFaults[what] = _registryFaults.GetValueOrDefault(what) + times;
        }
    }

    /// <summary>The reports recorded, in order (one that was recorded twice is here twice).</summary>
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

    /// <summary>The statement gets no answer now: every statement while the registry is away, or one a test named.</summary>
    private bool Unanswered(string what)
    {
        if (RegistryUnavailable)
        {
            return true;
        }

        if (_registryFaults.GetValueOrDefault(what) is not (> 0 and var left))
        {
            return false;
        }

        _registryFaults[what] = left - 1;
        return true;
    }

    /// <summary>How the next <see cref="ISeatRegistry.SeatAsync"/> answers, in place of doing it; "unknown" WRITES the row and loses the answer.</summary>
    public Seating? NextSeating { get; set; }

    /// <summary>While set, every <see cref="ISeatRegistry.SeatAsync"/> waits for its release before it does anything: the INSERT is slow.</summary>
    public TaskCompletionSource? SeatGate { get; set; }

    /// <summary>Completes when a seating reaches <see cref="SeatGate"/>.</summary>
    public TaskCompletionSource SeatArrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>How the next <see cref="ISeatRegistry.OpenTableAsync"/> answers, in place of doing it.</summary>
    public TableOpening? NextOpening { get; set; }

    /// <summary>While set, every <see cref="ISeatRegistry.OpenTableAsync"/> waits for its release before it does anything: the table's row is slow to write.</summary>
    public TaskCompletionSource? OpenGate { get; set; }

    public IReadOnlyList<(long PlayerId, string Body)> Notices => _notices;

    public void Script(string what, params Scripted[] answers)
    {
        lock (_lock)
        {
            if (!_scripts.TryGetValue(what, out var queue))
            {
                _scripts[what] = queue = new Queue<Scripted>();
            }

            foreach (var answer in answers)
            {
                queue.Enqueue(answer);
            }
        }
    }

    public void Fund(long playerId, long main, long stack = 0)
    {
        lock (_lock)
        {
            _accounts[playerId] = new Account(main, stack, Sequence: 1);
        }
    }

    public long MainOf(long playerId) => _accounts[playerId].Main;

    public long StackOf(long playerId) => _accounts[playerId].Stack;

    /// <summary>Every coin the store knows of: players' main balances and table stacks, the house's rake and its capital.</summary>
    public long Total => _accounts.Values.Sum(account => account.Main + account.Stack) + HouseRake + HouseCapital;

    public void SetMain(long playerId, long main) => _accounts[playerId] = _accounts[playerId] with { Main = main, Sequence = _accounts[playerId].Sequence + 1 };

    public void SetStack(long playerId, long stack) => _accounts[playerId] = _accounts[playerId] with { Stack = stack };

    public void SetSwitch(int gameId, bool open) => _switches[gameId] = open;

    /// <summary>The games of the TABLE STACK (V050: <c>card_game.money_model = 2</c>): at their tables a sitting ends with its cash-out.</summary>
    public HashSet<int> StackGames { get; } = [];

    public void EndLogin(long loginId) => _deadLogins.Add(loginId);

    /// <summary>The slot's epoch moves on: every claim of an earlier epoch is fenced from now.</summary>
    public void Fence() => _epoch++;

    public long OpenTable(SlotClaim claim, int gameId, long stake, int seats)
    {
        lock (_lock)
        {
            var id = ++_lastTable;
            _tables[id] = new TableRow(gameId, stake, seats, claim.Slot, claim.Epoch, Open: true, ClosedAt: 0);
            return id;
        }
    }

    /// <summary>The round is as if its hold had never been applied: no row, no key, every stack of it back where it was.</summary>
    public void Forget(long roundId)
    {
        lock (_lock)
        {
            var round = _rounds[roundId];
            foreach (var seat in round.Seats)
            {
                var account = _accounts[seat.PlayerId];
                _accounts[seat.PlayerId] = account with { Stack = account.Stack - round.Hold, Main = account.Main + round.Hold };
            }

            _rounds.Remove(roundId);
            _keys.Remove($"tx:card-hold:{roundId}");
        }
    }

    public bool TableIsOpen(long tableId) => _tables[tableId].Open;

    public CardRoundStatus? StatusOf(long roundId) => _rounds.TryGetValue(roundId, out var round) ? round.Status : null;

    public VoidReason? VoidReasonOf(long roundId) => _rounds[roundId].Reason;

    /// <summary>The rake's base a settled round was written with: what its settlement SAID, never a number worked out from its nets.</summary>
    public long? CollectedOf(long roundId) => _rounds[roundId].Collected;

    /// <summary>The rounds the store has, in the order they were held.</summary>
    public IReadOnlyList<long> Rounds => [.. _rounds.Keys.Order()];

    public bool HasOpenSeat(long playerId) => _seats.Any(seat => seat.Key.PlayerId == playerId && seat.Open);

    /// <summary>The sittings of the table stack whose end cashed their chips out, and how many, in order.</summary>
    public List<(long SeatRowId, long Amount)> CashedOut { get; } = [];

    public int OpenSeats => _seats.Count(seat => seat.Open);

    /// <summary>Every OPEN seat row: its id, and where it sits.</summary>
    public IReadOnlyList<(long Id, SeatKey Key)> OpenRows
    {
        get
        {
            lock (_lock)
            {
                return [.. _seats.Where(seat => seat.Open).Select(seat => (seat.Id, seat.Key))];
            }
        }
    }

    /// <summary>Every table the store has a row of, open or closed.</summary>
    public IReadOnlyList<long> TableIds
    {
        get
        {
            lock (_lock)
            {
                return [.. _tables.Keys.Order()];
            }
        }
    }

    // ---- ITableMoney

    public Task<StoreAnswer<RoundIdBlock>> DrawRoundIdsAsync(int count, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("ids", 0, count));
            if (RoundIdsThrow is { } fault)
            {
                throw fault;
            }

            if (RoundIdsUnavailable)
            {
                return Task.FromResult<StoreAnswer<RoundIdBlock>>(new StoreAnswer<RoundIdBlock>.Unavailable());
            }

            var first = _lastRound + 1;
            _lastRound += count;
            return Task.FromResult<StoreAnswer<RoundIdBlock>>(new StoreAnswer<RoundIdBlock>.Done(new RoundIdBlock(first, count)));
        }
    }

    public async Task<MoneyOutcome<BoughtIn, BuyInRefusal>> BuyInAsync(BuyInRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Amount <= 0 || request.Number < 0 || request.Least <= 0 || request.Most < request.Least)
        {
            throw new ArgumentException("A buy-in of nothing, of a negative number, or with limits that cannot be.", nameof(request));
        }

        await AtTheGateAsync("buy-in", request.SeatRowId);
        lock (_lock)
        {
            _calls.Add(new StoreCall("buy-in", request.SeatRowId, request));
            return Answered<BoughtIn, BuyInRefusal>("buy-in", () => BuyIn(request));
        }
    }

    /// <summary>
    /// T1 as the contract words it (docs/THIET-KE-VI-BAN.md): (sitting, number) is answered ONCE — applied, or refused and
    /// remembered —; the switch, the table, the sitting, no round of the player playing or quarantined, then the numbers.
    /// </summary>
    private MoneyOutcome<BoughtIn, BuyInRefusal> BuyIn(BuyInRequest request)
    {
        var key = (request.SeatRowId, request.Number);
        if (_buyIns.TryGetValue(key, out var answered))
        {
            // Answered once, for good, with its intent: the same buy-in reads its answer; another under the number conflicts.
            return answered switch
            {
                (BuyInRequest first, BuyInRefusal refused) when first == request => new MoneyOutcome<BoughtIn, BuyInRefusal>.Refused(refused),
                BuyInRequest first when first == request => new MoneyOutcome<BoughtIn, BuyInRefusal>.Applied(
                    new BoughtIn(_accounts[request.PlayerId].Stack, _accounts[request.PlayerId].Main), Replayed: true, TransactionId: 0),
                _ => new MoneyOutcome<BoughtIn, BuyInRefusal>.Conflict(AppliedTransactionId: 0),
            };
        }

        var account = _accounts[request.PlayerId];
        BuyInRefusal? why = !_switches.GetValueOrDefault(request.GameId, true) ? BuyInRefusal.GameClosed
            : request.Host.Epoch != _epoch || !_tables.TryGetValue(request.TableId, out var table) || !table.Open ? BuyInRefusal.TableNotOpen
            : !_seats.Any(row => row.Id == request.SeatRowId && row.Open && row.Key == new SeatKey(request.TableId, request.Seat, request.PlayerId)) ? BuyInRefusal.SittingNotOpen
            : HeldByARound(request.PlayerId) ? BuyInRefusal.InRound
            : account.Stack == 0 && request.Amount < request.Least ? BuyInRefusal.BelowLeast
            : account.Stack + request.Amount > request.Most ? BuyInRefusal.AboveMost
            : account.Main < request.Amount ? BuyInRefusal.CannotCover
            : null;
        if (why is { } refusal)
        {
            _buyIns[key] = (request, refusal);
            return new MoneyOutcome<BoughtIn, BuyInRefusal>.Refused(refusal);
        }

        _accounts[request.PlayerId] = account = account with { Main = account.Main - request.Amount, Stack = account.Stack + request.Amount, Sequence = account.Sequence + 1 };
        _buyIns[key] = request;
        return new MoneyOutcome<BoughtIn, BuyInRefusal>.Applied(new BoughtIn(account.Stack, account.Main), Replayed: false, ++_lastTransaction);
    }

    /// <summary>B2: a round playing or quarantined holds the player's chips.</summary>
    private bool HeldByARound(long playerId) =>
        _rounds.Values.Any(round => round.Status is CardRoundStatus.Playing or CardRoundStatus.Quarantined && round.Seats.Any(seat => seat.PlayerId == playerId));

    public async Task<MoneyOutcome<HeldRound, HoldRefusal>> HoldAsync(HoldRequest request, CancellationToken cancellationToken)
    {
        // What the contract says throws: an argument that cannot be.
        ArgumentNullException.ThrowIfNull(request);
        if (request.Hold <= 0 || request.Hold < request.Stake || request.Seats.Length < 2
            || request.Seats.Select(seat => seat.Seat).Distinct().Count() != request.Seats.Length
            || request.Seats.Select(seat => seat.PlayerId).Distinct().Count() != request.Seats.Length)
        {
            throw new ArgumentException("A hold of nothing, of one seat, or of a seat or a player twice.", nameof(request));
        }

        await AtTheGateAsync("hold", request.RoundId);
        lock (_lock)
        {
            _calls.Add(new StoreCall("hold", request.RoundId, request));
            return Answered<HeldRound, HoldRefusal>("hold", () => Hold(request));
        }
    }

    public async Task<MoneyOutcome<SettledRound, SettleRefusal>> SettleAsync(SettleRequest request, CancellationToken cancellationToken)
    {
        await AtTheGateAsync("settle", request.RoundId);
        lock (_lock)
        {
            _calls.Add(new StoreCall("settle", request.RoundId, request));
            return Answered<SettledRound, SettleRefusal>("settle", () => Settle(request));
        }
    }

    public async Task<MoneyOutcome<VoidedRound, VoidRefusal>> VoidAsync(long roundId, VoidReason reason, string notice, CancellationToken cancellationToken)
    {
        await AtTheGateAsync("void", roundId);
        lock (_lock)
        {
            _calls.Add(new StoreCall("void", roundId, (reason, notice)));
            return Answered<VoidedRound, VoidRefusal>("void", () => Void(roundId, reason, notice));
        }
    }

    public async Task<StoreAnswer<CardRoundStatus>> QuarantineAsync(long roundId, string notice, CancellationToken cancellationToken)
    {
        await AtTheGateAsync("quarantine", roundId);
        lock (_lock)
        {
            _calls.Add(new StoreCall("quarantine", roundId, notice));
            if (_scripts.TryGetValue("quarantine", out var script) && script.TryDequeue(out _))
            {
                return new StoreAnswer<CardRoundStatus>.Unavailable();
            }

            var round = _rounds[roundId];
            if (round.Status == CardRoundStatus.Playing)
            {
                _rounds[roundId] = round = round with { Status = CardRoundStatus.Quarantined };
                CloseRow(round.TableId);
                foreach (var seat in round.Seats)
                {
                    _notices.Add((seat.PlayerId, notice));
                    EndSeat(new SeatKey(round.TableId, seat.Seat, seat.PlayerId));
                }
            }

            return new StoreAnswer<CardRoundStatus>.Done(round.Status);
        }
    }

    // ---- ITableSlots: the resolver of rounds in doubt, and nothing else

    /// <summary>The resolver's statement answers "unavailable" from now on.</summary>
    public bool SlotsUnavailable { get; set; }

    public Task<StoreAnswer<DoubtSweep>> SweepRoundsInDoubtAsync(TimeSpan closedFor, string voidedNotice, string quarantinedNotice, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("sweep doubt", 0, closedFor));
            if (SlotsUnavailable)
            {
                return Task.FromResult<StoreAnswer<DoubtSweep>>(new StoreAnswer<DoubtSweep>.Unavailable());
            }

            var voided = 0;
            var quarantined = 0;
            foreach (var roundId in InDoubt(closedFor))
            {
                // One ledger transaction each, under the void's own key: a round the void finds settled stays settled.
                switch (Void(roundId, VoidReason.TableFault, voidedNotice))
                {
                    case MoneyOutcome<VoidedRound, VoidRefusal>.Applied:
                        voided++;
                        break;
                    case MoneyOutcome<VoidedRound, VoidRefusal>.Invalid:
                    case MoneyOutcome<VoidedRound, VoidRefusal>.Conflict:
                        // Invalid, or its key applied by another intent: no void can ever answer for the round.
                        var round = _rounds[roundId];
                        _rounds[roundId] = round with { Status = CardRoundStatus.Quarantined };
                        foreach (var seat in round.Seats)
                        {
                            _notices.Add((seat.PlayerId, quarantinedNotice));
                            EndSeat(new SeatKey(round.TableId, seat.Seat, seat.PlayerId));
                        }

                        quarantined++;
                        break;
                    default:
                        break;
                }
            }

            return Task.FromResult<StoreAnswer<DoubtSweep>>(new StoreAnswer<DoubtSweep>.Done(new DoubtSweep(voided, quarantined, InDoubt(closedFor).Count)));
        }
    }

    public Task<StoreAnswer<SlotClaimed>> ClaimAsync(int slot, Guid incarnation, CancellationToken cancellationToken) => throw NotFaked();

    public Task<StoreAnswer<SlotSweep>> SweepEarlierEpochsAsync(int slot, long epoch, SweepNotices notices, CancellationToken cancellationToken) => throw NotFaked();

    public Task<StoreAnswer<bool>> MarkSweptAsync(int slot, long epoch, CancellationToken cancellationToken) => throw NotFaked();

    public Task<StoreAnswer<StackSweep>> CashOutStrandedAsync(CancellationToken cancellationToken) => throw NotFaked();

    public Task<StoreAnswer<SlotBeat>> BeatAsync(SlotClaim claim, CancellationToken cancellationToken) => throw NotFaked();

    public Task<StoreAnswer<bool>> MarkStoppedAsync(SlotClaim claim, CancellationToken cancellationToken) => throw NotFaked();

    public Task<StoreAnswer<bool>> ReleaseAsync(SlotClaim claim, CancellationToken cancellationToken) => throw NotFaked();

    public Task<StoreAnswer<TableServing>> ReadServingAsync(CancellationToken cancellationToken) => throw NotFaked();

    private static NotSupportedException NotFaked() => new("The slots are not faked: the real store's tests (P6.2a) and the slice P6.L prove them.");

    /// <summary>
    /// The contract's predicate, and nothing looser: a round that is playing while its table's row is closed and has been
    /// for at least <paramref name="closedFor"/> on the database's clock.
    /// </summary>
    private List<long> InDoubt(TimeSpan closedFor) =>
        [.. _rounds
            .Where(round => round.Value.Status == CardRoundStatus.Playing
                && _tables[round.Value.TableId] is { Open: false } table
                && (time is null || time.GetElapsedTime(table.ClosedAt, time.GetTimestamp()) >= closedFor))
            .Select(round => round.Key)
            .Order()];

    // ---- ISeatRegistry

    public async Task<TableOpening> OpenTableAsync(SlotClaim claim, int gameId, long stake, int seats, CancellationToken cancellationToken)
    {
        if (OpenGate is { } gate)
        {
            await gate.Task;
        }

        return await Opening(claim, gameId, stake, seats);
    }

    private Task<TableOpening> Opening(SlotClaim claim, int gameId, long stake, int seats)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("open table", 0, (gameId, stake, seats)));
            if (NextOpening is { } scripted)
            {
                NextOpening = null;
                return Task.FromResult(scripted);
            }

            if (Unanswered("open table"))
            {
                return Task.FromResult<TableOpening>(new TableOpening.Unavailable());
            }

            return Task.FromResult<TableOpening>(claim.Epoch != _epoch ? new TableOpening.Fenced() : new TableOpening.Opened(OpenTable(claim, gameId, stake, seats)));
        }
    }

    public async Task<Seating> SeatAsync(SlotClaim claim, SeatKey seat, CancellationToken cancellationToken)
    {
        if (SeatGate is { } gate)
        {
            SeatArrived.TrySetResult();
            await gate.Task;
        }

        return await Seat(claim, seat);
    }

    private Task<Seating> Seat(SlotClaim claim, SeatKey seat)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("seat", 0, seat));
            var scripted = NextSeating;
            NextSeating = null;
            if (scripted is not null and not Seating.Unknown)
            {
                return Task.FromResult(scripted);
            }

            if (Unanswered("seat"))
            {
                return Task.FromResult<Seating>(new Seating.Unavailable());
            }

            if (claim.Epoch != _epoch || !_tables.TryGetValue(seat.TableId, out var table) || !table.Open)
            {
                return Task.FromResult<Seating>(new Seating.TableNotOpen());
            }

            if (_seats.Any(row => row.Open && row.Key.PlayerId == seat.PlayerId))
            {
                return Task.FromResult<Seating>(new Seating.SeatedElsewhere());
            }

            if (_seats.Any(row => row.Open && row.Key.TableId == seat.TableId && row.Key.Seat == seat.Seat))
            {
                return Task.FromResult<Seating>(new Seating.PlaceTaken());
            }

            var row = new SeatRowState(++_lastSeatRow, seat) { Open = true };
            _seats.Add(row);
            return Task.FromResult<Seating>(scripted ?? new Seating.Seated(row.Id));
        }
    }

    public Task<StoreAnswer<bool>> EndSeatAsync(long seatRowId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("end seat", 0, seatRowId));
            if (Unanswered("end seat"))
            {
                return Task.FromResult<StoreAnswer<bool>>(new StoreAnswer<bool>.Unavailable());
            }

            // Exactly that row, if it is still open: whoever sits at its place by now is not touched.
            var row = _seats.FirstOrDefault(seat => seat.Id == seatRowId && seat.Open);
            if (row is not null)
            {
                row.Open = false;

                // A sitting of the table stack ends with its cash-out (T4) — unless a round still holds its chips.
                if (StackGames.Contains(_tables[row.Key.TableId].GameId) && !HeldByARound(row.Key.PlayerId) && _accounts[row.Key.PlayerId] is { Stack: > 0 } account)
                {
                    _accounts[row.Key.PlayerId] = account with { Main = account.Main + account.Stack, Stack = 0, Sequence = account.Sequence + 1 };
                    CashedOut.Add((seatRowId, account.Stack));
                }
            }

            return Task.FromResult<StoreAnswer<bool>>(new StoreAnswer<bool>.Done(row is not null));
        }
    }

    public Task<StoreAnswer<bool>> CloseTableAsync(long tableId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("close table", 0, tableId));
            if (Unanswered("close table"))
            {
                return Task.FromResult<StoreAnswer<bool>>(new StoreAnswer<bool>.Unavailable());
            }

            return Task.FromResult<StoreAnswer<bool>>(new StoreAnswer<bool>.Done(CloseRow(tableId)));
        }
    }

    public Task<StoreAnswer<long>> RecordReportAsync(TableReport report, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("report", report.RoundId ?? 0, report));
            if (Unanswered("report"))
            {
                return Task.FromResult<StoreAnswer<long>>(new StoreAnswer<long>.Unavailable());
            }

            _reports.Add(report);
            return Task.FromResult<StoreAnswer<long>>(new StoreAnswer<long>.Done(_reports.Count));
        }
    }

    public Task<StoreAnswer<PlayerStanding>> ReadStandingAsync(long playerId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("standing", 0, playerId));
            if (Unanswered("standing"))
            {
                return Task.FromResult<StoreAnswer<PlayerStanding>>(new StoreAnswer<PlayerStanding>.Unavailable());
            }

            var account = _accounts[playerId];
            var row = _seats.FirstOrDefault(seat => seat.Open && seat.Key.PlayerId == playerId);
            var seat = row is null ? null : Row(row);
            return Task.FromResult<StoreAnswer<PlayerStanding>>(new StoreAnswer<PlayerStanding>.Done(
                new PlayerStanding(new PlayerBalances(playerId, account.Main, account.Sequence, Safe: 0, SafeSeq: 0), account.Stack, seat, [])));
        }
    }

    public Task<StoreAnswer<int>> MarkNoticesShownAsync(ImmutableArray<long> noticeIds, CancellationToken cancellationToken) =>
        Task.FromResult<StoreAnswer<int>>(new StoreAnswer<int>.Done(noticeIds.Length));

    public Task<StoreAnswer<ImmutableArray<TableCount>>> ReadTablesAsync(int gameId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _calls.Add(new StoreCall("tables", 0, gameId));
            return Task.FromResult<StoreAnswer<ImmutableArray<TableCount>>>(new StoreAnswer<ImmutableArray<TableCount>>.Done([
                .. _tables
                    .Where(table => table.Value.Open && table.Value.GameId == gameId)
                    .OrderBy(table => table.Value.Stake)
                    .ThenBy(table => table.Key)
                    .Select(table => new TableCount(table.Key, table.Value.Stake, table.Value.Seats, table.Value.Slot, _seats.Count(seat => seat.Open && seat.Key.TableId == table.Key))),
            ]));
        }
    }

    public Task<StoreAnswer<ImmutableArray<PoolCount>>> ReadPoolsAsync(int gameId, CancellationToken cancellationToken) =>
        Task.FromResult<StoreAnswer<ImmutableArray<PoolCount>>>(new StoreAnswer<ImmutableArray<PoolCount>>.Done([]));

    /// <summary>A seat row as a test wants it to exist, whatever memory says: the garbage a death between the row and its confirmation leaves.</summary>
    /// <returns>The id of the row.</returns>
    public long LeaveRow(SeatKey key)
    {
        lock (_lock)
        {
            var row = new SeatRowState(++_lastSeatRow, key) { Open = true };
            _seats.Add(row);
            return row.Id;
        }
    }

    /// <summary>The place and the player of a seat row, open or ended: what a test names a sitting by when it reads what was handed over.</summary>
    public SeatKey KeyOf(long seatRowId)
    {
        lock (_lock)
        {
            return _seats.Single(seat => seat.Id == seatRowId).Key;
        }
    }

    /// <summary>The id of the OPEN row at that place for that player, or null.</summary>
    public long? OpenRowOf(SeatKey key)
    {
        lock (_lock)
        {
            return _seats.FirstOrDefault(seat => seat.Open && seat.Key == key)?.Id;
        }
    }

    private SeatRow Row(SeatRowState row)
    {
        var table = _tables[row.Key.TableId];
        return new SeatRow(row.Id, row.Key, table.GameId, table.Stake, table.Seats, table.Slot, table.Epoch);
    }

    private bool EndSeat(SeatKey key)
    {
        var row = _seats.FirstOrDefault(seat => seat.Open && seat.Key == key);
        if (row is null)
        {
            return false;
        }

        row.Open = false;
        return true;
    }

    private async Task AtTheGateAsync(string what, long roundId)
    {
        int nth;
        lock (_lock)
        {
            nth = _arrivals[what] = _arrivals.GetValueOrDefault(what) + 1;
        }

        if (Gate is { } gate && (GateOnly is null || GateOnly(what, roundId, nth)))
        {
            Arrived.TrySetResult();
            await gate.Task;
        }
    }

    /// <summary>A table's row goes from open to closed, at the database's time. False when it was closed already.</summary>
    private bool CloseRow(long tableId)
    {
        var row = _tables[tableId];
        if (!row.Open)
        {
            return false;
        }

        _tables[tableId] = row with { Open = false, ClosedAt = time?.GetTimestamp() ?? 0 };
        return true;
    }

    /// <summary>One call of a round's money: the scripted answer if a test wrote one for it, or what the call really does.</summary>
    private MoneyOutcome<TDone, TRefusal> Answered<TDone, TRefusal>(string what, Func<MoneyOutcome<TDone, TRefusal>> real)
    {
        if (!_scripts.TryGetValue(what, out var script) || !script.TryDequeue(out var scripted))
        {
            return real();
        }

        switch (scripted)
        {
            case Scripted.Unavailable:
                return new MoneyOutcome<TDone, TRefusal>.Unavailable();
            case Scripted.UnknownNotApplied:
                return new MoneyOutcome<TDone, TRefusal>.Unknown(UnknownOutcomeCause.KeyHeldByAnotherAttempt);
            case Scripted.UnknownApplied:
                real();
                return new MoneyOutcome<TDone, TRefusal>.Unknown(UnknownOutcomeCause.CommitUnanswered);
            case Scripted.Invalid:
                return new MoneyOutcome<TDone, TRefusal>.Invalid("scripted by the test");
            case Scripted.Conflict:
                return new MoneyOutcome<TDone, TRefusal>.Conflict(AppliedTransactionId: 13);
            case Scripted.AppliedThenThrows:
                real();
                throw new InvalidOperationException("The store threw after it applied the call (scripted by the test).");
            case Scripted.AppliedAsAReplay:
                return real() is MoneyOutcome<TDone, TRefusal>.Applied applied ? applied with { Replayed = true } : throw new InvalidOperationException("The call was not applied.");
            case Scripted.RefusedNamingNoSeat when typeof(TRefusal) == typeof(HoldRefusal):
                return new MoneyOutcome<TDone, TRefusal>.Refused((TRefusal)(object)new HoldRefusal.Seats([], []));
            default:
                throw new InvalidOperationException("The store threw (scripted by the test).");
        }
    }

    private MoneyOutcome<HeldRound, HoldRefusal> Hold(HoldRequest request)
    {
        var key = $"tx:card-hold:{request.RoundId}";
        if (_keys.TryGetValue(key, out var applied))
        {
            var first = (HoldRequest)applied;
            return Same(first, request)
                ? new MoneyOutcome<HeldRound, HoldRefusal>.Applied(new HeldRound(_rounds[request.RoundId].FundsAtHold), Replayed: true, _rounds[request.RoundId].HoldTransaction)
                : new MoneyOutcome<HeldRound, HoldRefusal>.Conflict(_rounds[request.RoundId].HoldTransaction);
        }

        // A REFUSAL IS REMEMBERED FOR ITS KEY (the contract's words on HoldAsync): the id is spent, and every attempt of
        // it — whenever its bytes arrive, whether or not the reason still holds — reads that same refusal.
        if (_refusedHolds.TryGetValue(request.RoundId, out var spent))
        {
            return new MoneyOutcome<HeldRound, HoldRefusal>.Refused(spent);
        }

        if (!_switches.GetValueOrDefault(request.GameId, true))
        {
            return Refuse(request, new HoldRefusal.GameClosed());
        }

        if (request.Host.Epoch != _epoch || !_tables.TryGetValue(request.TableId, out var table) || !table.Open || table.Epoch != request.Host.Epoch)
        {
            return Refuse(request, new HoldRefusal.TableNotOpen());
        }

        var stack = request.Model == CardMoneyModel.TableStack;
        var refused = ImmutableArray.CreateBuilder<SeatHoldRefusal>();
        foreach (var seat in request.Seats)
        {
            var account = _accounts[seat.PlayerId];
            if (!_seats.Any(row => row.Open && row.Key == new SeatKey(request.TableId, seat.Seat, seat.PlayerId)))
            {
                refused.Add(new SeatHoldRefusal(seat.Seat, SeatHoldFault.NoOpenSeat));
            }
            else if (_deadLogins.Contains(seat.LoginId))
            {
                refused.Add(new SeatHoldRefusal(seat.Seat, SeatHoldFault.LoginNotLive));
            }
            else if (stack && HeldByARound(seat.PlayerId))
            {
                refused.Add(new SeatHoldRefusal(seat.Seat, SeatHoldFault.StrandedStack));
            }
            else if (stack ? account.Stack < request.Hold : account.Stack != 0)
            {
                refused.Add(new SeatHoldRefusal(seat.Seat, stack ? SeatHoldFault.CannotCover : SeatHoldFault.StrandedStack));
            }
            else if (!stack && account.Main < request.Hold)
            {
                refused.Add(new SeatHoldRefusal(seat.Seat, SeatHoldFault.CannotCover));
            }
        }

        if (refused.Count > 0)
        {
            return Refuse(request, new HoldRefusal.Seats(refused.ToImmutable(), [.. request.Seats.Select(seat => new SeatFunds(seat.Seat, seat.PlayerId, _accounts[seat.PlayerId].Main, _accounts[seat.PlayerId].Stack))]));
        }

        if (_rounds.Values.Any(round => round.TableId == request.TableId && round.Status == CardRoundStatus.Playing))
        {
            return new MoneyOutcome<HeldRound, HoldRefusal>.Invalid("a second live round at the table");
        }

        // The table stack's deal moves no coin: each seat holds its chips, the round's hold is the largest of them.
        foreach (var seat in stack ? [] : request.Seats)
        {
            var account = _accounts[seat.PlayerId];
            _accounts[seat.PlayerId] = account with { Main = account.Main - request.Hold, Stack = account.Stack + request.Hold, Sequence = account.Sequence + 1 };
        }

        ImmutableArray<SeatFunds> funds = [.. request.Seats.Select(seat => new SeatFunds(seat.Seat, seat.PlayerId, _accounts[seat.PlayerId].Main, _accounts[seat.PlayerId].Stack))];
        var transaction = stack ? 0 : ++_lastTransaction;
        _keys[key] = request;
        _rounds[request.RoundId] = new RoundRow(request.TableId, request.Host.Epoch, stack ? funds.Max(seat => seat.Chips) : request.Hold, request.RakeBasisPoints, request.Seats, CardRoundStatus.Playing, funds, transaction)
        {
            Model = request.Model,
        };
        return new MoneyOutcome<HeldRound, HoldRefusal>.Applied(new HeldRound(funds), Replayed: false, transaction);
    }

    /// <summary>A hold refused: no money, no round — and the refusal recorded under the round's id, for good.</summary>
    private MoneyOutcome<HeldRound, HoldRefusal>.Refused Refuse(HoldRequest request, HoldRefusal why)
    {
        _refusedHolds[request.RoundId] = why;
        return new MoneyOutcome<HeldRound, HoldRefusal>.Refused(why);
    }

    private MoneyOutcome<SettledRound, SettleRefusal> Settle(SettleRequest request)
    {
        var key = $"tx:card-settle:{request.RoundId}";
        if (_keys.TryGetValue(key, out var applied))
        {
            var first = (SettleRequest)applied;
            // All of the request is its intent (the record by its content): the host's claim and the record's format too.
            return first.Host == request.Host && first.RecordFormat == request.RecordFormat
                && first.Seats.SequenceEqual(request.Seats) && first.Collected == request.Collected && first.Rake == request.Rake && first.Record.Span.SequenceEqual(request.Record.Span)
                ? new MoneyOutcome<SettledRound, SettleRefusal>.Applied(new SettledRound(_rounds[request.RoundId].Settled), Replayed: true, _rounds[request.RoundId].EndTransaction)
                : new MoneyOutcome<SettledRound, SettleRefusal>.Conflict(_rounds[request.RoundId].EndTransaction);
        }

        if (!_rounds.TryGetValue(request.RoundId, out var round))
        {
            return new MoneyOutcome<SettledRound, SettleRefusal>.Refused(SettleRefusal.NoSuchRound);
        }

        if (round.Status != CardRoundStatus.Playing)
        {
            return new MoneyOutcome<SettledRound, SettleRefusal>.Refused(round.Status == CardRoundStatus.Voided ? SettleRefusal.RoundVoided : SettleRefusal.RoundQuarantined);
        }

        if (request.Host.Epoch != _epoch || request.Host.Epoch != round.Epoch)
        {
            return new MoneyOutcome<SettledRound, SettleRefusal>.Refused(SettleRefusal.Fenced);
        }

        if (round.Model == CardMoneyModel.TableStack)
        {
            return SettleStacks(request, round, key);
        }

        if (!request.Seats.Select(seat => seat.Seat).Order().SequenceEqual(round.Seats.Select(seat => seat.Seat).Order())
            || request.HousePaid < 0
            || request.Seats.Sum(seat => seat.Net) + request.Rake != request.HousePaid
            || request.Seats.Sum(seat => seat.Rake) != request.Rake
            || request.Seats.Any(seat => seat.Net < -round.Hold || seat.Rake < 0)
            || round.Seats.Any(seat => _accounts[seat.PlayerId].Stack < round.Hold)

            // The rake's base is what the request SAYS — never worked out from the nets — within what the other seats
            // hold; and the house takes no more of it than the rate the round's hold recorded.
            || request.Collected < 0 || request.Collected > (round.Seats.Length - 1) * round.Hold
            || request.Rake > (long)((Int128)request.Collected * round.RakeBasisPoints / 10_000))
        {
            return new MoneyOutcome<SettledRound, SettleRefusal>.Invalid("the settlement's brake");
        }

        var settled = ImmutableArray.CreateBuilder<SettledSeat>();
        foreach (var seat in round.Seats.OrderBy(seat => seat.Seat))
        {
            var result = request.Seats.Single(row => row.Seat == seat.Seat);
            var account = _accounts[seat.PlayerId];

            // As the ledger posts: no entry on the main account of a seat that lost exactly its hold — its history stays
            // where the hold left it (the contract's words on SettledSeat).
            _accounts[seat.PlayerId] = account = account with
            {
                Stack = account.Stack - round.Hold,
                Main = account.Main + round.Hold + result.Net,
                Sequence = account.Sequence + (round.Hold + result.Net == 0 ? 0 : 1),
            };
            settled.Add(new SettledSeat(seat.Seat, seat.PlayerId, result.Net, result.Rake, account.Main, Chips: 0));
        }

        HouseRake += request.Rake;
        HouseCapital -= request.HousePaid;
        var transaction = ++_lastTransaction;
        _keys[key] = request;
        _rounds[request.RoundId] = round with { Status = CardRoundStatus.Settled, Settled = settled.ToImmutable(), EndTransaction = transaction, Collected = request.Collected };
        return new MoneyOutcome<SettledRound, SettleRefusal>.Applied(new SettledRound(SettledRowsAs?.Invoke(settled.ToImmutable()) ?? settled.ToImmutable()), Replayed: false, transaction);
    }

    /// <summary>
    /// T3 as the contract words it: between the stacks — each EXACTLY its chips at the deal (B3), no net below −those
    /// chips, Σ = 0, the rake's base within Σ chips − the least — and each seat's chips after it.
    /// </summary>
    private MoneyOutcome<SettledRound, SettleRefusal> SettleStacks(SettleRequest request, RoundRow round, string key)
    {
        var chips = round.FundsAtHold.ToDictionary(seat => seat.Seat, seat => seat.Chips);
        if (!request.Seats.Select(seat => seat.Seat).Order().SequenceEqual(round.Seats.Select(seat => seat.Seat).Order())
            || request.HousePaid != 0
            || request.Seats.Sum(seat => seat.Net) + request.Rake != 0
            || request.Seats.Sum(seat => seat.Rake) != request.Rake
            || request.Seats.Any(seat => seat.Net < -chips[seat.Seat] || seat.Rake < 0)
            || round.Seats.Any(seat => _accounts[seat.PlayerId].Stack != chips[seat.Seat])
            || request.Collected < 0 || request.Collected > chips.Values.Sum() - chips.Values.Min()
            || request.Rake > (long)((Int128)request.Collected * round.RakeBasisPoints / 10_000))
        {
            return new MoneyOutcome<SettledRound, SettleRefusal>.Invalid("the settlement's brake");
        }

        var settled = ImmutableArray.CreateBuilder<SettledSeat>();
        foreach (var seat in round.Seats.OrderBy(seat => seat.Seat))
        {
            var result = request.Seats.Single(row => row.Seat == seat.Seat);
            var account = _accounts[seat.PlayerId];
            _accounts[seat.PlayerId] = account = account with { Stack = account.Stack + result.Net };
            settled.Add(new SettledSeat(seat.Seat, seat.PlayerId, result.Net, result.Rake, account.Main, account.Stack));
        }

        HouseRake += request.Rake;
        var transaction = request.Rake == 0 && request.Seats.All(seat => seat.Net == 0) ? 0 : ++_lastTransaction;
        _keys[key] = request;
        _rounds[request.RoundId] = round with { Status = CardRoundStatus.Settled, Settled = settled.ToImmutable(), EndTransaction = transaction, Collected = request.Collected };
        return new MoneyOutcome<SettledRound, SettleRefusal>.Applied(new SettledRound(SettledRowsAs?.Invoke(settled.ToImmutable()) ?? settled.ToImmutable()), Replayed: false, transaction);
    }

    /// <summary>The key of the round's void is applied by ANOTHER intent: no void of that round can ever answer for it.</summary>
    public void VoidKeyTakenByAnother(long roundId)
    {
        lock (_lock)
        {
            _keys[$"tx:card-void:{roundId}"] = "another intent";
        }
    }

    private MoneyOutcome<VoidedRound, VoidRefusal> Void(long roundId, VoidReason reason, string notice)
    {
        var key = $"tx:card-void:{roundId}";
        if (_keys.TryGetValue(key, out var applied) && applied is not long)
        {
            return new MoneyOutcome<VoidedRound, VoidRefusal>.Conflict(AppliedTransactionId: 13);
        }

        if (_keys.ContainsKey(key))
        {
            return new MoneyOutcome<VoidedRound, VoidRefusal>.Applied(
                new VoidedRound([.. _rounds[roundId].Seats.Select(seat => new SeatFunds(seat.Seat, seat.PlayerId, _accounts[seat.PlayerId].Main, _accounts[seat.PlayerId].Stack))]), Replayed: true, _rounds[roundId].EndTransaction);
        }

        if (!_rounds.TryGetValue(roundId, out var round))
        {
            return new MoneyOutcome<VoidedRound, VoidRefusal>.Refused(VoidRefusal.NoSuchRound);
        }

        if (round.Status != CardRoundStatus.Playing)
        {
            return new MoneyOutcome<VoidedRound, VoidRefusal>.Refused(round.Status == CardRoundStatus.Settled ? VoidRefusal.RoundSettled : VoidRefusal.RoundQuarantined);
        }

        if (round.Model == CardMoneyModel.TableStack)
        {
            // No coin moved under it: nothing to give back, every seat keeps its chips — and reads so, whatever the words brought.
            _keys[key] = roundId;
            _rounds[roundId] = round with { Status = CardRoundStatus.Voided, Reason = reason, EndTransaction = 0 };
            foreach (var seat in round.Seats)
            {
                _notices.Add((seat.PlayerId, TableNotices.RoundVoidedChipsKept));
            }

            return new MoneyOutcome<VoidedRound, VoidRefusal>.Applied(
                new VoidedRound([.. round.Seats.Select(seat => new SeatFunds(seat.Seat, seat.PlayerId, _accounts[seat.PlayerId].Main, _accounts[seat.PlayerId].Stack))]), Replayed: false, 0);
        }

        if (round.Seats.Any(seat => _accounts[seat.PlayerId].Stack < round.Hold))
        {
            return new MoneyOutcome<VoidedRound, VoidRefusal>.Invalid("the void's brake");
        }

        var funds = ImmutableArray.CreateBuilder<SeatFunds>();
        foreach (var seat in round.Seats)
        {
            var account = _accounts[seat.PlayerId];
            _accounts[seat.PlayerId] = account = account with { Stack = account.Stack - round.Hold, Main = account.Main + round.Hold, Sequence = account.Sequence + 1 };
            funds.Add(new SeatFunds(seat.Seat, seat.PlayerId, account.Main, account.Stack));
            _notices.Add((seat.PlayerId, notice));
        }

        var transaction = ++_lastTransaction;
        _keys[key] = roundId;
        _rounds[roundId] = round with { Status = CardRoundStatus.Voided, Reason = reason, EndTransaction = transaction };
        return new MoneyOutcome<VoidedRound, VoidRefusal>.Applied(new VoidedRound(funds.ToImmutable()), Replayed: false, transaction);
    }

    private static bool Same(HoldRequest first, HoldRequest again) =>
        first with { Seats = [] } == again with { Seats = [] } && first.Seats.SequenceEqual(again.Seats);

    private sealed record Account(long Main, long Stack, long Sequence);

    /// <param name="ClosedAt">On the database's clock, when the row went from open to closed.</param>
    private sealed record TableRow(int GameId, long Stake, int Seats, int Slot, long Epoch, bool Open, long ClosedAt);

    private sealed class SeatRowState(long id, SeatKey key)
    {
        /// <summary>The row's own id: the sitting.</summary>
        public long Id { get; } = id;

        public SeatKey Key { get; } = key;

        public bool Open { get; set; }
    }

    private sealed record RoundRow(
        long TableId,
        long Epoch,
        long Hold,
        int RakeBasisPoints,
        ImmutableArray<HeldSeat> Seats,
        CardRoundStatus Status,
        ImmutableArray<SeatFunds> FundsAtHold,
        long HoldTransaction)
    {
        public CardMoneyModel Model { get; init; } = CardMoneyModel.HoldPerRound;

        public ImmutableArray<SettledSeat> Settled { get; init; }

        public long EndTransaction { get; init; }

        public long? Collected { get; init; }

        public VoidReason? Reason { get; init; }
    }
}
