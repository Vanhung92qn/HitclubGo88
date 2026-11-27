using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

/// <summary>What a host holds once its slot is swept: its claim, its tables, and the rooms its sockets reach them through.</summary>
internal sealed record ServedTables(SlotClaim Claim, TableDirectory Directory, TableRooms Rooms);

/// <summary>
/// THE HOST OF ONE TABLE-SERVER SLOT (docs/THIET-KE-P6.md §4.4, §5.16): it claims its slot, sweeps what the slot's
/// earlier epochs left, opens its door, keeps its heartbeat, runs what its tables need to live — their clock, their round
/// ids, the registry writer, the games' switches as the host reads them, the resolver of rounds in doubt — takes new
/// seats only while its slot SERVES, retires when the slot is told to, and closes its tables when the host stops.
/// </summary>
/// <remarks>
/// <para><b>One slot a colour</b> (§4.4: blue holds slot 1, green slot 2). A deploy never has the new colour claim the
/// slot of the old one: the new colour claims and sweeps its OWN slot, the operator's switch (<c>worker
/// tables-switch</c>) makes it serve and the old one retire, and the old colour plays its rounds out.</para>
/// <para><b>Nobody is served before the slot is swept.</b> In this order, each step sent again until the database
/// answers: a slot HELD BY A LIVE PROCESS (a heartbeat within <see cref="LiveWithin"/>) is not claimed — this host waits
/// until it is free, and never fences a host that lives (two processes configured for one slot, or a restart that came
/// back before its old self was gone); the CLAIM (epoch + 1); the SWEEP of the earlier epochs, pass after pass until the
/// DATABASE counts no round of an earlier epoch still playing; the MARK that says so; and only then the tables and the
/// door. Until then the door holds a LogIn on the slot's path (<see cref="SlotPathAnswer.HoldLogIn"/>), and the rooms
/// seat nobody.</para>
/// <para><b>The heartbeat</b> (every <see cref="BeatEvery"/>, on a connection of its own) says what the slot is meant to
/// do, and the host does it: SERVING (1) — new seats and new tables; STOPPED (0) — swept and ready, no new seat (a colour
/// just started, before the switch makes it serve); RETIRING (2) — no new seat; a waiting table closes now and a table
/// in play at the end of its result phase, each seat with the words of an upgrade; once the slot's limit has passed,
/// the rounds still running are voided and refunded; and when no table is left and every row the tables handed over is
/// written, the slot is marked stopped — what the deploy waits for before it stops this colour. A slot found TAKEN — by
/// the heartbeat, by the mark, or by a table's money call — is FENCED: every table stops where it is, voiding nothing
/// (whoever took the slot sweeps it), no seat is taken again, and this process never claims the slot again: the
/// fence never turns into a tug-of-war.</para>
/// <para><b>Every loop is supervised.</b> One that ends while the host runs fails this service and with it the host
/// (<see cref="BackgroundLoops"/>): never a host whose seats are given up in memory and stay open in the database, or
/// whose tables' clocks have stopped.</para>
/// <para><b>The stop</b> (<see cref="DrainAsync"/>, a participant of the host's drain, before any socket is closed):
/// every table still open is told to stop — a round still running is voided first — the registry writer is waited for,
/// and the slot is RELEASED: held by nobody, swept, so that a page still on its path is sent back to the table list by
/// whichever colour answers it.</para>
/// </remarks>
/// <param name="slot">The slot this host holds (<see cref="TableHostOptions.Slot"/>).</param>
/// <param name="heartbeat">The slots' statements over a connection of the heartbeat's own: a pool emptied by a login storm never stops it.</param>
internal sealed class TableHost(
    int slot,
    ITableSlots slots,
    ITableSlots heartbeat,
    ISeatRegistry registry,
    TableServices services,
    RegistryWriter writer,
    GameSwitchCache switches,
    IEnumerable<ITableGame> games,
    ILogger logger) : BackgroundService, IDrainParticipant, ITableDoor, ITableStaging, IAsyncDisposable
{
    /// <summary>The pause before a statement of the start-up that got no answer is sent again: the first, and the most it grows to.</summary>
    public static readonly TimeSpan RetryFirst = TimeSpan.FromMilliseconds(200);

    public static readonly TimeSpan RetryMost = TimeSpan.FromSeconds(3);

    /// <summary>How often the resolver of rounds in doubt takes a pass (the design's period of the worker's reaper).</summary>
    public static readonly TimeSpan ResolveEvery = TimeSpan.FromSeconds(15);

    /// <summary>How often the heartbeat is sent (§5.16).</summary>
    public static readonly TimeSpan BeatEvery = TimeSpan.FromSeconds(2);

    /// <summary>A slot whose heartbeat is this recent is held by a process that LIVES (§4.4: "a fresh heartbeat, ≤ 6 s").</summary>
    public static readonly TimeSpan LiveWithin = TimeSpan.FromSeconds(6);

    /// <summary>How often the slots are read, for a socket on another slot's path and for the room a login is sent back to (≤ 1 s, §4.4).</summary>
    public static readonly TimeSpan SlotsEvery = TimeSpan.FromSeconds(1);

    private readonly Guid _incarnation = Guid.NewGuid();
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly TimeProvider _time = services.Time;
    private readonly TableMetrics _metrics = services.Metrics;
    private readonly ITableGame[] _games = [.. games];
    private readonly TaskCompletionSource<SlotClaim> _claimed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task[]? _loops;
    private Task? _supervised;
    private volatile ServedTables? _serving;
    private volatile TableServing? _slotsSeen;
    private volatile int _state = -1;
    private volatile bool _fenced;
    private volatile bool _retired;
    private volatile bool _released;
    private bool _limited;
    private bool _markedStopped;
    private bool _draining;
    private int _disposed;

    // The beat that has not started yet: what a tap asking the slot now waits for (TakesNewSeatsNowAsync). Swapped at the
    // START of each beat, so that the beat a tap waits for reads the database after the tap came.
    private TaskCompletionSource _comingBeat = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _napLock = new();
    private CancellationTokenSource? _nap;
    private bool _beatAsked;

    /// <summary>The slot's tables, once the slot is swept — and not after it was found taken; null otherwise.</summary>
    public ServedTables? Serving => _serving;

    /// <summary>What the slot is meant to do, as the claim or the last heartbeat read it; null before the claim.</summary>
    public SlotState? State => _state < 0 ? null : (SlotState)_state;

    /// <summary>The slot was found taken by another start: this process holds nothing, and never claims it again.</summary>
    public bool Fenced => _fenced;

    /// <summary>A join into a pool may take a seat here: the slot is swept, it SERVES, and this host neither retires nor was fenced.</summary>
    public bool TakesNewSeats => _serving is not null && !_fenced && !_retired && _state == (int)SlotState.Serving;

    /// <summary>
    /// Whether a join into a pool may take a seat here NOW — asked of the slot itself when its last beat said "stopped".
    /// The lobby sends a tap to the slot the database says serves (its read is a second old at most), while this host
    /// learns of a switch at its next beat, up to <see cref="BeatEvery"/> later: a tap in between has the next beat taken
    /// at once and waits for it, the policy's patience at the most — never "busy" for a switch the database has made.
    /// A slot that retires, or one not swept yet, is not asked: no lobby sends a tap there.
    /// </summary>
    public async ValueTask<bool> TakesNewSeatsNowAsync(CancellationToken cancellationToken)
    {
        if (TakesNewSeats)
        {
            return true;
        }

        if (_serving is null || _fenced || _released || _state != (int)SlotState.Stopped)
        {
            return false;
        }

        var coming = Volatile.Read(ref _comingBeat).Task;
        AskBeat();
        try
        {
            await coming.WaitAsync(services.Policy.AskPatience, _time, cancellationToken);
        }
        catch (TimeoutException)
        {
            return false;
        }

        return TakesNewSeats;
    }

    /// <summary>
    /// How a socket on a table server's path is met (<see cref="ITableDoor"/>, §5.9). Its OWN slot: held until it is
    /// swept, then served — retiring or not: the pages of its tables must come back to them — and closed once the slot
    /// was found taken. ANOTHER slot, as the slots were read a second ago: one a process holds is closed (the socket
    /// strayed, or that slot is restarting: its page tries again); one nobody holds and that is swept is served without
    /// tables (the page goes back to the table list); one nobody holds that is not swept holds the LogIn. Before the
    /// first read: closed.
    /// </summary>
    public SlotPathAnswer AnswerFor(int path)
    {
        if (path == slot)
        {
            return _fenced ? SlotPathAnswer.CloseForNow : _serving is null ? SlotPathAnswer.HoldLogIn : SlotPathAnswer.Serve;
        }

        return SlotOf(path) switch
        {
            null => SlotPathAnswer.CloseForNow,
            { Held: true } => SlotPathAnswer.CloseForNow,
            { Swept: true } => SlotPathAnswer.ServeWithoutTables,
            _ => SlotPathAnswer.HoldLogIn,
        };
    }

    /// <summary>The garbage rule's question, for the registry writer's looks: nothing is this host's before its slot is swept, or once it was taken.</summary>
    public RowHeld HeldAs(SeatRow row) => _serving?.Directory.HeldAs(row) ?? RowHeld.NotOurs;

    /// <summary>The players this host's tables seat or keep a place for, as their glances say: whose labels the deal levers read.</summary>
    public IEnumerable<long> Players() => _serving?.Directory.Players() ?? [];

    /// <summary>The tables this host holds, as anybody may look at them: none before its slot is swept. What the card bots' director reads.</summary>
    public IReadOnlyList<TableLook> Look() => _serving?.Directory.Look() ?? [];

    /// <summary>A permit for one round of machines alone at one of this host's tables (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E): none before the slot is swept.</summary>
    public ValueTask<bool> StageAsync(long tableId, CancellationToken cancellationToken) =>
        _serving is { } serving ? serving.Directory.StageAsync(tableId, cancellationToken) : ValueTask.FromResult(false);

    /// <summary>A machine's ask to hold its staged round's clock for a person (part E): none before the slot is swept.</summary>
    public ValueTask<bool> HoldAsync(long tableId, int place, long playerId, CancellationToken cancellationToken) =>
        _serving is { } serving ? serving.Directory.HoldAsync(tableId, place, playerId, cancellationToken) : ValueTask.FromResult(false);

    /// <summary>The round in play at one of this host's tables and its record so far, for the live writer alone: none before the slot is swept.</summary>
    public ValueTask<TableLiveRecord?> RecordAsync(long tableId, CancellationToken cancellationToken) =>
        _serving is { } serving ? serving.Directory.RecordAsync(tableId, cancellationToken) : ValueTask.FromResult<TableLiveRecord?>(null);

    /// <inheritdoc/>
    public bool IsHeld(long tableId) => _serving is { } serving && serving.Directory.IsHeld(tableId);

    /// <inheritdoc/>
    public bool IsPermitted(long tableId) => _serving is { } serving && serving.Directory.IsPermitted(tableId);

    /// <summary>Started and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread pool.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loops =
        [
            services.Clock.RunAsync(stop), services.RoundIds.RunAsync(stop), writer.RunAsync(stop), switches.RunAsync(stop),
            services.Dealer.RunAsync(stop), ReadSlotsAsync(stop), ServeAsync(stop), BeatAsync(stop),
        ];
        _supervised = BackgroundLoops.SuperviseAsync("the card tables' host", stop, _loops);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>What the host awaits, and stops on when it fails: the loops, supervised since <see cref="StartAsync"/>.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the tables, and the loops end with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// The host stops: every table still open closes — a round still running is voided first, and a table waits for its
    /// void's outcome before it hands its row over — everything the tables handed to the registry writer is written, and
    /// the slot is released. Within the drain's time: past it the tables are left where they are, and the next start's
    /// sweep ends what remains. (A colour that retired first has no table left by now: the deploy stops it only once its
    /// slot is stopped.)
    /// </summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        ServedTables? serving;
        lock (_gate)
        {
            // A slot still being swept never opens its door now.
            _draining = true;
            serving = _serving;
        }

        if (serving is null)
        {
            return;
        }

        var tables = serving.Directory.Count;
        await serving.Directory.StopAsync().WaitAsync(cancellationToken);
        await writer.WhenWrittenAsync(cancellationToken);
        TableLog.TablesStopped(logger, slot, serving.Claim.Epoch, tables);
        await ReleaseAsync(serving.Claim, cancellationToken);
    }

    /// <summary>
    /// Once: the container disposes the host under each of its registrations. The loops stop where they are — a table
    /// that the drain did not close is the next start's sweep — and are waited for.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        lock (_gate)
        {
            _serving?.Directory.Dispose();
            _serving = null;
        }

        if (_loops is { } loops)
        {
            // Only their end is waited for: a fault a loop ended with is its supervision's to tell the host.
            await Task.WhenAll(loops).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        Dispose();
    }

    /// <summary>The slot's life in this process: claimed, swept, served — and the resolver's passes — until the host ends.</summary>
    private async Task ServeAsync(CancellationToken stop)
    {
        try
        {
            var serving = await RecoverAsync(stop);
            lock (_gate)
            {
                if (serving is not null && !_draining && !_fenced)
                {
                    _serving = serving;
                }
            }

            if (_serving is null)
            {
                // The host was told to stop while its slot was swept, or the slot was taken meanwhile: no door opens.
                serving?.Directory.Dispose();
                await Task.Delay(Timeout.InfiniteTimeSpan, _time, stop);
            }

            TableLog.DoorOpened(logger, slot, serving!.Claim.Epoch);
            while (true)
            {
                await Task.Delay(ResolveEvery, _time, stop);
                if (serving.Directory.Fenced)
                {
                    Fence("a table's money call");
                }

                await ResolveAsync(stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
        catch (Exception fault)
        {
            TableLog.TableHostStopped(logger, slot, TableLog.Describe(fault));
            throw;
        }
    }

    /// <summary>
    /// The start-up, in the order nothing may change: a slot a live process holds is waited for; the claim; the sweep of
    /// the slot's earlier epochs until the database counts none of their rounds still playing and none of their table stacks
    /// left to cash out; the mark that the slot is swept; then the tables. Null when the mark finds the slot taken
    /// meanwhile: fenced.
    /// </summary>
    private async Task<ServedTables?> RecoverAsync(CancellationToken stop)
    {
        await UntilNobodyLiveHoldsItAsync(stop);
        var claimed = await UntilAnsweredAsync("its claim", token => slots.ClaimAsync(slot, _incarnation, token), stop);
        var claim = claimed.Claim;
        _state = (int)claimed.State;
        _claimed.TrySetResult(claim);
        TableLog.SlotClaimed(logger, slot, claim.Epoch, (int)claimed.State);

        // The words the sweep leaves: "refunded" for a round it voided (written by the void that committed), "under
        // review" for one it could not void, and the plain sentence of a table that is gone for every other seat.
        var notices = new SweepNotices(TableWords.RoundVoidedByFault, TableWords.RoundUnderReview, TableWords.TableGone);
        var (passes, closed, voided, quarantined, ended, cashedOut) = (0, 0, 0, 0, 0, 0);
        while (true)
        {
            var pass = await UntilAnsweredAsync("the sweep of its earlier epochs", token => slots.SweepEarlierEpochsAsync(slot, claim.Epoch, notices, token), stop);
            passes++;
            closed += pass.TablesClosed;
            voided += pass.RoundsVoided;
            quarantined += pass.RoundsQuarantined;
            ended += pass.SeatsEnded;
            cashedOut += pass.StacksCashedOut;

            // COMPARED, never assumed: only the database's own counts — of rounds still playing, of table stacks not
            // cashed out (docs/THIET-KE-VI-BAN.md §5) — end the sweep.
            if (pass.LiveRoundsLeft == 0 && pass.StacksLeft == 0)
            {
                break;
            }

            TableLog.SlotNotSwept(logger, slot, claim.Epoch, pass.LiveRoundsLeft, pass.StacksLeft, passes);
            await Task.Delay(services.Jitter.Spread(RetryFirst), _time, stop);
        }

        if (!await UntilAnsweredAsync("the mark that it is swept", token => slots.MarkSweptAsync(slot, claim.Epoch, token), stop))
        {
            Fence("the mark that it is swept");
            return null;
        }

        TableLog.SlotSwept(logger, slot, claim.Epoch, passes, closed, voided, quarantined, ended, cashedOut);
        var directory = new TableDirectory(claim, _games, services);
        var rooms = new TableRooms(directory, registry, services.Registry, IsReady, _time, services.Policy, _metrics, logger, services.GameRefusal);
        return new ServedTables(claim, directory, rooms);
    }

    /// <summary>
    /// Until no process that LIVES holds the slot: a slot held with a heartbeat within <see cref="LiveWithin"/> is
    /// another process's — claiming it would fence a host that plays rounds. Read again every <see cref="BeatEvery"/>:
    /// a holder that died stops beating, one that stopped cleanly released the slot.
    /// </summary>
    private async Task UntilNobodyLiveHoldsItAsync(CancellationToken stop)
    {
        var told = false;
        while (true)
        {
            var seen = await UntilAnsweredAsync("the read of the slots", token => slots.ReadServingAsync(token), stop);
            _slotsSeen = seen;
            if (seen.Slots.FirstOrDefault(row => row.Slot == slot) is not { Held: true } held || held.HeartbeatAge > LiveWithin)
            {
                return;
            }

            if (!told)
            {
                told = true;
                TableLog.SlotHeldByAnother(logger, slot, held.Epoch);
            }

            await Task.Delay(BeatEvery, _time, stop);
        }
    }

    /// <summary>
    /// The heartbeat, from the claim to the host's end: stamps the slot, and reads what the slot is meant to do — and
    /// does it (<see cref="OnBeatAsync"/>). A beat the database does not answer changes nothing: a database that is
    /// down fences nobody, and retires nobody.
    /// </summary>
    private async Task BeatAsync(CancellationToken stop)
    {
        try
        {
            var claim = await _claimed.Task.WaitAsync(stop);
            var unanswered = 0;
            while (!_fenced && !_released)
            {
                var thisBeat = Interlocked.Exchange(ref _comingBeat, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                try
                {
                    switch (await heartbeat.BeatAsync(claim, stop))
                    {
                        case StoreAnswer<SlotBeat>.Done { Value: SlotBeat.Fenced } when !_released:
                            Fence("the heartbeat");
                            break;
                        case StoreAnswer<SlotBeat>.Done { Value: SlotBeat.Alive alive }:
                            unanswered = 0;
                            await OnBeatAsync(claim, alive, stop);
                            break;
                        case StoreAnswer<SlotBeat>.Done:
                            break;
                        default:
                            stop.ThrowIfCancellationRequested();
                            if (int.IsPow2(++unanswered))
                            {
                                TableLog.SlotNotAnswered(logger, slot, "its heartbeat", unanswered);
                            }

                            break;
                    }
                }
                finally
                {
                    thisBeat.TrySetResult();
                }

                await NapAsync(stop);
            }

            // No beat comes any more: a tap waiting for one is answered from what is known.
            Volatile.Read(ref _comingBeat).TrySetResult();

            // Fenced, or released at a clean stop: nothing is this process's to beat for any more.
            await Task.Delay(Timeout.InfiniteTimeSpan, _time, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>The pause between two beats — cut short when a tap asks the slot now (<see cref="AskBeat"/>).</summary>
    private async Task NapAsync(CancellationToken stop)
    {
        using var nap = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lock (_napLock)
        {
            if (_beatAsked)
            {
                // Asked while the beat before was on its way: the next one at once.
                _beatAsked = false;
                return;
            }

            _nap = nap;
        }

        try
        {
            await Task.Delay(BeatEvery, _time, nap.Token);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            // A tap asked the slot now.
        }
        finally
        {
            lock (_napLock)
            {
                _nap = null;
                _beatAsked = false;
            }
        }
    }

    /// <summary>The next beat now: the pause it is in is cut short, or — a beat on its way — the next pause is skipped.</summary>
    private void AskBeat()
    {
        lock (_napLock)
        {
            if (_nap is { } nap)
            {
                // Its callbacks run elsewhere: the loop never resumes on the thread of the tap, under this lock.
                _ = nap.CancelAsync();
            }
            else
            {
                _beatAsked = true;
            }
        }
    }

    /// <summary>
    /// What one heartbeat says, done: the slot's state; the tables an operator asked to close; and, while the slot
    /// retires, the retirement of every table, the limit, and — no table left, every row written — the mark that the
    /// slot is stopped.
    /// </summary>
    private async Task OnBeatAsync(SlotClaim claim, SlotBeat.Alive alive, CancellationToken stop)
    {
        _state = (int)alive.State;
        if (_serving is not { } serving)
        {
            // Still sweeping: what the slot is meant to do is remembered, and done from the first beat with tables.
            return;
        }

        foreach (var table in alive.TablesToClose)
        {
            serving.Directory.RequestClose(table);
        }

        if (alive.State != SlotState.Retiring)
        {
            if (_retired && alive.State == SlotState.Serving)
            {
                // Switched back to (§4.4 step 3: the new colour died while this one retired): this slot serves again. Its
                // tables still open play on and seats are taken again; what closed meanwhile stays closed.
                // The directory first: nobody is told the slot takes seats before its tables do.
                serving.Directory.Unretire();
                _limited = false;
                _markedStopped = false;
                _retired = false;
                TableLog.RetiredSlotServesAgain(logger, slot, claim.Epoch, serving.Directory.Count);
            }

            return;
        }

        if (!_retired)
        {
            _retired = true;
            serving.Directory.Retire();
            TableLog.SlotRetiring(logger, slot, claim.Epoch, serving.Directory.Count, alive.RetireIn ?? TimeSpan.Zero);
        }

        if (!_limited && alive.RetireIn is { } left && left <= TimeSpan.Zero)
        {
            _limited = true;
            serving.Directory.RetireLimit();
            TableLog.SlotRetireLimit(logger, slot, claim.Epoch, serving.Directory.Count);
        }

        if (!_markedStopped && serving.Directory.Count == 0 && writer.Queued == 0
            && await slots.MarkStoppedAsync(claim, stop) is StoreAnswer<bool>.Done { Value: true })
        {
            _markedStopped = true;
            TableLog.SlotStopped(logger, slot, claim.Epoch);
        }
    }

    /// <summary>The slots as one read saw them, every <see cref="SlotsEvery"/>: for the door of another slot's path, and for the room a login is sent back to.</summary>
    private async Task ReadSlotsAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                if (await slots.ReadServingAsync(stop) is StoreAnswer<TableServing>.Done { Value: var seen })
                {
                    _slotsSeen = seen;
                }

                await Task.Delay(SlotsEvery, _time, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    private SlotRow? SlotOf(int path) => _slotsSeen?.Slots.FirstOrDefault(row => row.Slot == path);

    /// <summary>A seat on ANOTHER slot is sent back to only while that slot is held by a process that lives and is swept (§5.8).</summary>
    private bool IsReady(int other) => other != slot && SlotOf(other) is { Held: true, Swept: true } row && row.HeartbeatAge <= LiveWithin;

    /// <summary>
    /// The slot was found taken: every table stops where it is — voiding nothing: whoever took the slot sweeps what it
    /// left — no seat is taken again, the door of the slot closes, and this process never claims it again.
    /// </summary>
    private void Fence(string where)
    {
        ServedTables? serving;
        lock (_gate)
        {
            if (_fenced)
            {
                return;
            }

            _fenced = true;
            serving = _serving;
            _serving = null;
        }

        var tables = serving?.Directory.Count ?? 0;
        serving?.Directory.Dispose();
        TableLog.SlotFenced(logger, slot, where, tables);
    }

    /// <summary>
    /// A clean exit: the slot is held by nobody, its sweep kept — a page still on its path is sent back to the table list
    /// by whichever colour answers it. Only with no table of this claim left; a round left in doubt keeps the slot held:
    /// the next start's sweep (or the resolver) ends it.
    /// </summary>
    private async Task ReleaseAsync(SlotClaim claim, CancellationToken cancellationToken)
    {
        try
        {
            if (await slots.ReleaseAsync(claim, cancellationToken) is StoreAnswer<bool>.Done { Value: true })
            {
                _released = true;
                TableLog.SlotReleased(logger, slot, claim.Epoch);
            }
        }
        catch (InvalidOperationException)
        {
            // The store keeps the claim while a round of it is still playing — one left in doubt by a table that could
            // not learn its money's outcome: not released, and the next start sweeps it.
            TableLog.SlotNotReleased(logger, slot, claim.Epoch);
        }
    }

    /// <summary>
    /// ONE pass of the resolver of rounds in doubt (docs/THIET-KE-P6.md §5.2, §5.16): a round still "playing" under a
    /// table whose row has been closed for the store's grace is voided — or found settled and left — without a restart
    /// of the host. A pass the database does not answer is the next period's.
    /// </summary>
    private async Task ResolveAsync(CancellationToken stop)
    {
        if (await slots.SweepRoundsInDoubtAsync(CardTableStore.DoubtGrace, TableWords.RoundVoidedByFault, TableWords.RoundUnderReview, stop)
            is not StoreAnswer<DoubtSweep>.Done { Value: var pass })
        {
            return;
        }

        _metrics.DoubtSwept("voided", pass.RoundsVoided);
        _metrics.DoubtSwept("quarantined", pass.RoundsQuarantined);
        if (pass.RoundsVoided + pass.RoundsQuarantined + pass.RoundsLeft > 0)
        {
            TableLog.DoubtResolved(logger, pass.RoundsVoided, pass.RoundsQuarantined, pass.RoundsLeft);
        }
    }

    /// <summary>
    /// One statement of the start-up, sent again — the same statement — until the database answers it, after a pause
    /// that doubles and is spread. The door stays shut meanwhile: a database that is down opens no table.
    /// </summary>
    private async Task<T> UntilAnsweredAsync<T>(string what, Func<CancellationToken, Task<StoreAnswer<T>>> ask, CancellationToken stop)
    {
        var pause = RetryFirst;
        for (var attempts = 1; ; attempts++)
        {
            if (await ask(stop) is StoreAnswer<T>.Done { Value: var answer })
            {
                return answer;
            }

            stop.ThrowIfCancellationRequested();
            if (int.IsPow2(attempts))
            {
                TableLog.SlotNotAnswered(logger, slot, what, attempts);
            }

            await Task.Delay(services.Jitter.Spread(pause), _time, stop);
            pause = pause * 2 < RetryMost ? pause * 2 : RetryMost;
        }
    }
}

/// <summary>
/// The rooms of a host whose slot may not be swept yet (<see cref="ITableRooms"/>): the slot's own rooms once it is
/// — and, before, the answers of a host that takes no seat yet. A socket on the lobby's path reaches the rooms
/// whatever the door says, so they must have an answer from the host's first moment.
/// </summary>
/// <remarks>
/// Before the sweep nobody is sent back to a table (the tables of the slot's earlier epochs are gone, and what they
/// owed their players is being written), a join into a pool reads "busy", a join back by a table's id is closed, and
/// nothing is ended: a seat row of an earlier epoch is the sweep's. A join into a pool takes a seat only while the slot
/// SERVES (<see cref="TableHost.TakesNewSeats"/>): not on a colour started for a deploy before the switch makes it
/// serve, nor on one that retires — a join back to a seat this host keeps is answered whatever the slot's state.
/// </remarks>
internal sealed class TableHostRooms(TableHost host) : ITableRooms
{
    public ValueTask<TableLastRoom?> LastRoomAsync(PlayerStanding standing, CancellationToken cancellationToken) =>
        host.Serving is { } serving ? serving.Rooms.LastRoomAsync(standing, cancellationToken) : ValueTask.FromResult<TableLastRoom?>(null);

    public ValueTask<RoomJoin> JoinAsync(RoomJoinRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pool = request.RoomId >= TableWire.FirstPoolNumber;
        if (host.Serving is { } serving && (!pool || host.TakesNewSeats))
        {
            return serving.Rooms.JoinAsync(request, cancellationToken);
        }

        return pool ? JoinIfServingNowAsync(request, cancellationToken) : ValueTask.FromResult<RoomJoin>(new RoomJoin.Close());
    }

    /// <summary>A join into a pool that came before this host heard of a switch: the slot is asked now, and "busy" only if it does not serve.</summary>
    private async ValueTask<RoomJoin> JoinIfServingNowAsync(RoomJoinRequest request, CancellationToken cancellationToken) =>
        await host.TakesNewSeatsNowAsync(cancellationToken) && host.Serving is { } serving
            ? await serving.Rooms.JoinAsync(request, cancellationToken)
            : new RoomJoin.Refused(TableWords.Busy);

    /// <summary>A booking, as a join: of a pool only while the slot serves; of a table's own id whenever this host holds tables.</summary>
    public ValueTask<RoomBooking> BookAsync(RoomBookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pool = request.RoomId >= TableWire.FirstPoolNumber;
        if (host.Serving is { } serving && (!pool || host.TakesNewSeats))
        {
            return serving.Rooms.BookAsync(request, cancellationToken);
        }

        return pool ? BookIfServingNowAsync(request, cancellationToken) : ValueTask.FromResult<RoomBooking>(new RoomBooking.Refused(TableWords.TableGone));
    }

    /// <summary>A booking of a pool that came before this host heard of a switch: the slot is asked now, and "busy" only if it does not serve.</summary>
    private async ValueTask<RoomBooking> BookIfServingNowAsync(RoomBookRequest request, CancellationToken cancellationToken) =>
        await host.TakesNewSeatsNowAsync(cancellationToken) && host.Serving is { } serving
            ? await serving.Rooms.BookAsync(request, cancellationToken)
            : new RoomBooking.Refused(TableWords.Busy);

    public void Unbook(long playerId, long roomId) => host.Serving?.Rooms.Unbook(playerId, roomId);

    public ValueTask<RoomLeave> LeaveAsync(RoomLeaveRequest request, CancellationToken cancellationToken) =>
        host.Serving is { } serving ? serving.Rooms.LeaveAsync(request, cancellationToken) : ValueTask.FromResult(RoomLeave.Left);

    public void Command(RoomBinding binding, long command, System.Text.Json.Nodes.JsonObject body) => host.Serving?.Rooms.Command(binding, command, body);

    public bool IsSeatedAt(long playerId, long tableId) => host.Serving?.Rooms.IsSeatedAt(playerId, tableId) == true;

    public void Detached(RoomBinding binding) => host.Serving?.Rooms.Detached(binding);
}
