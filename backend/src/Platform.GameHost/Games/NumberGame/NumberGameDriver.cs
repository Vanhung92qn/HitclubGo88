using Games.NumberGame;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// Drives Number Game 609's rounds from the host that holds its lease (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §3.3): every host runs one;
/// one holds the lease and drives all SIX tables with it, the others keep asking for it. A turn gives each table the one step that is due —
/// open, close a window, settle it, freeze or void — each a transition the database applies only from the status it expects and only for the
/// lease's epoch.
/// </summary>
/// <remarks>
/// Its lease, keeper, self-fence, hand-over and drain are Tài Xỉu's <see cref="RoundDriver"/>, every reason written there; over this game's
/// own store, and with one lease for six tables (<see cref="NumberGameTable.All"/>) because the six run the same game:
/// <list type="bullet">
/// <item><b>Open</b>: the table's schedule alone (§3.2): the balls do not exist yet. The three windows are written with the round.</item>
/// <item><b>Close</b> a window, at its close time, in the close's own transaction: the admin's levers if any, a fair draw of the balls left
///   otherwise (<see cref="INumberGameRoundStore.CloseSegmentAsync"/>), said in a line here when a lever chose the ball. The ball is fixed
///   from then on, so a settlement that fails retries on that same ball.</item>
/// <item><b>Settle</b> it at once — a window has no settling time of its own: its money moves and the next window opens, or the round ends,
///   in ONE transaction. The ball goes out only once the window is settled (§3.4), so nothing is shown before it is paid.</item>
/// <item><b>Next round</b>: once the round has ended and its gap has passed, on the database's clock.</item>
/// </list>
/// Recovery: a round whose close no driver was present for is refunded whole; one whose driver held the lease at its close is closed,
/// however late; a closed window is always settled.
/// </remarks>
internal sealed partial class NumberGameDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>The last stretch of betting a drain never offers its lease in (as <see cref="RoundDriver.HandOverGuard"/>).</summary>
    public static readonly TimeSpan HandOverGuard = RoundDriver.HandOverGuard;

    /// <summary>How long a draining driver waits for another host to take the lease it offered (as <see cref="RoundDriver.HandOverWait"/>).</summary>
    public static readonly TimeSpan HandOverWait = RoundDriver.HandOverWait;

    private static readonly TimeSpan HandOverPoll = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MostATurnCounts = HandOverPoll + HandOverPoll;
    internal static readonly TimeSpan DisposalWait = RoundDriver.DisposalWait;
    private static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan PausedPoll = RoundDriver.PausedPoll;

    private readonly INumberGameRoundStore _store;
    private readonly IGameSwitches? _switches;
    private readonly TimeProvider _time;
    private readonly NumberGameMetrics _metrics;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private readonly LogThrottle _stuck;
    private NumberGameLease? _lease;
    private long _renewedAt;
    private int _fenced;
    private int _paused;
    private long _offeredEpoch;
    private long _offerSentEpoch;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _steppingStopped;
    private int _stopped;
    private int _disposed;

    public NumberGameDriver(
        INumberGameRoundStore store, IGameSwitches switches, TimeProvider time, NumberGameMetrics metrics, ILogger<NumberGameDriver> logger)
        : this(
            store,
            time,
            metrics,
            logger,
            Environment.MachineName,
            LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)))
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    internal NumberGameDriver(
        INumberGameRoundStore store,
        TimeProvider time,
        NumberGameMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null)
    {
        _store = store;
        _switches = switches;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _stuck = new LogThrottle(time, TimeSpan.FromSeconds(30));
    }

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public NumberGameLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Two loops — the steps, and the lease's keeper on its own clock — started and supervised here (as <see cref="RoundDriver.StartAsync"/>).</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Number Game 609's round driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its rounds over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Stop stepping, then hand the rounds over — or, with nobody to take them, end them (as <see cref="RoundDriver.DrainAsync"/>).</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await StopSteppingAsync(cancellationToken);
        try
        {
            if (Lease is { } lease)
            {
                var drain = new Draining();
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await HandOverOrEndAsync(lease, drain, cancellationToken);
                }
                finally
                {
                    await SayHowTheTablesWereLeftAsync(lease, drain, cancellationToken);
                }
            }
        }
        finally
        {
            await StopDrivingAsync(cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        using (var left = new CancellationTokenSource(DisposalWait, _time))
        {
            await StopDrivingAsync(left.Token);
        }

        _stopSteps.Dispose();
        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>The last line of a drain that was driving: how each table was left, as the database says it (as Tài Xỉu's).</summary>
    private async Task SayHowTheTablesWereLeftAsync(NumberGameLease lease, Draining drain, CancellationToken cancellationToken)
    {
        NumberGameStanding standing;
        IReadOnlyList<NumberGameRoundState?> rounds;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            standing = await WithinBudgetAsync(_store.ReadStandingAsync, cancellationToken);
            rounds = await WithinBudgetAsync(ReadTablesAsync, cancellationToken);
        }
        catch (Exception ex)
        {
            var reason = cancellationToken.IsCancellationRequested ? "the drain ran out of its time" : DatabaseWork.Describe(ex);
            if (Lease == lease)
            {
                Log.DrainedUnread(_logger, lease.Epoch, reason, drain.LastRead);
            }
            else
            {
                Log.DrainedElsewhereUnread(_logger, lease.Epoch, reason, drain.LastRead);
            }

            return;
        }

        var mine = standing.IsHeldAs(lease);
        if (!mine)
        {
            GiveUp(lease);
        }

        var left = Says(rounds);
        var live = rounds.Any(state => state is { Round.IsLive: true });
        if (!mine)
        {
            Log.DrainedElsewhere(_logger, lease.Epoch, left);
        }
        else if (!live)
        {
            Log.DrainedEnded(_logger, left);
        }
        else
        {
            Log.DrainedLive(_logger, lease.Epoch, left);
        }
    }

    /// <summary>Each table's newest round in one line, for a drain's last word.</summary>
    private static string Says(IReadOnlyList<NumberGameRoundState?> rounds) =>
        rounds.Count == 0
            ? "nothing"
            : string.Join(
                ", ",
                rounds.Select((state, at) => state is null
                    ? $"{NumberGameTable.All[at].Name}: no round"
                    : $"{state.Round.Table.Name}: #{state.Round.Counter} {state.Round.Status}"));

    private async Task StopSteppingAsync(CancellationToken left)
    {
        if (Interlocked.Exchange(ref _steppingStopped, 1) == 0)
        {
            await _stopSteps.CancelAsync();
        }

        if (_drive is { } drive)
        {
            await drive.WaitAsync(left).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task StopDrivingAsync(CancellationToken left)
    {
        await StopSteppingAsync(left);
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            await _stop.CancelAsync();
        }

        if (_keep is { } keep)
        {
            await keep.WaitAsync(left).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>The drain, turn by turn, each on fresh facts (as <see cref="RoundDriver"/>'s HandOverOrEndAsync).</summary>
    private async Task HandOverOrEndAsync(NumberGameLease lease, Draining drain, CancellationToken cancellationToken)
    {
        while (true)
        {
            TimeSpan wait;
            drain.TurnBegan = _time.GetTimestamp();
            try
            {
                if (Lease != lease || !await RenewWithinBudgetAsync(lease, cancellationToken))
                {
                    GiveUp(lease);
                    return;
                }

                var rounds = await WithinBudgetAsync(ReadTablesAsync, cancellationToken);
                drain.Read(rounds);
                if (await DrainStepAsync(lease, rounds, drain, cancellationToken) is not { } next)
                {
                    return;
                }

                wait = next;
            }
            catch (Exception ex) when (Passes(ex) && !cancellationToken.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                }

                drain.Unanswered();
                wait = AfterFailure;
            }

            await Task.Delay(wait, _time, cancellationToken);
        }
    }

    /// <summary>
    /// The one step of a drain's turn (as Tài Xỉu's DrainStepAsync): close a window in its last seconds — of any table —, offer the lease,
    /// wait for a successor, then end every table's round.
    /// </summary>
    private async Task<TimeSpan?> DrainStepAsync(
        NumberGameLease lease, IReadOnlyList<NumberGameRoundState?> rounds, Draining drain, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        foreach (var state in rounds)
        {
            // A window whose close is near: no successor could take the lease and close it in time, so this driver closes it first.
            if (state is not { Round.Status: NumberGameRoundStatus.Running } || state.Open is not { } open
                || drain.GaveUpClosing(state.Round.Id) || open.ClosesAt - now >= HandOverGuard)
            {
                continue;
            }

            drain.WaitAgain();
            if (now < open.ClosesAt)
            {
                var due = open.ClosesAt - now;
                return due < HandOverPoll ? due : HandOverPoll;
            }

            if (await CloseOrRefundMissedAsync(lease, state.Round, open, cancellationToken))
            {
                drain.Closed(state.Round.Id);
                return TimeSpan.Zero;
            }

            if (drain.RefusedFor(_time, state.Round.Id) < HandOverGuard)
            {
                return Recheck;
            }

            Log.NotClosed(_logger, state.Round.Table.Name, state.Round.Counter, open.Segment, HandOverGuard);
            drain.GiveUpClosing(state.Round.Id);
            return TimeSpan.Zero;
        }

        if (!drain.Offered)
        {
            var sentBefore = Interlocked.Exchange(ref _offerSentEpoch, lease.Epoch) == lease.Epoch;
            var offered = await WithinBudgetAsync(token => _store.OfferLeaseAsync(lease, token), cancellationToken);
            if (!offered)
            {
                if (!sentBefore)
                {
                    Interlocked.Exchange(ref _offerSentEpoch, 0);
                }

                return Recheck;
            }

            drain.Offered = true;
            Interlocked.Exchange(ref _offeredEpoch, lease.Epoch);
            _metrics.Lease("offered");
        }

        if (!drain.NoSuccessor)
        {
            foreach (var state in rounds)
            {
                if (state is { Round.Status: NumberGameRoundStatus.Running } && state.Open is { } overdue && now >= overdue.ClosesAt
                    && await CloseOrRefundMissedAsync(lease, state.Round, overdue, cancellationToken))
                {
                    drain.WaitAgain();
                    return TimeSpan.Zero;
                }
            }

            if (!drain.WaitedOut(_time, _timing.Acquire))
            {
                return HandOverPoll;
            }

            drain.NoSuccessor = true;
            Log.NoSuccessor(_logger, lease.Epoch);
        }

        return await EndRoundsAsync(lease, rounds, cancellationToken);
    }

    /// <summary>The database says <paramref name="lease"/> is another holder's: dropped once, and said as what happened.</summary>
    private void GiveUp(NumberGameLease lease)
    {
        if (Interlocked.CompareExchange(ref _lease, null, lease) != lease)
        {
            return;
        }

        if (Interlocked.Read(ref _offeredEpoch) == lease.Epoch)
        {
            Log.HandedOver(_logger, lease.Epoch);
            _metrics.Lease("handed-over");
        }
        else if (Interlocked.Read(ref _offerSentEpoch) == lease.Epoch)
        {
            Log.TakenPerhapsOnOffer(_logger, lease.Epoch);
            _metrics.Lease("taken");
        }
        else
        {
            Log.Lost(_logger, lease.Epoch);
            _metrics.Lease("lost");
        }
    }

    private static bool Passes(Exception exception) =>
        exception is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(exception);

    private async Task DriveAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                wait = await TurnAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    if (DatabaseWork.IsTransient(ex))
                    {
                        Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.Failed(_logger, ex, heldBack);
                    }
                }

                wait = AfterFailure;
            }

            try
            {
                await Task.Delay(wait, _time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One turn: take the lease when this host has none, else the step each table has due.</summary>
    private async Task<TimeSpan> TurnAsync(CancellationToken stop)
    {
        if (Lease is not { } lease)
        {
            if (await _store.TryAcquireLeaseAsync(_host, _holder, _timing.Lifetime, stop) is not { } acquired)
            {
                return _timing.Acquire;
            }

            Interlocked.Exchange(ref _renewedAt, _time.GetTimestamp());
            Interlocked.Exchange(ref _fenced, 0);
            Volatile.Write(ref _lease, acquired);
            Log.Acquired(_logger, acquired.Epoch, _host);
            _metrics.Lease("acquired");
            return TimeSpan.Zero;
        }

        if (SelfFenced)
        {
            return Recheck;
        }

        var next = _timing.Renew;
        foreach (var table in NumberGameTable.All)
        {
            stop.ThrowIfCancellationRequested();
            var due = await StepAsync(lease, table, stop);
            if (due < next)
            {
                next = due;
            }
        }

        return next;
    }

    private bool SelfFenced => _time.GetElapsedTime(Interlocked.Read(ref _renewedAt)) >= _timing.SelfFence;

    /// <summary>Keeps the lease alive every renewal period, whatever the steps are doing (as Tài Xỉu's keeper).</summary>
    private async Task KeepAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_timing.Renew, _time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (Lease is not { } lease)
            {
                continue;
            }

            try
            {
                if (await RenewWithinBudgetAsync(lease, stop))
                {
                    Interlocked.Exchange(ref _renewedAt, _time.GetTimestamp());
                    if (Interlocked.Exchange(ref _fenced, 0) == 1)
                    {
                        Log.Resumed(_logger, lease.Epoch);
                    }
                }
                else
                {
                    GiveUp(lease);
                }

                continue;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                }
            }

            if (SelfFenced && Interlocked.Exchange(ref _fenced, 1) == 0)
            {
                Log.Lapsed(_logger, lease.Epoch, _timing.SelfFence);
                _metrics.Lease("lapsed");
            }
        }
    }

    private Task<bool> RenewWithinBudgetAsync(NumberGameLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>Every table's newest round, in the tables' own order.</summary>
    private async Task<IReadOnlyList<NumberGameRoundState?>> ReadTablesAsync(CancellationToken cancellationToken)
    {
        var rounds = new List<NumberGameRoundState?>(NumberGameTable.All.Count);
        foreach (var table in NumberGameTable.All)
        {
            rounds.Add(await _store.ReadLatestRoundAsync(table.TableId, cancellationToken));
        }

        return rounds;
    }

    /// <summary>A window due to close: refunded when no driver was there at its close time, closed otherwise (freeze asked first, as Tài Xỉu's).</summary>
    private async Task<bool> CloseOrRefundMissedAsync(
        NumberGameLease lease, NumberGameRoundRecord round, NumberGameSegmentRecord open, CancellationToken cancellationToken)
    {
        if (await _store.FreezeMissedCloseAsync(lease, round.Id, cancellationToken))
        {
            Log.MissedClose(_logger, round.Table.Name, round.Counter, open.Segment);
            _metrics.Transition("freeze");
            return true;
        }

        var close = await _store.CloseSegmentAsync(lease, open.Id, cancellationToken);
        if (!close.Closed)
        {
            return false;
        }

        Log.Closed(_logger, round.Table.Name, round.Counter, open.Segment);
        _metrics.Transition("close");
        if (close.Lever is { } lever)
        {
            Log.Steered(_logger, round.Table.Name, round.Counter, open.Segment, lever);
            _metrics.Transition("steer");
        }

        return true;
    }

    /// <summary>The one step a table has due now, if any; returns how long until its next one.</summary>
    private async Task<TimeSpan> StepAsync(NumberGameLease lease, NumberGameTable table, CancellationToken stop)
    {
        var state = await _store.ReadLatestRoundAsync(table.TableId, stop);
        var now = _time.GetUtcNow();
        switch (state?.Round)
        {
            case null:
                return await OpenAsync(lease, table, stop);

            case { Status: NumberGameRoundStatus.Voided }:
                return await OpenAsync(lease, table, stop);

            case { Status: NumberGameRoundStatus.Settled } ended:
                // This host's clock only says when to ask: the database opens no round before the last one's gap has passed.
                return now < ended.EndsAt ? ended.EndsAt - now : await OpenAsync(lease, table, stop);

            case { Status: NumberGameRoundStatus.Voiding } frozen:
                return await VoidAsync(lease, frozen, stop) ? TimeSpan.Zero : Recheck;

            case { Status: NumberGameRoundStatus.Running } running:
                return await RunAsync(lease, state!, running, now, stop);

            default:
                throw new InvalidOperationException(
                    $"Number Game 609 round {state!.Round.Id} is in a state the driver does not know: {state.Round.Status}.");
        }
    }

    /// <summary>A running round: pay the window whose ball is drawn, else close the window that is due, else wait for it.</summary>
    private async Task<TimeSpan> RunAsync(
        NumberGameLease lease, NumberGameRoundState state, NumberGameRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        // A window has no settling time of its own: its ball is fixed and its money is owed, so it is paid as soon as the close committed.
        if (state.Closed is { } closed)
        {
            if (await _store.SettleSegmentAsync(lease, closed.Id, stop))
            {
                Log.Settled(_logger, round.Table.Name, round.Counter, closed.Segment);
                _metrics.Transition("settle");
                return TimeSpan.Zero;
            }

            return Recheck;
        }

        if (state.Open is { } open)
        {
            if (now < open.ClosesAt)
            {
                return open.ClosesAt - now;
            }

            // Held to the database's clock by the statement: a host whose clock runs ahead is told "not yet".
            return await CloseOrRefundMissedAsync(lease, round, open, stop) ? TimeSpan.Zero : Recheck;
        }

        // A running round with no window open and none closed: the third window's settlement ends the round in the same transaction
        // (V900), so this cannot stand. Said, held back, and read again — never a step taken on a picture nobody can explain.
        if (_stuck.TryWrite(out var heldBack))
        {
            Log.Stuck(_logger, round.Table.Name, round.Counter, round.Id, heldBack);
        }

        return AfterFailure;
    }

    /// <summary>
    /// Asks the database for the table's next round. Refused — not yet due, the lease just lost — the turn comes back at once; refused
    /// because the game is closed by its switch, it comes back every <see cref="PausedPoll"/>.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(NumberGameLease lease, NumberGameTable table, CancellationToken stop)
    {
        if (await _store.OpenAsync(lease, table.TableId, stop) is not { } opened)
        {
            return await IsPausedAsync(stop) ? PausedPoll : Recheck;
        }

        if (Interlocked.Exchange(ref _paused, 0) == 1)
        {
            Log.GoesOn(_logger, table.Name, opened.Round.Counter);
        }

        Log.Opened(_logger, table.Name, opened.Round.Counter, opened.Round.Id);
        _metrics.Transition("open");
        return TimeSpan.Zero;
    }

    private async Task<bool> VoidAsync(NumberGameLease lease, NumberGameRoundRecord round, CancellationToken stop)
    {
        if (!await _store.VoidAsync(lease, round.Id, stop))
        {
            return false;
        }

        Log.Voided(_logger, round.Table.Name, round.Counter);
        _metrics.Transition("void");
        return true;
    }

    private async Task<bool> IsPausedAsync(CancellationToken stop)
    {
        if (_switches is null)
        {
            return false;
        }

        var state = await _switches.ReadAsync(NumberGameGame.GameId, stop);
        if (state is { Open: true })
        {
            return false;
        }

        if (Interlocked.Exchange(ref _paused, 1) == 0)
        {
            if (state is null)
            {
                Log.NoSwitch(_logger, NumberGameGame.GameId);
            }
            else
            {
                Log.Paused(_logger, state.ChangedBy, state.ChangedAt, state.Note ?? "no note", PausedPoll);
            }
        }

        return true;
    }

    /// <summary>One step towards no round left live on any table; null once every table is done.</summary>
    private async Task<TimeSpan?> EndRoundsAsync(
        NumberGameLease lease, IReadOnlyList<NumberGameRoundState?> rounds, CancellationToken cancellationToken)
    {
        TimeSpan? soonest = null;
        foreach (var state in rounds)
        {
            if (await EndRoundAsync(lease, state, cancellationToken) is not { } next)
            {
                continue;
            }

            if (soonest is not { } soFar || next < soFar)
            {
                soonest = next;
            }
        }

        return soonest;
    }

    /// <summary>
    /// The game stops with nobody to take it: one step towards this table's round being over (as Tài Xỉu's EndRoundAsync) — a window whose
    /// ball is drawn is paid, an open window is closed when the database holds it due and the round frozen otherwise, a frozen round
    /// refunded. Null: this table has nothing live.
    /// </summary>
    private async Task<TimeSpan?> EndRoundAsync(NumberGameLease lease, NumberGameRoundState? state, CancellationToken cancellationToken)
    {
        switch (state?.Round)
        {
            case null:
            case { Status: NumberGameRoundStatus.Settled or NumberGameRoundStatus.Voided }:
                return null;

            case { Status: NumberGameRoundStatus.Voiding } frozen:
                return await VoidAsync(lease, frozen, cancellationToken) ? TimeSpan.Zero : Recheck;

            case { Status: NumberGameRoundStatus.Running } running:
                // Its money is decided: paid here, never left to a host that may not come.
                if (state!.Closed is { } closed)
                {
                    if (await _store.SettleSegmentAsync(lease, closed.Id, cancellationToken))
                    {
                        Log.Settled(_logger, running.Table.Name, running.Counter, closed.Segment);
                        _metrics.Transition("settle");
                        return TimeSpan.Zero;
                    }

                    return Recheck;
                }

                if (state.Open is { } open && await CloseOrRefundMissedAsync(lease, running, open, cancellationToken))
                {
                    return TimeSpan.Zero;
                }

                if (await _store.FreezeForVoidAsync(lease, running.Id, cancellationToken))
                {
                    _metrics.Transition("freeze");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException(
                    $"Number Game 609 round {state!.Round.Id} is in a state the driver does not know: {state.Round.Status}.");
        }
    }

    /// <summary>What one drain has established so far — each of it from an answer of the database (as Tài Xỉu's Draining).</summary>
    private sealed class Draining
    {
        private readonly Dictionary<long, long> _refusedSince = [];
        private readonly HashSet<long> _gaveUp = [];
        private bool _read;
        private IReadOnlyList<NumberGameRoundState?> _rounds = [];
        private TimeSpan _waited;
        private TimeSpan _waitedWithoutJumps;
        private long? _lastWaitingTurn;
        private long? _jumped;
        private bool _lastTurnWasSlow;

        public bool Offered { get; set; }

        public long TurnBegan { get; set; }

        public bool NoSuccessor { get; set; }

        public string LastRead => !_read ? "nothing" : Says(_rounds);

        public void Read(IReadOnlyList<NumberGameRoundState?> rounds)
        {
            _read = true;
            _rounds = rounds;
        }

        /// <summary>This round's close was refused: how long it has been refused for, counted from the first refusal.</summary>
        public TimeSpan RefusedFor(TimeProvider time, long roundId)
        {
            if (!_refusedSince.TryGetValue(roundId, out var since))
            {
                _refusedSince[roundId] = time.GetTimestamp();
                return TimeSpan.Zero;
            }

            return time.GetElapsedTime(since);
        }

        /// <summary>This round's window closed: its refusals start afresh, and the wait for a successor does too.</summary>
        public void Closed(long roundId)
        {
            _refusedSince.Remove(roundId);
            WaitAgain();
        }

        public bool GaveUpClosing(long roundId) => _gaveUp.Contains(roundId);

        public void GiveUpClosing(long roundId) => _gaveUp.Add(roundId);

        /// <summary>One more answered turn of the wait for a successor (as Tài Xỉu's WaitedOut, review P5.6 round 5, D5-2).</summary>
        public bool WaitedOut(TimeProvider time, TimeSpan successorAsksEvery)
        {
            var turn = time.GetTimestamp();
            var slow = false;
            if (_lastWaitingTurn is { } last)
            {
                var since = time.GetElapsedTime(last, turn);
                var worked = time.GetElapsedTime(TurnBegan, turn);
                var most = worked > MostATurnCounts ? worked : MostATurnCounts;
                var counted = since < most ? since : most;
                _waited += counted;
                slow = counted > MostATurnCounts;
                if (slow && !_lastTurnWasSlow)
                {
                    _jumped = turn;
                }
                else
                {
                    _waitedWithoutJumps += counted;
                }
            }

            _lastTurnWasSlow = slow;
            _lastWaitingTurn = turn;
            return _waited >= HandOverWait
                && (_waitedWithoutJumps >= HandOverWait || _jumped is not { } jumped || time.GetElapsedTime(jumped, turn) >= successorAsksEvery);
        }

        public void WaitAgain()
        {
            _waited = TimeSpan.Zero;
            _waitedWithoutJumps = TimeSpan.Zero;
            _lastWaitingTurn = null;
        }

        public void Unanswered()
        {
            WaitAgain();
            _refusedSince.Clear();
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: this host ({Host}) drives the six tables now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609, {Table}: round #{Counter} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, string table, long counter, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: paused — the game's switch was closed by {By} at {At:o} ({Note}); no round is opened on any table until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "Number Game 609: game {GameId} has no row in game.game_switch, so the database opens no round for it; migration V900 inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: the game's switch is open again; {Table} goes on with round #{Counter}")]
        public static partial void GoesOn(ILogger logger, string table, long counter);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609, {Table}: round #{Counter} window {Segment} closed")]
        public static partial void Closed(ILogger logger, string table, long counter, short segment);

        // Never the ball: this is written at the close, before it is published (§3.4) — the admin's board shows it once the window is paid.
        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609, {Table}: round #{Counter} window {Segment}: the {Lever} lever chose its ball")]
        public static partial void Steered(ILogger logger, string table, long counter, short segment, NumberGameLever lever);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609, {Table}: round #{Counter} window {Segment} settled")]
        public static partial void Settled(ILogger logger, string table, long counter, short segment);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609, {Table}: round #{Counter} voided; every stake it never paid is given back")]
        public static partial void Voided(ILogger logger, string table, long counter);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609, {Table}: round #{Counter} was still open past window {Segment}'s close with no driver to close it; frozen to be refunded")]
        public static partial void MissedClose(ILogger logger, string table, long counter, short segment);

        [LoggerMessage(Level = LogLevel.Error, Message = "Number Game 609, {Table}: round #{Counter} (id {RoundId}) is running with no window open and none closed; the driver can take no step on it. {HeldBack} more since the last line")]
        public static partial void Stuck(ILogger logger, string table, long counter, long roundId, long heldBack);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: lease epoch {Epoch} was taken by another host; it may have been on offer — this host's offer of it got no answer; this one stops driving")]
        public static partial void TakenPerhapsOnOffer(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609: nobody took lease epoch {Epoch}; ending every table's round before the host exits")]
        public static partial void NoSuccessor(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609, {Table}: round #{Counter} window {Segment} could not be closed: for {Waited} the database answered that it is not due; the drain goes on with it open")]
        public static partial void NotClosed(ILogger logger, string table, long counter, short segment, TimeSpan waited);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: drain done: lease epoch {Epoch} is another host's now; the tables were left as {Left}")]
        public static partial void DrainedElsewhere(ILogger logger, long epoch, string left);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609: drain done: lease epoch {Epoch} is another host's now; how the tables were left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedElsewhereUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Information, Message = "Number Game 609: drain done: {Left}; no round is left live")]
        public static partial void DrainedEnded(ILogger logger, string left);

        [LoggerMessage(Level = LogLevel.Error, Message = "Number Game 609: drain done with a round still live: lease epoch {Epoch} is still this host's and the tables were left as {Left}")]
        public static partial void DrainedLive(ILogger logger, long epoch, string left);

        [LoggerMessage(Level = LogLevel.Error, Message = "Number Game 609: drain done, lease epoch {Epoch}; how the tables were left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Number Game 609: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Number Game 609: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
