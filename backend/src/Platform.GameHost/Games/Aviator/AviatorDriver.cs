using Games.Aviator;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Aviator;

/// <summary>
/// Drives Aviator's rounds from the host that holds its game's lease (docs/THIET-KE-AVIATOR.md §8.1). Every host runs one; one holds the
/// lease and drives, the others keep asking for it. A turn reads the newest round and takes the ONE step that is due, each a transition
/// the database applies only from the status it expects and only for the lease's epoch. The lease's keeper, its self-fence and its
/// hand-over are Tài Xỉu's (<see cref="RoundDriver"/>: every reason is written there).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Fly</b>: the crash point is drawn HERE, with the bets closed, from the cryptographic source. A refused attempt keeps
///   nothing: the next draws anew. It is never logged before the crash.</item>
/// <item><b>In flight</b>: the beat pays the automatic rates the bird has reached (<see cref="AutoBeat"/>), whatever socket their player
///   has; the crash pays what the beat has not reached. 🔴 Each beat reads the round again: the admin may have moved the crash (§15).</item>
/// <item><b>Recovery</b>: a lease taken after its holder died starts a new custody, and the database refuses that driver the round's next
///   step: it freezes the round, and refunds what is still open (§9). A lease handed over keeps its custody: the flight goes on.</item>
/// </list>
/// </remarks>
internal sealed partial class AviatorDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>How often a flight's automatic rates are looked at: at 2.00 the rate climbs about one hundredth in 90 ms.</summary>
    public static readonly TimeSpan AutoBeat = TimeSpan.FromMilliseconds(100);

    /// <summary>How long a draining driver waits for another host to take the lease it offered.</summary>
    public static readonly TimeSpan HandOverWait = RoundDriver.HandOverWait;

    private static readonly TimeSpan HandOverPoll = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan PausedPoll = RoundDriver.PausedPoll;
    internal static readonly TimeSpan DisposalWait = RoundDriver.DisposalWait;

    private readonly IAviatorRoundStore _store;
    private readonly IAviatorJackpotClose? _jackpot;
    private readonly IGameSwitches? _switches;
    private readonly AviatorOptions _options;
    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private readonly AviatorMetrics _metrics;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private readonly Lock _drainGate = new();
    private Task? _draining;
    private AviatorLease? _lease;
    private long _renewedAt;
    private int _fenced;
    private int _paused;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _steppingStopped;
    private int _stopped;
    private int _disposed;

    // The round whose custody this driver has asked about, under which lease: once is enough, the lease's stamp does not move.
    private (long Round, long Epoch) _custodyAsked;

    public AviatorDriver(
        IAviatorRoundStore store,
        IGameSwitches switches,
        AviatorOptions options,
        IRandomSource random,
        TimeProvider time,
        AviatorMetrics metrics,
        ILogger<AviatorDriver> logger,
        IAviatorJackpotClose? jackpot)
        : this(store, options, random, time, metrics, logger, Environment.MachineName, LeaseTiming.Production, switches ?? throw new ArgumentNullException(nameof(switches)), jackpot)
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    /// <param name="jackpot">The version's jackpot: while it runs, a take-off decides its ask over what the virtual table showed; null for a version without one, and in tests.</param>
    internal AviatorDriver(
        IAviatorRoundStore store,
        AviatorOptions options,
        IRandomSource random,
        TimeProvider time,
        AviatorMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        IAviatorJackpotClose? jackpot = null)
    {
        _store = store;
        _jackpot = jackpot;
        _switches = switches;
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
    public AviatorLease? Lease => Volatile.Read(ref _lease);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Aviator's round driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its round over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Stop stepping, then hand the round over, or with nobody to take it refund it (CLAUDE.md §8). Once.</summary>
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
                await HandOverOrEndAsync(lease, cancellationToken);
            }
        }
        finally
        {
            await StopDrivingAsync(cancellationToken);
        }
    }

    private async Task HandOverOrEndAsync(AviatorLease lease, CancellationToken cancellationToken)
    {
        var offered = false;
        var waitedSince = _time.GetTimestamp();
        var noSuccessor = false;
        while (true)
        {
            TimeSpan wait;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Lease != lease || !await RenewWithinBudgetAsync(lease, cancellationToken))
                {
                    GiveUp(lease);
                    return;
                }

                if (!offered)
                {
                    offered = await WithinBudgetAsync(token => _store.OfferLeaseAsync(lease, token), cancellationToken);
                    waitedSince = _time.GetTimestamp();
                    if (offered)
                    {
                        _metrics.Lease("offered");
                    }

                    wait = offered ? HandOverPoll : Recheck;
                }
                else if (!noSuccessor && _time.GetElapsedTime(waitedSince) < HandOverWait)
                {
                    wait = HandOverPoll;
                }
                else
                {
                    if (!noSuccessor)
                    {
                        noSuccessor = true;
                        Log.NoSuccessor(_logger, lease.Epoch);
                    }

                    var round = await WithinBudgetAsync(_store.ReadLatestRoundAsync, cancellationToken);
                    if (await EndRoundAsync(lease, round, cancellationToken) is not { } next)
                    {
                        Log.DrainDone(_logger, round?.Gn ?? 0, round?.Status);
                        return;
                    }

                    wait = next;
                }
            }
            catch (Exception ex) when (Passes(ex) && !cancellationToken.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                }

                wait = AfterFailure;
            }

            await Task.Delay(wait, _time, cancellationToken);
        }
    }

    /// <summary>The game stops with nobody to take it: anything live is frozen and refunded; a flight past its crash is settled, as it is owed.</summary>
    private async Task<TimeSpan?> EndRoundAsync(AviatorLease lease, AviatorRoundRecord? round, CancellationToken cancellationToken)
    {
        switch (round)
        {
            case null:
            case { Status: AviatorRoundStatus.Settled or AviatorRoundStatus.Voided }:
                return null;

            case { Status: AviatorRoundStatus.Voiding }:
                return await VoidAsync(lease, round, cancellationToken);

            default:
                // Owed if the crash has passed: the statement decides on the database's clock.
                if (round.IsFlying && await SettleAsync(lease, round, cancellationToken))
                {
                    return TimeSpan.Zero;
                }

                if (await _store.FreezeForDrainAsync(lease, round.Id, cancellationToken))
                {
                    _metrics.Transition("freeze");
                    return TimeSpan.Zero;
                }

                return Recheck;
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

    private void GiveUp(AviatorLease lease)
    {
        if (Interlocked.CompareExchange(ref _lease, null, lease) == lease)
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

    private Task<bool> RenewWithinBudgetAsync(AviatorLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>The one step due now, if any; returns how long until the next one. This host's clock only says when to ask: the statements decide on the database's.</summary>
    private async Task<TimeSpan> StepAsync(AviatorLease lease, CancellationToken stop)
    {
        var round = await _store.ReadLatestRoundAsync(stop);
        var now = _time.GetUtcNow();
        switch (round)
        {
            case null:
                return await OpenAsync(lease, stop);

            case { Status: AviatorRoundStatus.Settled or AviatorRoundStatus.Voided }:
                return now < round.NextAt ? round.NextAt.Value - now : await OpenAsync(lease, stop);

            case { Status: AviatorRoundStatus.Open }:
                if (now < round.ClosesAt)
                {
                    return round.ClosesAt - now;
                }

                if (await FreezeAbsentAsync(lease, round, stop))
                {
                    return TimeSpan.Zero;
                }

                if (await _store.CloseAsync(lease, round.Id, stop))
                {
                    _metrics.Transition("close");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: AviatorRoundStatus.Closed, FlyingAt: null }:
                if (now < round.FliesAt)
                {
                    return round.FliesAt - now;
                }

                if (await FreezeAbsentAsync(lease, round, stop))
                {
                    return TimeSpan.Zero;
                }

                // 🔴 Drawn now: bets are closed, and nothing keeps it before this statement. The jackpot's ask is decided in the same one.
                var draw = new AviatorFlightDraw(CrashPoint.Draw(_random, _options.EdgeBp, _options.Version.Curve.Cap), _random.NextBelow(100));
                var jackpot = _jackpot is { On: true } on ? on.ShownToTheClose(round.Id) : null;
                if (await _store.FlyAsync(lease, round.Id, draw, jackpot, stop))
                {
                    _metrics.Transition("fly");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: AviatorRoundStatus.Closed }:
                return await FlightStepAsync(lease, round, now, stop);

            case { Status: AviatorRoundStatus.Voiding }:
                return await VoidAsync(lease, round, stop) ?? Recheck;

            default:
                throw new InvalidOperationException($"Aviator round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    private async Task<TimeSpan> FlightStepAsync(AviatorLease lease, AviatorRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        // A driver that did not hold this round from its take-off does not settle it: it never saw it fly (§9). Asked once.
        if (_custodyAsked != (round.Id, lease.Epoch))
        {
            if (await FreezeAbsentAsync(lease, round, stop))
            {
                return TimeSpan.Zero;
            }

            _custodyAsked = (round.Id, lease.Epoch);
        }

        var paid = await _store.PayDueAutoCashOutsAsync(round.Id, stop);
        if (paid.Count > 0)
        {
            _metrics.CashOut("automatic");
        }

        var left = round.CrashAt!.Value - now;
        if (left > TimeSpan.Zero)
        {
            return left < AutoBeat ? left : AutoBeat;
        }

        if (await SettleAsync(lease, round, stop))
        {
            return TimeSpan.Zero;
        }

        // Refused: not yet on the database's clock; or this custody began after the flight (this driver stood still past its own lease and took it
        // back), which the answer cached above no longer knows. Asked again: a round never hangs on it.
        return await FreezeAbsentAsync(lease, round, stop) ? TimeSpan.Zero : TimeSpan.FromMilliseconds(5);
    }

    private async Task<bool> SettleAsync(AviatorLease lease, AviatorRoundRecord round, CancellationToken cancellationToken)
    {
        if (!await _store.SettleAsync(lease, round.Id, cancellationToken))
        {
            return false;
        }

        Log.Settled(_logger, round.Gn, round.CrashRate ?? 0);
        _metrics.Transition("settle");
        return true;
    }

    private async Task<bool> FreezeAbsentAsync(AviatorLease lease, AviatorRoundRecord round, CancellationToken cancellationToken)
    {
        if (!await _store.FreezeAbsentAsync(lease, round.Id, cancellationToken))
        {
            return false;
        }

        Log.Absent(_logger, round.Gn);
        _metrics.Transition("freeze");
        return true;
    }

    private async Task<TimeSpan?> VoidAsync(AviatorLease lease, AviatorRoundRecord round, CancellationToken cancellationToken)
    {
        if (!await _store.VoidAsync(lease, round.Id, cancellationToken))
        {
            return Recheck;
        }

        Log.Voided(_logger, round.Gn);
        _metrics.Transition("void");
        return TimeSpan.Zero;
    }

    /// <summary>Asks the database for the next round, with its sky's seed. Refused because the game is closed by its switch, the turn comes back every <see cref="PausedPoll"/>.</summary>
    private async Task<TimeSpan> OpenAsync(AviatorLease lease, CancellationToken stop)
    {
        if (await _store.OpenAsync(lease, _options.Schedule, RoundSeed.Draw(_random), stop) is not { } opened)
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
            Log.Paused(_logger, state?.ChangedBy ?? "no row", state?.Note ?? "no note", PausedPoll);
        }

        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Aviator: this host ({Host}) drives the rounds now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Aviator: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Aviator: round #{Gn} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, long gn, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Aviator: paused - the game's switch is closed by {By} ({Note}); no round opens until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Information, Message = "Aviator: the game's switch is open again; the game goes on with round #{Gn}")]
        public static partial void GoesOn(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "Aviator: round #{Gn} settled at {CrashRate}")]
        public static partial void Settled(ILogger logger, long gn, int crashRate);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator: round #{Gn} voided and refunded")]
        public static partial void Voided(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator: round #{Gn} was live with no driver present at its next step; frozen to be refunded")]
        public static partial void Absent(ILogger logger, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator: nobody took lease epoch {Epoch}; ending the round before the host exits")]
        public static partial void NoSuccessor(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Aviator: drain done, round #{Gn} left {Status}")]
        public static partial void DrainDone(ILogger logger, long gn, AviatorRoundStatus? status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
