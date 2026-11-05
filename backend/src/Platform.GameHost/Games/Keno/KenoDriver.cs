using Games.Keno;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Drives a Keno game's rounds from the host that holds its lease (docs/THIET-KE-KENO.md §4.7; game 415).
/// Every host runs one; one holds the lease and drives, the others keep asking for it. A turn reads the newest round and takes the ONE step that is
/// due — open, close, settle, freeze or void — each a transition the database applies only from the status it expects and
/// only for the lease's epoch.
/// </summary>
/// <remarks>
/// The lease, its keeper, the self-fence, the hand-over and the drain are Tài Xỉu's driver's, unchanged in what they do
/// (<see cref="RoundDriver"/>: every reason is written there, from five rounds of review). What differs is the round:
/// <list type="bullet">
/// <item><b>Open</b>: the schedule alone: the balls do not exist yet, and nothing of them can leak before the bets.</item>
/// <item><b>Close</b>: at the round's close time, in the close's own transaction, the ten balls: the admin's levers if any, a fair
///   draw otherwise, never one that hits a jackpot ticket in full (<see cref="IKenoRoundStore.CloseAsync"/>), said in a line here
///   when a lever chose them; frozen to be refunded when no draw misses them all.</item>
/// <item><b>Settle</b>: at the round's settlement time (the end of the balls' fall, the start of phase 4), held to the database's
///   clock by the statement: the money reaches the wallets with the frame that tells the wins.</item>
/// <item><b>Next</b>: once the round has ended (phase 4 over), on the database's clock.</item>
/// </list>
/// Recovery is the owner's E7, as for Tài Xỉu: a round whose close no driver was present for is refunded whole; one whose
/// driver held the lease at its close is closed, however late; a closed round is always settled.
/// </remarks>
internal sealed partial class KenoDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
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

    private readonly IKenoRoundStore _store;
    private readonly KenoJackpot? _jackpot;
    private readonly IGameSwitches? _switches;
    private readonly KenoOptions _options;
    private readonly TimeProvider _time;
    private readonly KenoMetrics _metrics;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private KenoLease? _lease;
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

    public KenoDriver(
        IKenoRoundStore store, IGameSwitches switches, KenoOptions options, TimeProvider time, KenoMetrics metrics, KenoJackpot jackpot, ILogger<KenoDriver> logger)
        : this(
            store,
            options,
            time,
            metrics,
            logger,
            Environment.MachineName,
            LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)),
            jackpot ?? throw new ArgumentNullException(nameof(jackpot)))
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    /// <param name="jackpot">The game's jackpots, while they run (the lab only); null in tests: every close is plain.</param>
    internal KenoDriver(
        IKenoRoundStore store,
        KenoOptions options,
        TimeProvider time,
        KenoMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        KenoJackpot? jackpot = null)
    {
        _store = store;
        _switches = switches;
        _jackpot = jackpot;
        _options = options;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public KenoLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Two loops — the steps, and the lease's keeper on its own clock — started and supervised here (as <see cref="RoundDriver.StartAsync"/>).</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Keno's round driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its round over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Stop stepping, then hand the round over — or, with nobody to take it, end it (as <see cref="RoundDriver.DrainAsync"/>).</summary>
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
                    await SayHowTheRoundWasLeftAsync(lease, drain, cancellationToken);
                }
            }
        }
        finally
        {
            await StopDrivingAsync(cancellationToken);
        }
    }

    /// <summary>The last line of a drain that was driving: how the round was left, as the database says it (as Tài Xỉu's).</summary>
    private async Task SayHowTheRoundWasLeftAsync(KenoLease lease, Draining drain, CancellationToken cancellationToken)
    {
        KenoStanding standing;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            standing = await WithinBudgetAsync(_store.ReadStandingAsync, cancellationToken);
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

        if (standing.Latest is not { } round)
        {
            Log.DrainedNoRound(_logger, lease.Epoch);
        }
        else if (!mine && standing.OnlyARefundIsLeft)
        {
            var why = round.Status == KenoRoundStatus.Voiding ? "it is frozen" : "it was still open past its close time when the lease was taken";
            Log.DrainedToARefund(_logger, lease.Epoch, round.Gn, round.Status, why);
        }
        else if (!mine)
        {
            Log.DrainedElsewhere(_logger, lease.Epoch, round.Gn, round.Status);
        }
        else if (round.Status is KenoRoundStatus.Settled or KenoRoundStatus.Voided)
        {
            Log.DrainedEnded(_logger, round.Gn, round.Status);
        }
        else
        {
            Log.DrainedLive(_logger, round.Gn, round.Status, lease.Epoch);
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
    private async Task HandOverOrEndAsync(KenoLease lease, Draining drain, CancellationToken cancellationToken)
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

                var round = await WithinBudgetAsync(_store.ReadLatestRoundAsync, cancellationToken);
                drain.Read(round);
                if (await DrainStepAsync(lease, round, drain, cancellationToken) is not { } next)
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

    /// <summary>The one step of a drain's turn (as Tài Xỉu's DrainStepAsync): close a round in its last seconds, offer, wait, end.</summary>
    private async Task<TimeSpan?> DrainStepAsync(KenoLease lease, KenoRoundRecord? round, Draining drain, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (round is { Status: KenoRoundStatus.Open } && round.Times.Closes - now < HandOverGuard && drain.GaveUpClosing != round.Id)
        {
            drain.WaitAgain();
            if (now < round.Times.Closes)
            {
                var due = round.Times.Closes - now;
                return due < HandOverPoll ? due : HandOverPoll;
            }

            if (await CloseOrRefundMissedAsync(lease, round, cancellationToken))
            {
                drain.RefusedSince = null;
                return TimeSpan.Zero;
            }

            drain.RefusedSince ??= _time.GetTimestamp();
            if (_time.GetElapsedTime(drain.RefusedSince.Value) < HandOverGuard)
            {
                return Recheck;
            }

            Log.NotClosed(_logger, round.Gn, HandOverGuard);
            drain.GaveUpClosing = round.Id;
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
            if (round is { Status: KenoRoundStatus.Open } overdue && now >= overdue.Times.Closes
                && await CloseOrRefundMissedAsync(lease, overdue, cancellationToken))
            {
                drain.WaitAgain();
                return TimeSpan.Zero;
            }

            if (!drain.WaitedOut(_time, _timing.Acquire))
            {
                return HandOverPoll;
            }

            drain.NoSuccessor = true;
            Log.NoSuccessor(_logger, lease.Epoch);
        }

        return await EndRoundAsync(lease, round, cancellationToken);
    }

    /// <summary>The database says <paramref name="lease"/> is another holder's: dropped once, and said as what happened.</summary>
    private void GiveUp(KenoLease lease)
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

    /// <summary>One turn: take the lease when this host has none, else the step that is due.</summary>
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

        var next = await StepAsync(lease, stop);
        return next < _timing.Renew ? next : _timing.Renew;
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

    private Task<bool> RenewWithinBudgetAsync(KenoLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>A round due to close: refunded when no driver was there at its close time, closed otherwise (freeze asked first, as Tài Xỉu's).</summary>
    private async Task<bool> CloseOrRefundMissedAsync(KenoLease lease, KenoRoundRecord round, CancellationToken cancellationToken)
    {
        if (await _store.FreezeMissedCloseAsync(lease, round.Id, cancellationToken))
        {
            Log.MissedClose(_logger, round.Gn);
            _metrics.Transition("freeze");
            return true;
        }

        var close = await CloseAsync(lease, round, cancellationToken);
        if (close.Frozen)
        {
            Log.FrozenAtClose(_logger, round.Gn);
            _metrics.Transition("freeze");
            return true;
        }

        if (close.Closed)
        {
            Log.Closed(_logger, round.Gn);
            _metrics.Transition("close");
            if (close.Lever is { } lever)
            {
                Log.Steered(_logger, round.Gn, lever, close.Balls);
                _metrics.Transition("steer");
            }

            if (close.Popped is { } pop)
            {
                Log.JackpotPopped(_logger, round.Gn, pop.Gate, pop.Amount ?? 0, pop.Id);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// The close, and while the game's jackpots run their asks decided in the same transaction, with what the virtual table showed bought
    /// (docs/THIET-KE-KENO.md §4.15). A failing jackpot part rolls the whole close back (the store's): the plain close follows, and the next close
    /// cancels the ask.
    /// </summary>
    private async Task<KenoClose> CloseAsync(KenoLease lease, KenoRoundRecord round, CancellationToken cancellationToken)
    {
        if (_jackpot is not { On: true } jackpot)
        {
            return await _store.CloseAsync(lease, round.Id, cancellationToken);
        }

        try
        {
            return await _store.CloseAsync(lease, round.Id, jackpot.ShownToTheClose(round.Id), cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException && !Passes(failure))
        {
            Log.JackpotFailed(_logger, failure, round.Gn);
            return await _store.CloseAsync(lease, round.Id, cancellationToken);
        }
    }

    /// <summary>The one step due now, if any; returns how long until the next one.</summary>
    private async Task<TimeSpan> StepAsync(KenoLease lease, CancellationToken stop)
    {
        var round = await _store.ReadLatestRoundAsync(stop);
        var now = _time.GetUtcNow();
        switch (round)
        {
            case null:
            case { Status: KenoRoundStatus.Voided }:
                return await OpenAsync(lease, stop);

            case { Status: KenoRoundStatus.Settled }:
                // This host's clock only says when to ask: the database opens no round before the last one has ended.
                return now < round.Times.Ends ? round.Times.Ends - now : await OpenAsync(lease, stop);

            case { Status: KenoRoundStatus.Open }:
                if (now < round.Times.Closes)
                {
                    return round.Times.Closes - now;
                }

                return await CloseOrRefundMissedAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            case { Status: KenoRoundStatus.Closed }:
                if (now < round.Times.Settles)
                {
                    return round.Times.Settles - now;
                }

                // Held to the database's clock by the statement: a host whose clock runs ahead is told "not yet".
                if (await _store.SettleAsync(lease, round.Id, stop))
                {
                    Log.Settled(_logger, round.Gn);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: KenoRoundStatus.Voiding }:
                if (await _store.VoidAsync(lease, round.Id, stop))
                {
                    Log.Voided(_logger, round.Gn);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"Keno round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>
    /// Asks the database for the next round. Refused — not yet due, the lease just lost — the turn comes back at once; refused
    /// because the game is closed by its switch, it comes back every <see cref="PausedPoll"/>.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(KenoLease lease, CancellationToken stop)
    {
        if (await _store.OpenAsync(lease, _options.Schedule, _options.MinimumStake, stop) is not { } opened)
        {
            return await IsPausedAsync(stop) ? PausedPoll : Recheck;
        }

        if (Interlocked.Exchange(ref _paused, 0) == 1)
        {
            Log.GoesOn(_logger, opened.Gn);
        }

        Log.Opened(_logger, opened.Gn, opened.Id);
        _metrics.Transition("open");
        return TimeSpan.Zero;
    }

    private async Task<bool> IsPausedAsync(CancellationToken stop)
    {
        if (_switches is null)
        {
            return false;
        }

        var state = await _switches.ReadAsync(_store.GameId, stop);
        if (state is { Open: true })
        {
            return false;
        }

        if (Interlocked.Exchange(ref _paused, 1) == 0)
        {
            if (state is null)
            {
                Log.NoSwitch(_logger, _store.GameId);
            }
            else
            {
                Log.Paused(_logger, state.ChangedBy, state.ChangedAt, state.Note ?? "no note", PausedPoll);
            }
        }

        return true;
    }

    /// <summary>
    /// The game stops with nobody to take it: one step towards no round left live (as Tài Xỉu's EndRoundAsync) — an open round
    /// is refunded unless the database holds it due to close (then closed here), a frozen one refunded, a closed one settled
    /// WHEN IT IS DUE: never before the client has shown the result.
    /// </summary>
    private async Task<TimeSpan?> EndRoundAsync(KenoLease lease, KenoRoundRecord? round, CancellationToken cancellationToken)
    {
        switch (round)
        {
            case null:
            case { Status: KenoRoundStatus.Settled or KenoRoundStatus.Voided }:
                return null;

            case { Status: KenoRoundStatus.Open } open:
                if (await CloseOrRefundMissedAsync(lease, open, cancellationToken))
                {
                    return TimeSpan.Zero;
                }

                if (await _store.FreezeForVoidAsync(lease, open.Id, cancellationToken))
                {
                    _metrics.Transition("freeze");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: KenoRoundStatus.Voiding } frozen:
                if (await _store.VoidAsync(lease, frozen.Id, cancellationToken))
                {
                    Log.Voided(_logger, frozen.Gn);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: KenoRoundStatus.Closed } closed:
                var due = closed.Times.Settles - _time.GetUtcNow();
                if (due > TimeSpan.Zero)
                {
                    return due < HandOverPoll ? due : HandOverPoll;
                }

                if (await _store.SettleAsync(lease, closed.Id, cancellationToken))
                {
                    Log.Settled(_logger, closed.Gn);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"Keno round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>What one drain has established so far — each of it from an answer of the database (as Tài Xỉu's Draining).</summary>
    private sealed class Draining
    {
        private bool _read;
        private KenoRoundRecord? _round;
        private TimeSpan _waited;
        private TimeSpan _waitedWithoutJumps;
        private long? _lastWaitingTurn;
        private long? _jumped;
        private bool _lastTurnWasSlow;

        public bool Offered { get; set; }

        public long TurnBegan { get; set; }

        public bool NoSuccessor { get; set; }

        public long? RefusedSince { get; set; }

        public long? GaveUpClosing { get; set; }

        public string LastRead => !_read ? "nothing" : _round is null ? "no round" : $"round #{_round.Gn} {_round.Status}";

        public void Read(KenoRoundRecord? round)
        {
            _read = true;
            _round = round;
        }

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
            RefusedSince = null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: this host ({Host}) drives the rounds now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: round #{Gn} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, long gn, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: paused — the game's switch was closed by {By} at {At:o} ({Note}); no round is opened until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno: game {GameId} has no row in game.game_switch, so the database opens no round for it; migration V240 inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: the game's switch is open again; the game goes on with round #{Gn}")]
        public static partial void GoesOn(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: round #{Gn} closed")]
        public static partial void Closed(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: round #{Gn}: the {Lever} lever chose {Balls}")]
        public static partial void Steered(ILogger logger, long gn, KenoLever lever, Draw? balls);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno: round #{Gn}: no draw missed every jackpot ticket of the round; frozen to be refunded instead of closed")]
        public static partial void FrozenAtClose(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno: round #{Gn}'s close with its jackpots failed; it closes without them")]
        public static partial void JackpotFailed(ILogger logger, Exception exception, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: round #{Gn} popped JP{Tier} of {Amount} (ask {PopId}) — LAB ONLY")]
        public static partial void JackpotPopped(ILogger logger, long gn, int tier, long amount, long popId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: round #{Gn} settled")]
        public static partial void Settled(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: round #{Gn} voided and refunded")]
        public static partial void Voided(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: round #{Gn} was still open past its close with no driver to close it; frozen to be refunded")]
        public static partial void MissedClose(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: lease epoch {Epoch} was taken by another host; it may have been on offer — this host's offer of it got no answer; this one stops driving")]
        public static partial void TakenPerhapsOnOffer(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: nobody took lease epoch {Epoch}; ending the round before the host exits")]
        public static partial void NoSuccessor(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: round #{Gn} could not be closed: for {Waited} the database answered that it is not due; the drain goes on with it open")]
        public static partial void NotClosed(ILogger logger, long gn, TimeSpan waited);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: drain done: lease epoch {Epoch} is another host's now; round #{Gn} was {Status} and goes on there")]
        public static partial void DrainedElsewhere(ILogger logger, long epoch, long gn, KenoRoundStatus status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: drain done: lease epoch {Epoch} is another host's now; round #{Gn} was {Status} and its new holder can only refund it: {Why}")]
        public static partial void DrainedToARefund(ILogger logger, long epoch, long gn, KenoRoundStatus status, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: drain done: lease epoch {Epoch} is another host's now; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedElsewhereUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: drain done: round #{Gn} is {Status}; no round is left live")]
        public static partial void DrainedEnded(ILogger logger, long gn, KenoRoundStatus status);

        [LoggerMessage(Level = LogLevel.Information, Message = "Keno: drain done: lease epoch {Epoch}, and the game has no round yet")]
        public static partial void DrainedNoRound(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno: drain done with round #{Gn} still {Status}: lease epoch {Epoch} is still this host's and the round was not ended")]
        public static partial void DrainedLive(ILogger logger, long gn, KenoRoundStatus status, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno: drain done, lease epoch {Epoch}; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
