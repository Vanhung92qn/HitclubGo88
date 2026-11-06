using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Chan;

/// <summary>
/// What happens at Chắn's tables by the clock (docs/THIET-KE-CHAN.md §2, §8, §10): a clock run out is played by the machine, an ended round
/// is paid, a waiting table ends the seats that waited too long (not ready, an owner not starting, alone, only watching) and releases the
/// seats nobody watches any more, and the bots play (<see cref="ChanBots"/>). Whoever holds the game's one lease; every step is a transition conditional on the round, so a step
/// two hosts both take applies once. A round is all in the database: at a drain the lease is offered and the next host goes on where this
/// one stopped. A settlement whose escrow does not hold the holds waits for a person, its brake held (CLAUDE.md rule 16).
/// </summary>
internal sealed partial class ChanDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>How often the rounds are looked at.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);

    /// <summary>How often the waiting tables are looked at.</summary>
    public static readonly TimeSpan TidyEvery = TimeSpan.FromSeconds(1);

    /// <summary>A seat no socket touched for this long is released once its table waits (sockets touch every 10 s).</summary>
    public static readonly TimeSpan SeatKept = TimeSpan.FromSeconds(30);

    private readonly ChanRoundStore _store;
    private readonly ChanNarrator _narrator;
    private readonly ChanBots _bots;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Guid _holder = Guid.NewGuid();
    private volatile ChanLease? _lease;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _stopped;
    private long _tidyDue;

    public ChanDriver(ChanRoundStore store, ChanNarrator narrator, ChanBots bots, TimeProvider time, ILogger<ChanDriver> logger)
        : this(store, narrator, bots, time, logger, Environment.MachineName, LeaseTiming.Production)
    {
    }

    internal ChanDriver(ChanRoundStore store, ChanNarrator narrator, ChanBots bots, TimeProvider time, ILogger logger, string host, LeaseTiming timing)
    {
        _store = store;
        _narrator = narrator;
        _bots = bots;
        _time = time;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _drive = DriveAsync(_stop.Token);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Chan's driver", _stop.Token, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>The drain: no more steps here, and the lease on offer for the next host. Every round goes on from its rows.</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await StopDrivingAsync(cancellationToken);
        if (_lease is { } lease)
        {
            try
            {
                await _store.OfferLeaseAsync(lease, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.OfferFailed(_logger, ex);
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await StopDrivingAsync(cancellationToken);
        await base.StopAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await StopDrivingAsync(CancellationToken.None);
        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task StopDrivingAsync(CancellationToken left)
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            await _stop.CancelAsync();
        }

        if (_drive is { } drive && _keep is { } keep)
        {
            await Task.WhenAll(drive, keep).WaitAsync(left).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task KeepAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (_lease is { } lease)
                    {
                        if (!await _store.RenewLeaseAsync(lease, _timing.Lifetime, stop))
                        {
                            _lease = null;
                        }
                    }
                    else
                    {
                        _lease = await _store.TryAcquireLeaseAsync(_host, _holder, _timing.Lifetime, stop);
                        if (_lease is { } taken)
                        {
                            Log.LeaseTaken(_logger, taken.Epoch);
                        }
                    }
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    Fail(ex);
                }

                await Task.Delay(_lease is null ? _timing.Acquire : _timing.Renew, _time, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    private async Task DriveAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (_lease is not null)
                    {
                        await StepAsync(stop);
                    }
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    Fail(ex);
                }

                await Task.Delay(Tick, _time, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    /// <summary>One look at the rounds due, and now and then at the waiting tables. One that fails holds no other back.</summary>
    internal async Task StepAsync(CancellationToken stop)
    {
        var moved = false;
        foreach (var round in await _store.ReadDueAsync(stop))
        {
            try
            {
                moved |= await StepRoundAsync(round, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Fail(ex);
            }
        }

        if (_time.GetTimestamp() >= _tidyDue)
        {
            _tidyDue = _time.GetTimestamp() + (long)(TidyEvery.TotalSeconds * _time.TimestampFrequency);
            foreach (var table in await _store.ReadOpenTablesAsync(stop))
            {
                if (table.Playing || table.Seated == 0)
                {
                    continue;
                }

                try
                {
                    moved |= await TidyAsync(table.Id, stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    Fail(ex);
                }
            }
        }

        // The bots: seated, ready, starting, playing — what a person does, through the same store.
        moved |= await _bots.StepAsync(stop);

        if (moved)
        {
            _narrator.Wake();
        }
    }

    /// <summary>A round's clock run out is played; an ended round is paid. True when something was written.</summary>
    private async Task<bool> StepRoundAsync(long roundId, CancellationToken stop)
    {
        var (moved, _) = await _store.TickAsync(roundId, stop);
        try
        {
            return await _store.SettleAsync(roundId, stop) || moved;
        }
        catch (ChanEscrowMismatchException mismatch)
        {
            // The brake: nothing is paid, and the round waits for a person. Said once a tick at most, through the throttle.
            if (_failures.TryWrite(out var heldBack))
            {
                Log.EscrowMismatch(_logger, mismatch, mismatch.RoundId, heldBack);
            }

            return moved;
        }
    }

    /// <summary>A waiting table's seats: one whose waiting ran out is ended with its code; one nobody watches is released.</summary>
    private async Task<bool> TidyAsync(long tableId, CancellationToken stop)
    {
        if (await _store.ReadTableAsync(tableId, stop) is not { } read)
        {
            return false;
        }

        var nowMs = read.Clock.ToUnixTimeMilliseconds();
        if (ChanTimeline.Shown(read, nowMs) is not null)
        {
            return false;
        }

        var moved = false;
        foreach (var seat in read.Seats)
        {
            if (read.Clock - seat.LastSeenAt > SeatKept)
            {
                moved |= await _store.EndSeatAsync(tableId, seat.PlayerId, null, stop);
                continue;
            }

            if (ChanTimeline.KickOf(read, seat, nowMs) is { } kick && kick.EndsMs <= nowMs)
            {
                moved |= await _store.EndSeatAsync(tableId, seat.PlayerId, kick.Reason, stop);

                // One seat at a time: the others' waiting changes with it (a new owner, a table alone).
                break;
            }
        }

        return moved;
    }

    private void Fail(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.Unavailable(_logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.StepFailed(_logger, exception, heldBack);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Chan's driver holds the lease, epoch {Epoch}")]
        public static partial void LeaseTaken(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A step of Chan's driver could not reach the database: {Reason}; tried again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A step of Chan's driver failed; tried again at the next tick ({HeldBack} held back)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Critical, Message = "Chan round {RoundId}: its escrow does not hold its holds — nothing is paid, the round waits for a person ({HeldBack} held back)")]
        public static partial void EscrowMismatch(ILogger logger, Exception exception, long roundId, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Chan's lease could not be offered at the drain; it runs out by itself")]
        public static partial void OfferFailed(ILogger logger, Exception exception);
    }
}
