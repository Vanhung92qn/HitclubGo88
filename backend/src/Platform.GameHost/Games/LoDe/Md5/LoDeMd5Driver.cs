using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// Drives Siêu Tốc MD5's three streams (2303; docs/cong/go88/HOP-DONG-LO-DE.md §6.2, §7, §8) from the host that holds the game's lease.
/// Every host runs one; one holds the lease and drives, the others keep asking for it. A turn reads the game's draws still to end — open,
/// closed, and scheduled ones whose time to open has come — with the database's clock, and takes in each stream the steps that are due,
/// each a transition the database applies only from the status it expects, at its time on its own clock, for the lease's epoch:
/// <list type="bullet">
/// <item><b>Close</b> once a draw's close has come (its sheet was drawn at its opening: nothing is decided now), then <b>settle</b> it in
///   the same turn — its settlement time is its close — and only then open the next: the frame 201 of a draw comes before the 200 of the
///   next, as the contract's table has them. A settlement that fails is asked again (the settlement loop), the stream goes on.</item>
/// <item><b>Void</b> a scheduled draw whose close has come while it never opened (the switch closed, nobody driving): the tickets bought
///   ahead for it are refunded, cost for cost, in one ledger transaction — never left in its escrow.</item>
/// <item><b>Open</b> the draw the schedule has open now, when the stream has none, WITH its sheet and commitment
///   (<see cref="LoDeMd5Store.OpenAsync"/>): a draw scheduled already by a ticket bought ahead opens 0 → 1, any other is inserted
///   open.</item>
/// </list>
/// A stream's failure is said and asked again; the other streams go on.
/// </summary>
/// <remarks>
/// The lease, its keeper on its own clock, the self-fence and the drain are Lô Đề Nhanh's driver's (<c>LoDeSieuTocDriver</c>, itself
/// Tài Xỉu's <see cref="RoundDriver"/>'s), unchanged in what they do. A missed close costs nothing but time: no ticket is taken after a
/// draw's close — the database refuses it on its own clock — and its sheet was committed at its opening, so a draw closed late is settled
/// on the very sheet its md5 promised. A draw that never opened has no sheet and no md5: it is refunded.
/// </remarks>
internal sealed partial class LoDeMd5Driver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>How long a draining driver keeps the draws moving while it waits for another host to take its offered lease.</summary>
    public static readonly TimeSpan HandOverWait = RoundDriver.HandOverWait;

    private static readonly TimeSpan HandOverPoll = TimeSpan.FromMilliseconds(200);
    internal static readonly TimeSpan DisposalWait = RoundDriver.DisposalWait;
    private static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(1);

    /// <summary>A settlement that failed is not asked again before this: its next attempt may wait out a lock again.</summary>
    internal static readonly TimeSpan SettleBackoff = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan PausedPoll = RoundDriver.PausedPoll;

    private readonly LoDeDrawStore _store;
    private readonly LoDeMd5Store _md5;
    private readonly IGameSwitches? _switches;
    private readonly LoDeMd5Options _options;
    private readonly IRandomSource _random;
    private readonly bool _leversOn;
    private readonly BusinessCalendar _calendar;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;

    // The draw each stream's opening was last refused for: refused again, it is asked for every PausedPoll, not every
    // Recheck (a draw of that key exists already — voided, say — and no other can open before the schedule moves on).
    // The step loop's alone: the drain steps only after that loop has ended.
    private readonly Dictionary<string, string> _refused = new(StringComparer.Ordinal);

    // When each closed draw whose settlement failed may be asked again (host timestamps). The step loop's alone, as _refused.
    private readonly Dictionary<long, long> _settleAgainAt = [];
    private LoDeLease? _lease;
    private long _renewedAt;
    private int _fenced;
    private int _paused;
    private long _offeredEpoch;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _steppingStopped;
    private int _stopped;
    private int _disposed;

    public LoDeMd5Driver(
        LoDeDrawStore store,
        LoDeMd5Store md5,
        IGameSwitches switches,
        LoDeMd5Options options,
        IRandomSource random,
        bool leversOn,
        BusinessCalendar calendar,
        TimeProvider time,
        ILogger<LoDeMd5Driver> logger)
        : this(store, md5, options, random, leversOn, calendar, time, logger, Environment.MachineName, LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)))
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    internal LoDeMd5Driver(
        LoDeDrawStore store,
        LoDeMd5Store md5,
        LoDeMd5Options options,
        IRandomSource random,
        bool leversOn,
        BusinessCalendar calendar,
        TimeProvider time,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null)
    {
        _store = store;
        _md5 = md5;
        _switches = switches;
        _options = options;
        _random = random;
        _leversOn = leversOn;
        _calendar = calendar;
        _time = time;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    private static short GameId => LoDeMd5Options.GameId;

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public LoDeLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Two loops — the steps, and the lease's keeper on its own clock — started and supervised here (as <see cref="RoundDriver"/>).</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Lô Đề MD5's draw driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its lease over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Stop stepping, then hand the lease over: offered, the draws kept moving until it is taken or the wait is over.</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await StopSteppingAsync(cancellationToken);
        try
        {
            if (Lease is { } lease)
            {
                await HandOverAsync(lease, cancellationToken);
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

    /// <summary>
    /// One turn: take the lease when this host has none, else the steps that are due; returns how long until the next turn.
    /// The step loop's — and a test's, which turns the driver by hand.
    /// </summary>
    internal async Task<TimeSpan> TurnAsync(CancellationToken stop)
    {
        if (Lease is not { } lease)
        {
            if (await _store.TryAcquireLeaseAsync(GameId, _host, _holder, _timing.Lifetime, stop) is not { } acquired)
            {
                return _timing.Acquire;
            }

            Interlocked.Exchange(ref _renewedAt, _time.GetTimestamp());
            Interlocked.Exchange(ref _fenced, 0);
            Volatile.Write(ref _lease, acquired);
            Log.Acquired(_logger, acquired.Epoch, _host);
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

    /// <summary>
    /// The drain, turn by turn: the lease renewed and offered, the draws stepped as ever — a close that comes during the hand
    /// over is made — until another host takes the lease (its renewal is refused) or <see cref="HandOverWait"/> passes.
    /// </summary>
    private async Task HandOverAsync(LoDeLease lease, CancellationToken cancellationToken)
    {
        var began = _time.GetTimestamp();
        var offered = false;
        while (true)
        {
            TimeSpan wait;
            try
            {
                if (Lease != lease || !await RenewWithinBudgetAsync(lease, cancellationToken))
                {
                    GiveUp(lease);
                    return;
                }

                if (!offered && await WithinBudgetAsync(token => _store.OfferLeaseAsync(lease, token), cancellationToken))
                {
                    offered = true;
                    Interlocked.Exchange(ref _offeredEpoch, lease.Epoch);
                }

                wait = await StepAsync(lease, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                }

                wait = AfterFailure;
            }

            if (_time.GetElapsedTime(began) >= HandOverWait)
            {
                Log.NoSuccessor(_logger, lease.Epoch, HandOverWait);
                return;
            }

            await Task.Delay(wait < HandOverPoll ? wait : HandOverPoll, _time, cancellationToken);
        }
    }

    /// <summary>The database says <paramref name="lease"/> is another holder's: dropped once, and said as what happened.</summary>
    private void GiveUp(LoDeLease lease)
    {
        if (Interlocked.CompareExchange(ref _lease, null, lease) != lease)
        {
            return;
        }

        if (Interlocked.Read(ref _offeredEpoch) == lease.Epoch)
        {
            Log.HandedOver(_logger, lease.Epoch);
        }
        else
        {
            Log.Lost(_logger, lease.Epoch);
        }
    }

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
            }
        }
    }

    private Task<bool> RenewWithinBudgetAsync(LoDeLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>
    /// Every due step, on the database's clock as the read of the draws saw it; how long until the next is due. Every stream first
    /// (its close, settlement, voids and opening), then what a stream the options no longer have left, then every settlement still due
    /// — one that failed in its stream's step, or a draw closed by an earlier holder.
    /// </summary>
    private async Task<TimeSpan> StepAsync(LoDeLease lease, CancellationToken stop)
    {
        var live = await _md5.ReadLiveDrawsAsync(GameId, stop);
        var wait = _timing.Renew;
        var settled = new HashSet<long>();
        foreach (var stream in _options.Streams)
        {
            wait = Min(wait, await GuardedAsync(stream.Key, () => DriveStreamAsync(lease, stream, live, settled, stop), stop));
        }

        foreach (var retired in live.Draws.Where(draw => draw.Status is LoDeDrawStatus.Open or LoDeDrawStatus.Scheduled
                     && _options.Streams.All(stream => stream.Key != draw.Stream)))
        {
            wait = Min(wait, await GuardedAsync(retired.Stream, () => EndRetiredAsync(lease, retired, live.Now, stop), stop));
        }

        // A draw no longer closed is no longer waited for.
        foreach (var gone in _settleAgainAt.Keys.Where(id => !live.Draws.Any(draw => draw.Id == id && draw.Status == LoDeDrawStatus.Closed)).ToList())
        {
            _settleAgainAt.Remove(gone);
        }

        foreach (var closed in live.Draws.Where(draw => draw.Status == LoDeDrawStatus.Closed && !settled.Contains(draw.Id)))
        {
            wait = Min(wait, await SettleAsync(lease, closed, live.Now, stop));
        }

        return wait;
    }

    /// <summary>One stream's step; a failure leaves the other streams to go on, and is asked again after a pause.</summary>
    private async Task<TimeSpan> GuardedAsync(string stream, Func<Task<TimeSpan>> step, CancellationToken stop)
    {
        try
        {
            return await step();
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.StreamFailed(_logger, ex, stream, heldBack);
            }

            return AfterFailure;
        }
    }

    /// <summary>
    /// The stream's open draw closed when due and settled at once; its scheduled draws that never opened and whose close has come voided;
    /// then the draw the schedule has open now opened, in this same turn — or its first, when it has none.
    /// </summary>
    private async Task<TimeSpan> DriveStreamAsync(
        LoDeLease lease, LoDeMd5Stream stream, LoDeLiveDraws live, HashSet<long> settled, CancellationToken stop)
    {
        var now = live.Now;
        if (live.Draws.FirstOrDefault(draw => draw.Stream == stream.Key && draw.Status == LoDeDrawStatus.Open) is { } open)
        {
            if (now < open.ClosesAt)
            {
                return Min(open.ClosesAt - now, await VoidMissedAsync(lease, stream.Key, live, stop));
            }

            // No chooser: its sheet was laid at its opening, and stays.
            if (!await _store.CloseAsync(lease, open.Id, chooser: null, stop))
            {
                return Recheck;
            }

            Log.Closed(_logger, stream.Key, open.DrawKey);
            settled.Add(open.Id);
            await SettleAsync(lease, open with { Status = LoDeDrawStatus.Closed }, now, stop);
        }

        var voids = await VoidMissedAsync(lease, stream.Key, live, stop);
        return Min(voids, await OpenAsync(lease, stream, now, stop));
    }

    /// <summary>
    /// Voids — refunds — each scheduled draw of the stream whose close has come while it was never opened. One that is refused (a sale in
    /// flight held it, a lease just lost) is asked again at the next turn; one that fails is said and asked again after a pause.
    /// </summary>
    private async Task<TimeSpan> VoidMissedAsync(LoDeLease lease, string stream, LoDeLiveDraws live, CancellationToken stop)
    {
        var wait = TimeSpan.MaxValue;
        foreach (var missed in live.Draws.Where(draw => draw.Stream == stream && draw.Status == LoDeDrawStatus.Scheduled && live.Now >= draw.ClosesAt))
        {
            if (await _store.VoidScheduledAsync(lease, missed.Id, stop))
            {
                Log.Voided(_logger, stream, missed.DrawKey);
            }
            else
            {
                wait = Recheck;
            }
        }

        return wait;
    }

    /// <summary>A draw of a stream the options no longer have: an open one closed when due (and settled after), a scheduled one voided at its close.</summary>
    private async Task<TimeSpan> EndRetiredAsync(LoDeLease lease, LoDeDrawRecord draw, DateTimeOffset now, CancellationToken stop)
    {
        if (now < draw.ClosesAt)
        {
            return draw.ClosesAt - now;
        }

        if (draw.Status == LoDeDrawStatus.Scheduled)
        {
            if (!await _store.VoidScheduledAsync(lease, draw.Id, stop))
            {
                return Recheck;
            }

            Log.Voided(_logger, draw.Stream, draw.DrawKey);
            return TimeSpan.MaxValue;
        }

        if (!await _store.CloseAsync(lease, draw.Id, chooser: null, stop))
        {
            return Recheck;
        }

        Log.ClosedRetired(_logger, draw.Stream, draw.DrawKey);
        return TimeSpan.Zero;
    }

    /// <summary>
    /// Settles a closed draw once its settlement time — its close — has come, held to the database's clock by the statement. A settlement
    /// that fails (the escrow refused it, CLAUDE.md rule 16; a lock not had; a database gone) is not asked again before
    /// <see cref="SettleBackoff"/>, and is said each time the throttle lets a line through; it holds up nothing else of the turn.
    /// </summary>
    private async Task<TimeSpan> SettleAsync(LoDeLease lease, LoDeDrawRecord draw, DateTimeOffset now, CancellationToken stop)
    {
        if (now < draw.SettlesAt)
        {
            return draw.SettlesAt - now;
        }

        var at = _time.GetTimestamp();
        if (_settleAgainAt.TryGetValue(draw.Id, out var again) && at < again)
        {
            return _time.GetElapsedTime(at, again);
        }

        try
        {
            if (!await _store.SettleAsync(lease, draw.Id, stop))
            {
                return Recheck;
            }

            _settleAgainAt.Remove(draw.Id);
            Log.Settled(_logger, draw.Stream, draw.DrawKey);
            return TimeSpan.MaxValue;
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            _settleAgainAt[draw.Id] = _time.GetTimestamp() + (long)(SettleBackoff.TotalSeconds * _time.TimestampFrequency);
            if (_failures.TryWrite(out var heldBack))
            {
                Log.SettlementFailed(_logger, ex, draw.Stream, draw.DrawKey, SettleBackoff, heldBack);
            }

            return SettleBackoff;
        }
    }

    /// <summary>
    /// Opens the draw <paramref name="stream"/>'s schedule has open at <paramref name="now"/>, with its sheet and commitment: it takes
    /// tickets from the close of the one before it and closes on the schedule. Refused because the game is closed by its switch, it is
    /// asked again every <see cref="PausedPoll"/>; refused otherwise — a clock a few milliseconds off the database's, a lease just lost,
    /// a draw of that key already ended — at once, then every <see cref="PausedPoll"/> for that draw.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(LoDeLease lease, LoDeMd5Stream stream, DateTimeOffset now, CancellationToken stop)
    {
        var draw = stream.Schedule.OpenAt(_calendar, now);
        if (await _md5.OpenAsync(lease, LoDeMd5Options.PlanOf(stream, draw), _random, _leversOn, stop) is not { } opened)
        {
            if (await IsPausedAsync(stop))
            {
                return PausedPoll;
            }

            var again = _refused.TryGetValue(stream.Key, out var refused) && refused == draw.Key;
            _refused[stream.Key] = draw.Key;
            return again ? PausedPoll : Recheck;
        }

        _refused.Remove(stream.Key);
        if (Interlocked.Exchange(ref _paused, 0) == 1)
        {
            Log.GoesOn(_logger, stream.Key, opened.Draw.DrawKey);
        }

        Log.Opened(_logger, stream.Key, opened.Draw.DrawKey, opened.Draw.Id);
        return TimeSpan.Zero;
    }

    private async Task<bool> IsPausedAsync(CancellationToken stop)
    {
        if (_switches is null)
        {
            return false;
        }

        var state = await _switches.ReadAsync(GameId, stop);
        if (state is { Open: true })
        {
            return false;
        }

        if (Interlocked.Exchange(ref _paused, 1) == 0)
        {
            if (state is null)
            {
                Log.NoSwitch(_logger, GameId);
            }
            else
            {
                Log.Paused(_logger, state.ChangedBy, state.ChangedAt, state.Note ?? "no note", PausedPoll);
            }
        }

        return true;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề MD5: this host ({Host}) drives the draws now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề MD5: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề MD5: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề MD5: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề MD5: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề MD5: nobody took lease epoch {Epoch} within {Wait}; the draws stay as they are, for the host that takes the lease next")]
        public static partial void NoSuccessor(ILogger logger, long epoch, TimeSpan wait);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Lô Đề MD5: stream {Stream} opened draw {DrawKey} (id {DrawId})")]
        public static partial void Opened(ILogger logger, string stream, string drawKey, long drawId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Lô Đề MD5: stream {Stream} closed draw {DrawKey}")]
        public static partial void Closed(ILogger logger, string stream, string drawKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề MD5: draw {DrawKey} of stream {Stream} never opened and its close has come; it is voided, the tickets bought ahead for it refunded")]
        public static partial void Voided(ILogger logger, string stream, string drawKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề MD5: draw {DrawKey} of stream {Stream}, which the game no longer has, closed; no draw follows it")]
        public static partial void ClosedRetired(ILogger logger, string stream, string drawKey);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Lô Đề MD5: stream {Stream} settled draw {DrawKey}")]
        public static partial void Settled(ILogger logger, string stream, string drawKey);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề MD5: paused — the game's switch was closed by {By} at {At:o} ({Note}); no draw is opened until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề MD5: game {GameId} has no row in game.game_switch, so the database opens no draw for it; migration V680 inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề MD5: the game's switch is open again; stream {Stream} goes on with draw {DrawKey}")]
        public static partial void GoesOn(ILogger logger, string stream, string drawKey);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề MD5: stream {Stream} could not settle draw {DrawKey}; it is asked again in {Backoff}, under the same key, and the game goes on; {HeldBack} more since the last line")]
        public static partial void SettlementFailed(ILogger logger, Exception exception, string stream, string drawKey, TimeSpan backoff, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề MD5: stream {Stream}'s step failed; the other streams go on, and it is asked again in a second; {HeldBack} more since the last line")]
        public static partial void StreamFailed(ILogger logger, Exception exception, string stream, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề MD5: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề MD5: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
