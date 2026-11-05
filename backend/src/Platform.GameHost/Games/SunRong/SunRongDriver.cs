using Games.SunRong;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.SunRong;

/// <summary>
/// Drives Sun Rồng's rounds from the host that holds its game's lease (docs/THIET-KE-SUN-RONG.md §7.1). Every host runs one; one holds
/// the lease and drives, the others keep asking for it. A turn reads the newest round and takes the ONE step that is due — open,
/// close, settle, freeze or void — each a transition the database applies only from the status it expects and only for the lease's
/// epoch.
/// </summary>
/// <remarks>
/// The lease, its keeper, the self-fence, the hand-over and the drain are Rồng Hổ's driver's, unchanged in what they do
/// (<see cref="Games.RongHo.RongHoDriver"/>, itself Tài Xỉu's <see cref="RoundDriver"/>: every reason is written there). What differs is
/// the round:
/// <list type="bullet">
/// <item><b>Open</b>: no result — the round takes bets with nothing decided (V230 holds it so).</item>
/// <item><b>Close</b>: at the round's close time the wheel's turn is drawn HERE (<see cref="Spin.Draw"/>, the cryptographic source) and
///   written by the statement that ends the betting. A refused attempt keeps nothing: the next draws anew. It is never logged before
///   the round settles.</item>
/// <item><b>Settle</b>: when the client's wheel rests (the round's settlement time, fixed at its close from its stop style), held to
///   the database's clock by the statement: the money reaches the wallets as the result is shown.</item>
/// <item><b>Next</b>: once the round has ended, on the database's clock.</item>
/// </list>
/// Recovery is the owner's E7, as for Rồng Hổ: a round whose close no driver was present for is refunded whole; one whose driver held
/// the lease at its close is closed, however late; a closed round is always settled, never refunded.
/// </remarks>
internal sealed partial class SunRongDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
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

    private readonly ISunRongRoundStore _store;
    private readonly IGameSwitches? _switches;
    private readonly SunRongOptions _options;
    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private readonly SunRongMetrics _metrics;
    private readonly SunRongJackpot? _jackpot;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private readonly Lock _drainGate = new();
    private Task? _draining;
    private SunRongLease? _lease;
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

    public SunRongDriver(
        ISunRongRoundStore store,
        IGameSwitches switches,
        SunRongOptions options,
        IRandomSource random,
        TimeProvider time,
        SunRongMetrics metrics,
        ILogger<SunRongDriver> logger,
        SunRongJackpot jackpot)
        : this(store, options, random, time, metrics, logger, Environment.MachineName, LeaseTiming.Production, switches ?? throw new ArgumentNullException(nameof(switches)), jackpot)
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    /// <param name="jackpot">The game's jackpot: while it runs, a close adds the round to the pool and decides its ask; null in tests.</param>
    internal SunRongDriver(
        ISunRongRoundStore store,
        SunRongOptions options,
        IRandomSource random,
        TimeProvider time,
        SunRongMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        SunRongJackpot? jackpot = null)
    {
        _store = store;
        _switches = switches;
        _jackpot = jackpot;
        _options = options;
        _random = random;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public SunRongLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Two loops — the steps, and the lease's keeper on its own clock — started and supervised here (as <see cref="RoundDriver.StartAsync"/>).</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Sun Rong's round driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its round over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Stop stepping, then hand the round over — or, with nobody to take it, end it (as <see cref="RoundDriver.DrainAsync"/>). Once: a
    /// second call waits for the first.
    /// </summary>
    public Task DrainAsync(CancellationToken cancellationToken)
    {
        lock (_drainGate)
        {
            return _draining ??= DrainOnceAsync(cancellationToken);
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

    private async Task DrainOnceAsync(CancellationToken cancellationToken)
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
    private async Task SayHowTheRoundWasLeftAsync(SunRongLease lease, Draining drain, CancellationToken cancellationToken)
    {
        SunRongStanding standing;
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
            var why = round.Status == SunRongRoundStatus.Voiding ? "it is frozen" : "it was still open past its close time when the lease was taken";
            Log.DrainedToARefund(_logger, lease.Epoch, round.Gn, round.Status, why);
        }
        else if (!mine)
        {
            Log.DrainedElsewhere(_logger, lease.Epoch, round.Gn, round.Status);
        }
        else if (round.Status is SunRongRoundStatus.Settled or SunRongRoundStatus.Voided)
        {
            Log.DrainedEnded(_logger, round.Gn, round.Status);
        }
        else
        {
            Log.DrainedLive(_logger, round.Gn, round.Status, lease.Epoch);
        }
    }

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
    private async Task HandOverOrEndAsync(SunRongLease lease, Draining drain, CancellationToken cancellationToken)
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
    private async Task<TimeSpan?> DrainStepAsync(SunRongLease lease, SunRongRoundRecord? round, Draining drain, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (round is { Status: SunRongRoundStatus.Open } && round.Times.Closes - now < HandOverGuard && drain.GaveUpClosing != round.Id)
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
            if (round is { Status: SunRongRoundStatus.Open } overdue && now >= overdue.Times.Closes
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
    private void GiveUp(SunRongLease lease)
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
                    if (Passes(ex))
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

    private Task<bool> RenewWithinBudgetAsync(SunRongLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>A round due to close: refunded when no driver was there at its close time, closed otherwise (freeze asked first, as Tài Xỉu's).</summary>
    private async Task<bool> CloseOrRefundMissedAsync(SunRongLease lease, SunRongRoundRecord round, CancellationToken cancellationToken)
    {
        if (await _store.FreezeMissedCloseAsync(lease, round.Id, cancellationToken))
        {
            Log.MissedClose(_logger, round.Gn);
            _metrics.Transition("freeze");
            return true;
        }

        // 🔴 Drawn now, as the betting ends: nothing keeps the turn before the statement that writes it, and nothing tells it before
        // that statement is committed. The jackpot's ask is decided in the same transaction.
        var jackpot = _jackpot?.ShownToTheClose(round.Id);
        var close = await _store.CloseAsync(lease, round.Id, Spin.Draw(_random), _options.Schedule, jackpot, cancellationToken);
        if (close.Closed)
        {
            Log.Closed(_logger, round.Gn);
            if (close.Jackpot is { } decided)
            {
                if (decided.Status == JackpotPopStatus.Popped)
                {
                    Log.JackpotPopped(_logger, round.Gn, decided.Id, decided.Amount ?? 0);
                }
                else
                {
                    Log.JackpotCancelled(_logger, round.Gn, decided.Id, decided.Reason ?? string.Empty);
                }
            }

            _metrics.Transition("close");
            return true;
        }

        return false;
    }

    /// <summary>The one step due now, if any; returns how long until the next one.</summary>
    private async Task<TimeSpan> StepAsync(SunRongLease lease, CancellationToken stop)
    {
        var round = await _store.ReadLatestRoundAsync(stop);
        var now = _time.GetUtcNow();
        switch (round)
        {
            case null:
            case { Status: SunRongRoundStatus.Voided }:
                return await OpenAsync(lease, stop);

            case { Status: SunRongRoundStatus.Settled }:
                // This host's clock only says when to ask: the database opens no round before the last one has ended.
                return now < round.Times.Ends ? round.Times.Ends - now : await OpenAsync(lease, stop);

            case { Status: SunRongRoundStatus.Open }:
                if (now < round.Times.Closes)
                {
                    return round.Times.Closes - now;
                }

                return await CloseOrRefundMissedAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            case { Status: SunRongRoundStatus.Closed }:
                if (now < round.Times.Settles)
                {
                    return round.Times.Settles - now;
                }

                // Held to the database's clock by the statement: a host whose clock runs ahead is told "not yet".
                return await SettleAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            case { Status: SunRongRoundStatus.Voiding }:
                return await VoidAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            default:
                throw new InvalidOperationException($"Sun Rong round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    private async Task<bool> SettleAsync(SunRongLease lease, SunRongRoundRecord round, CancellationToken cancellationToken)
    {
        if (!await _store.SettleAsync(lease, round.Id, cancellationToken))
        {
            return false;
        }

        // The result is out: the client's wheel rests on it as this is written.
        Log.Settled(_logger, round.Gn, round.Turn?.Gem, round.Turn?.Source);
        _metrics.Transition("settle");
        return true;
    }

    private async Task<bool> VoidAsync(SunRongLease lease, SunRongRoundRecord round, CancellationToken cancellationToken)
    {
        if (!await _store.VoidAsync(lease, round.Id, cancellationToken))
        {
            return false;
        }

        Log.Voided(_logger, round.Gn);
        _metrics.Transition("void");
        return true;
    }

    /// <summary>
    /// Asks the database for the next round. Refused — not yet due, the lease just lost — the turn comes back at once; refused because
    /// the game is closed by its switch, it comes back every <see cref="PausedPoll"/>.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(SunRongLease lease, CancellationToken stop)
    {
        if (await _store.OpenAsync(lease, _options.Schedule, _options.MinimumStake, _options.MaximumStake, stop) is not { } opened)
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
    /// The game stops with nobody to take it: one step towards no round left live (as Rồng Hổ's EndRoundAsync) — an open round is
    /// refunded unless the database holds it due to close (then closed here), a frozen one refunded, a closed one settled WHEN IT IS
    /// DUE: never before the client's wheel rests.
    /// </summary>
    private async Task<TimeSpan?> EndRoundAsync(SunRongLease lease, SunRongRoundRecord? round, CancellationToken cancellationToken)
    {
        switch (round)
        {
            case null:
            case { Status: SunRongRoundStatus.Settled or SunRongRoundStatus.Voided }:
                return null;

            case { Status: SunRongRoundStatus.Open } open:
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

            case { Status: SunRongRoundStatus.Voiding } frozen:
                return await VoidAsync(lease, frozen, cancellationToken) ? TimeSpan.Zero : Recheck;

            case { Status: SunRongRoundStatus.Closed } closed:
                var due = closed.Times.Settles - _time.GetUtcNow();
                if (due > TimeSpan.Zero)
                {
                    return due < HandOverPoll ? due : HandOverPoll;
                }

                return await SettleAsync(lease, closed, cancellationToken) ? TimeSpan.Zero : Recheck;

            default:
                throw new InvalidOperationException($"Sun Rong round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>What one drain has established so far — each of it from an answer of the database (as Tài Xỉu's Draining).</summary>
    private sealed class Draining
    {
        private bool _read;
        private SunRongRoundRecord? _round;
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

        public void Read(SunRongRoundRecord? round)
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: this host ({Host}) drives the rounds now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: round #{Gn} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, long gn, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: paused — the game's switch was closed by {By} at {At:o} ({Note}); no round is opened until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong: the game {GameId} has no row in game.game_switch, so the database opens no round for it; the migration that adds the game inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: the game's switch is open again; the game goes on with round #{Gn}")]
        public static partial void GoesOn(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: round #{Gn} popped the jackpot (ask {AskId}, {Amount} shared to everyone on its colour — LAB ONLY)")]
        public static partial void JackpotPopped(ILogger logger, long gn, long askId, long amount);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: round #{Gn} cancelled its jackpot ask {AskId}: {Reason}")]
        public static partial void JackpotCancelled(ILogger logger, long gn, long askId, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: round #{Gn} closed")]
        public static partial void Closed(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: round #{Gn} settled on {Gem} ({Source})")]
        public static partial void Settled(ILogger logger, long gn, Gem? gem, SunRongTurnSource? source);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: round #{Gn} voided and refunded")]
        public static partial void Voided(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: round #{Gn} was still open past its close with no driver to close it; frozen to be refunded")]
        public static partial void MissedClose(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: lease epoch {Epoch} was taken by another host; it may have been on offer — this host's offer of it got no answer; this one stops driving")]
        public static partial void TakenPerhapsOnOffer(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: nobody took lease epoch {Epoch}; ending the round before the host exits")]
        public static partial void NoSuccessor(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: round #{Gn} could not be closed: for {Waited} the database answered that it is not due; the drain goes on with it open")]
        public static partial void NotClosed(ILogger logger, long gn, TimeSpan waited);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: drain done: lease epoch {Epoch} is another host's now; round #{Gn} was {Status} and goes on there")]
        public static partial void DrainedElsewhere(ILogger logger, long epoch, long gn, SunRongRoundStatus status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: drain done: lease epoch {Epoch} is another host's now; round #{Gn} was {Status} and its new holder can only refund it: {Why}")]
        public static partial void DrainedToARefund(ILogger logger, long epoch, long gn, SunRongRoundStatus status, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: drain done: lease epoch {Epoch} is another host's now; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedElsewhereUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: drain done: round #{Gn} is {Status}; no round is left live")]
        public static partial void DrainedEnded(ILogger logger, long gn, SunRongRoundStatus status);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sun Rong: drain done: lease epoch {Epoch}, and the game has no round yet")]
        public static partial void DrainedNoRound(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong: drain done with round #{Gn} still {Status}: lease epoch {Epoch} is still this host's and the round was not ended")]
        public static partial void DrainedLive(ILogger logger, long gn, SunRongRoundStatus status, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong: drain done, lease epoch {Epoch}; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sun Rong: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
