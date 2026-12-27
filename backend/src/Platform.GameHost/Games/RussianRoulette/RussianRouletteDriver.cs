using Games.RussianRoulette;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// Drives Russian Roulette's rounds from the host that holds its lease (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §4): every host runs one; one holds the
/// lease and drives, the others keep asking for it. A turn reads the game's newest round and takes the ONE step that is due — open, close,
/// settle, freeze or void — each a transition the database applies only from the status it expects and only for the lease's epoch.
/// </summary>
/// <remarks>
/// Bát Môn 601's driver (itself Keno 2415's), chapter and verse (its lease, keeper, self-fence, hand-over and drain are Tài Xỉu's
/// <see cref="RoundDriver"/>, every reason written there), over this game's own store:
/// <list type="bullet">
/// <item><b>Open</b>: the schedule (bets close at 17 s, settled at 20 s: contract §4) and the round's commitment — its outcome drawn, its
///   key, the hash 8005 publishes (<see cref="IRussianRouletteRoundStore.OpenAsync"/>; contract §7).</item>
/// <item><b>Close</b>: at the round's close time, in the close's own transaction, the outcome shown, the jackpot's reels and 🔴 the show's
///   end — the admin's set result, a jackpot popped, auto-lose, or the draw of the open
///   (<see cref="IRussianRouletteRoundStore.CloseAsync"/>), each marked with where it came from —, said in a line here when a lever chose
///   it. The show's length is the live chamber's and seven seconds more when the round popped (RoundSchedule.ShowsFor), so the round's end
///   is known only once the outcome is: the close writes it, no earlier. What the virtual table showed goes with it, for the jackpot alone
///   (<see cref="RussianRouletteVirtualTable.ShownToTheClose"/>).</item>
/// <item><b>Settle</b>: at the round's settlement time, held to the database's clock by the statement — a popped round's shares first; the
///   narrator tells the result once it reads the round settled — after the COMMIT.</item>
/// <item><b>Next</b>: once the round has ended, on the database's clock.</item>
/// </list>
/// Recovery as Keno 2415's: a round whose close no driver was present for is refunded whole; one whose driver held the lease at its close is
/// closed, however late; a closed round is always settled.
/// </remarks>
internal sealed partial class RussianRouletteDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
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

    private readonly IRussianRouletteRoundStore _store;
    private readonly IGameSwitches? _switches;
    private readonly RussianRouletteVirtualTable? _table;
    private readonly TimeProvider _time;
    private readonly RussianRouletteMetrics _metrics;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private RussianRouletteLease? _lease;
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

    public RussianRouletteDriver(
        IRussianRouletteRoundStore store,
        IGameSwitches switches,
        TimeProvider time,
        RussianRouletteMetrics metrics,
        ILogger<RussianRouletteDriver> logger,
        RussianRouletteVirtualTable table)
        : this(
            store,
            time,
            metrics,
            logger,
            Environment.MachineName,
            LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)),
            table ?? throw new ArgumentNullException(nameof(table)))
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    /// <param name="table">The virtual table, whose shown stakes a close puts into the jackpot; null in tests.</param>
    internal RussianRouletteDriver(
        IRussianRouletteRoundStore store,
        TimeProvider time,
        RussianRouletteMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        RussianRouletteVirtualTable? table = null)
    {
        _store = store;
        _switches = switches;
        _table = table;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public RussianRouletteLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Two loops — the steps, and the lease's keeper on its own clock — started and supervised here (as <see cref="RoundDriver.StartAsync"/>).</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Russian Roulette's round driver", stopSteps, _drive, _keep);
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
    private async Task SayHowTheRoundWasLeftAsync(RussianRouletteLease lease, Draining drain, CancellationToken cancellationToken)
    {
        RussianRouletteStanding standing;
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
            var why = round.Status == RussianRouletteRoundStatus.Voiding ? "it is frozen" : "it was still open past its close time when the lease was taken";
            Log.DrainedToARefund(_logger, lease.Epoch, round.Counter, round.Status, why);
        }
        else if (!mine)
        {
            Log.DrainedElsewhere(_logger, lease.Epoch, round.Counter, round.Status);
        }
        else if (round.Status is RussianRouletteRoundStatus.Settled or RussianRouletteRoundStatus.Voided)
        {
            Log.DrainedEnded(_logger, round.Counter, round.Status);
        }
        else
        {
            Log.DrainedLive(_logger, round.Counter, round.Status, lease.Epoch);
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
    private async Task HandOverOrEndAsync(RussianRouletteLease lease, Draining drain, CancellationToken cancellationToken)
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
    private async Task<TimeSpan?> DrainStepAsync(RussianRouletteLease lease, RussianRouletteRoundRecord? round, Draining drain, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (round is { Status: RussianRouletteRoundStatus.Open } && round.ClosesAt - now < HandOverGuard && drain.GaveUpClosing != round.Id)
        {
            drain.WaitAgain();
            if (now < round.ClosesAt)
            {
                var due = round.ClosesAt - now;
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

            Log.NotClosed(_logger, round.Counter, HandOverGuard);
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
            if (round is { Status: RussianRouletteRoundStatus.Open } overdue && now >= overdue.ClosesAt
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
    private void GiveUp(RussianRouletteLease lease)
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

    private Task<bool> RenewWithinBudgetAsync(RussianRouletteLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>A round due to close: refunded when no driver was there at its close time, closed otherwise (freeze asked first, as Tài Xỉu's).</summary>
    private async Task<bool> CloseOrRefundMissedAsync(RussianRouletteLease lease, RussianRouletteRoundRecord round, CancellationToken cancellationToken)
    {
        if (await _store.FreezeMissedCloseAsync(lease, round.Id, cancellationToken))
        {
            Log.MissedClose(_logger, round.Counter);
            _metrics.Transition("freeze");
            return true;
        }

        var close = await _store.CloseAsync(lease, round.Id, _table is { } table ? table.ShownToTheClose(round) : JackpotClose.Nothing, cancellationToken);
        if (close.Closed)
        {
            Log.Closed(_logger, round.Counter);
            _metrics.Transition("close");
            if (close.Source is { } source && source != ResultSource.Drawn)
            {
                Log.Steered(_logger, round.Counter, source);
                _metrics.Transition("steer");
            }

            return true;
        }

        return false;
    }

    /// <summary>The one step due now, if any; returns how long until the next one.</summary>
    private async Task<TimeSpan> StepAsync(RussianRouletteLease lease, CancellationToken stop)
    {
        var round = await _store.ReadLatestRoundAsync(stop);
        var now = _time.GetUtcNow();
        switch (round)
        {
            case null:
            case { Status: RussianRouletteRoundStatus.Voided }:
                return await OpenAsync(lease, stop);

            case { Status: RussianRouletteRoundStatus.Settled }:
                // This host's clock only says when to ask: the database opens no round before the last one has ended. A settled round has
                // its end — its close wrote it (ck_russianroulette_round_ends).
                var endsAt = round.EndsAt
                    ?? throw new InvalidOperationException($"Russian Roulette round {round.Id} is settled and its row shows no end.");
                return now < endsAt ? endsAt - now : await OpenAsync(lease, stop);

            case { Status: RussianRouletteRoundStatus.Open }:
                if (now < round.ClosesAt)
                {
                    return round.ClosesAt - now;
                }

                return await CloseOrRefundMissedAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            case { Status: RussianRouletteRoundStatus.Closed }:
                if (now < round.SettlesAt)
                {
                    return round.SettlesAt - now;
                }

                // Held to the database's clock by the statement: a host whose clock runs ahead is told "not yet".
                if (await _store.SettleAsync(lease, round.Id, stop))
                {
                    Log.Settled(_logger, round.Counter);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: RussianRouletteRoundStatus.Voiding }:
                if (await _store.VoidAsync(lease, round.Id, stop))
                {
                    Log.Voided(_logger, round.Counter);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"Russian Roulette round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>
    /// Asks the database for the next round. Refused — not yet due, the lease just lost — the turn comes back at once; refused
    /// because the game is closed by its switch, it comes back every <see cref="PausedPoll"/>.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(RussianRouletteLease lease, CancellationToken stop)
    {
        if (await _store.OpenAsync(lease, stop) is not { } opened)
        {
            return await IsPausedAsync(stop) ? PausedPoll : Recheck;
        }

        if (Interlocked.Exchange(ref _paused, 0) == 1)
        {
            Log.GoesOn(_logger, opened.Counter);
        }

        Log.Opened(_logger, opened.Counter, opened.Id);
        _metrics.Transition("open");
        return TimeSpan.Zero;
    }

    private async Task<bool> IsPausedAsync(CancellationToken stop)
    {
        if (_switches is null)
        {
            return false;
        }

        var state = await _switches.ReadAsync(RussianRouletteGame.GameId, stop);
        if (state is { Open: true })
        {
            return false;
        }

        if (Interlocked.Exchange(ref _paused, 1) == 0)
        {
            if (state is null)
            {
                Log.NoSwitch(_logger, RussianRouletteGame.GameId);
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
    private async Task<TimeSpan?> EndRoundAsync(RussianRouletteLease lease, RussianRouletteRoundRecord? round, CancellationToken cancellationToken)
    {
        switch (round)
        {
            case null:
            case { Status: RussianRouletteRoundStatus.Settled or RussianRouletteRoundStatus.Voided }:
                return null;

            case { Status: RussianRouletteRoundStatus.Open } open:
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

            case { Status: RussianRouletteRoundStatus.Voiding } frozen:
                if (await _store.VoidAsync(lease, frozen.Id, cancellationToken))
                {
                    Log.Voided(_logger, frozen.Counter);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: RussianRouletteRoundStatus.Closed } closed:
                var due = closed.SettlesAt - _time.GetUtcNow();
                if (due > TimeSpan.Zero)
                {
                    return due < HandOverPoll ? due : HandOverPoll;
                }

                if (await _store.SettleAsync(lease, closed.Id, cancellationToken))
                {
                    Log.Settled(_logger, closed.Counter);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"Russian Roulette round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>What one drain has established so far — each of it from an answer of the database (as Tài Xỉu's Draining).</summary>
    private sealed class Draining
    {
        private bool _read;
        private RussianRouletteRoundRecord? _round;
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

        public string LastRead => !_read ? "nothing" : _round is null ? "no round" : $"round #{_round.Counter} {_round.Status}";

        public void Read(RussianRouletteRoundRecord? round)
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: this host ({Host}) drives the rounds now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: round #{Counter} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, long counter, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: paused — the game's switch was closed by {By} at {At:o} ({Note}); no round is opened until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "Russian Roulette: game {GameId} has no row in game.game_switch, so the database opens no round for it; migration V930 inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: the game's switch is open again; the game goes on with round #{Counter}")]
        public static partial void GoesOn(ILogger logger, long counter);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: round #{Counter} closed")]
        public static partial void Closed(ILogger logger, long counter);

        // Never the result: this is written at the close, before it is published (contract §7) — the admin's board shows it once closed.
        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: round #{Counter}: the {Source} lever chose its result")]
        public static partial void Steered(ILogger logger, long counter, ResultSource source);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: round #{Counter} settled")]
        public static partial void Settled(ILogger logger, long counter);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: round #{Counter} voided and refunded")]
        public static partial void Voided(ILogger logger, long counter);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: round #{Counter} was still open past its close with no driver to close it; frozen to be refunded")]
        public static partial void MissedClose(ILogger logger, long counter);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: lease epoch {Epoch} was taken by another host; it may have been on offer — this host's offer of it got no answer; this one stops driving")]
        public static partial void TakenPerhapsOnOffer(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: nobody took lease epoch {Epoch}; ending the round before the host exits")]
        public static partial void NoSuccessor(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: round #{Counter} could not be closed: for {Waited} the database answered that it is not due; the drain goes on with it open")]
        public static partial void NotClosed(ILogger logger, long counter, TimeSpan waited);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: drain done: lease epoch {Epoch} is another host's now; round #{Counter} was {Status} and goes on there")]
        public static partial void DrainedElsewhere(ILogger logger, long epoch, long counter, RussianRouletteRoundStatus status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: drain done: lease epoch {Epoch} is another host's now; round #{Counter} was {Status} and its new holder can only refund it: {Why}")]
        public static partial void DrainedToARefund(ILogger logger, long epoch, long counter, RussianRouletteRoundStatus status, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: drain done: lease epoch {Epoch} is another host's now; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedElsewhereUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: drain done: round #{Counter} is {Status}; no round is left live")]
        public static partial void DrainedEnded(ILogger logger, long counter, RussianRouletteRoundStatus status);

        [LoggerMessage(Level = LogLevel.Information, Message = "Russian Roulette: drain done: lease epoch {Epoch}, and the game has no round yet")]
        public static partial void DrainedNoRound(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Russian Roulette: drain done with round #{Counter} still {Status}: lease epoch {Epoch} is still this host's and the round was not ended")]
        public static partial void DrainedLive(ILogger logger, long counter, RussianRouletteRoundStatus status, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "Russian Roulette: drain done, lease epoch {Epoch}; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedUnread(ILogger logger, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Russian Roulette: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
