using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.CoUp;

/// <summary>
/// What happens at Cờ Úp's tables by the clock (docs/THIET-KE-CO-UP.md §8.4): a round opens once both confirmed (or both play again), the
/// preparing phase ends, a player whose clock ran out loses, an ended round is paid, an unanswered offer lapses, the result gives way to
/// the next round or to waiting, a lone or absent player is sent away. Whoever holds the game's one lease; every step is a transition
/// conditional on the table, the round and the lease, so a step two hosts both take applies once. Everything is in the database: at a
/// drain the lease is offered and the next host goes on. A round whose escrow is wrong is not paid and waits for a person (the brake).
/// </summary>
internal sealed partial class CoUpDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);

    private readonly CoUpStore _store;
    private readonly CoUpNarrator _narrator;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Guid _holder = Guid.NewGuid();
    private volatile CoUpLease? _lease;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _stopped;

    public CoUpDriver(CoUpStore store, CoUpNarrator narrator, TimeProvider time, ILogger<CoUpDriver> logger)
        : this(store, narrator, time, logger, Environment.MachineName, LeaseTiming.Production)
    {
    }

    internal CoUpDriver(CoUpStore store, CoUpNarrator narrator, TimeProvider time, ILogger logger, string host, LeaseTiming timing)
    {
        _store = store;
        _narrator = narrator;
        _time = time;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The lease while this host holds it: the bots are directed only where the tables are driven (CoUpBotDirector).</summary>
    internal CoUpLease? Lease => _lease;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _drive = DriveAsync(_stop.Token);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Co Up's driver", _stop.Token, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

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
                    if (_lease is { } lease)
                    {
                        await StepAsync(lease, stop);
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

    /// <summary>One look at every open table and each one's due step. One table that fails holds no other back.</summary>
    internal async Task StepAsync(CoUpLease lease, CancellationToken stop)
    {
        // The admin's void orders first (D4): a round voided is one the steps below no longer move. One that fails holds no table back.
        var moved = false;
        try
        {
            moved = await _store.RunVoidOrdersAsync(stop) > 0;
        }
        catch (CoUpEscrowMismatchException mismatch)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.EscrowMismatch(_logger, mismatch, mismatch.RoundId, heldBack);
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Fail(ex);
        }

        var (clock, tables) = await _store.LookAsync(stop);
        foreach (var table in tables)
        {
            if (table.Due(clock) is not { } due || due > clock)
            {
                continue;
            }

            try
            {
                moved |= await StepTableAsync(lease, table, clock, stop);
            }
            catch (CoUpEscrowMismatchException mismatch)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.EscrowMismatch(_logger, mismatch, mismatch.RoundId, heldBack);
                }
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Fail(ex);
            }
        }

        if (moved)
        {
            _narrator.Wake();
        }
    }

    private async Task<bool> StepTableAsync(CoUpLease lease, CoUpTableLook table, DateTimeOffset clock, CancellationToken stop)
    {
        switch (table.Phase)
        {
            case CoUpPhase.Playing when table.RoundStatus == CoUpRoundStatus.Ended && table.RoundId is { } ended:
                return await _store.SettleAsync(lease, ended, stop);

            case CoUpPhase.Playing:
                var moved = false;
                if (table.Deadline is { } deadline && deadline <= clock)
                {
                    moved |= await _store.TimeOutAsync(lease, table.TableId, stop);
                }

                if (table.OfferAt is { } offered && offered + CoUpTiming.OfferKept <= clock)
                {
                    moved |= await _store.ExpireOfferAsync(lease, table.TableId, stop);
                }

                return moved;

            case CoUpPhase.Confirming when table.AllConfirmed && table.Seats == 2:
            case CoUpPhase.Finished when table.AllRematch && table.Seats == 2 && table.PhaseUntil is { } until && until <= clock:
                return await _store.StartRoundAsync(lease, table.TableId, stop) != CoUpStart.NotDue;

            default:
                return await _store.AdvanceAsync(lease, table.TableId, stop);
        }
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Co Up's driver holds the lease, epoch {Epoch}")]
        public static partial void LeaseTaken(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A step of Co Up's driver could not reach the database: {Reason}; tried again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A step of Co Up's driver failed; tried again at the next tick ({HeldBack} held back)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Critical, Message = "Co Up round {RoundId}: its escrow does not hold twenty stakes — nothing is paid, the round waits for a person ({HeldBack} held back)")]
        public static partial void EscrowMismatch(ILogger logger, Exception exception, long roundId, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Co Up's lease could not be offered at the drain; it runs out by itself")]
        public static partial void OfferFailed(ILogger logger, Exception exception);
    }
}
