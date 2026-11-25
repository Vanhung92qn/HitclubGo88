using Games.Poker;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Poker;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>
/// What happens at Poker AOF's tables by the clock (docs/THIET-KE-POKER-AOF.md §3, §7): a hand closes once nobody is to act, a seat whose
/// time ran out is folded, a closed hand is settled; at phase 8 the auto cash-outs and the asked leavings; once a hand has ended, the
/// sittings due to end end, the short stacks are topped up, and the next hand is dealt. Whoever holds the game's one lease; every step is a
/// transition conditional on the hand and the lease, so a step two hosts both take applies once. A dealt hand always plays to its
/// settlement; one whose settlement is refused waits for a person, its brake held (CLAUDE.md rule 16).
/// </summary>
internal sealed partial class PokerAofDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>How often the tables are looked at.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);

    private static readonly TimeSpan TidyEvery = TimeSpan.FromSeconds(5);

    private readonly PokerTableStore _store;
    private readonly IShuffleSource _random;
    private readonly PokerAofNarrator _narrator;
    private readonly PokerAofBots? _bots;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Guid _holder = Guid.NewGuid();

    // Hands whose phase-8 chores ran here: the store's steps are idempotent, this only spares them a transaction a tick.
    private readonly HashSet<long> _confirmed = [];
    private volatile PokerLease? _lease;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _stopped;
    private long _tidyDue;

    public PokerAofDriver(PokerTableStore store, IShuffleSource random, PokerAofNarrator narrator, PokerAofBots? bots, TimeProvider time, ILogger<PokerAofDriver> logger)
        : this(store, random, narrator, bots, time, logger, Environment.MachineName, LeaseTiming.Production)
    {
    }

    internal PokerAofDriver(PokerTableStore store, IShuffleSource random, PokerAofNarrator narrator, PokerAofBots? bots, TimeProvider time, ILogger logger, string host, LeaseTiming timing)
    {
        _store = store;
        _random = random;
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
        _supervised = BackgroundLoops.SuperviseAsync("Poker AOF's driver", _stop.Token, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>The drain: no more steps here, and the lease on offer for the next host. Every hand goes on from its rows.</summary>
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
                        _lease = await TakeLeaseAsync(stop);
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

    /// <summary>
    /// Takes the lease when it is free and, before any step runs under it, has every open table name its last hand again
    /// (<see cref="PokerTableStore.CatchUpLatestHandsAsync"/>): a host of the code before V502 deals hands without naming them, and during
    /// a deploy it drives on after the migration until it gives the lease up. The lease is the driver's only once that is done; a catch-up
    /// that fails leaves it to the next try, which takes the lease again (it is this host's).
    /// </summary>
    internal async Task<PokerLease?> TakeLeaseAsync(CancellationToken stop)
    {
        if (await _store.TryAcquireLeaseAsync(_host, _holder, _timing.Lifetime, stop) is not { } taken)
        {
            return null;
        }

        var caughtUp = await _store.CatchUpLatestHandsAsync(stop);
        Log.LeaseTaken(_logger, taken.Epoch, caughtUp);
        return taken;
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

    /// <summary>One look at every open table and each table's next step. One table that fails holds no other back.</summary>
    internal async Task StepAsync(PokerLease lease, CancellationToken stop)
    {
        var tidy = _time.GetTimestamp() >= _tidyDue;
        if (tidy)
        {
            _tidyDue = _time.GetTimestamp() + (long)(TidyEvery.TotalSeconds * _time.TimestampFrequency);
            if (await _store.CloseEmptyTablesAsync(stop) > 0)
            {
                _narrator.Wake();
            }
        }

        var (tables, clock) = await _store.LookAsync(stop);
        var moved = false;
        foreach (var table in tables)
        {
            try
            {
                moved |= await StepTableAsync(lease, table, clock, tidy, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Fail(ex);
            }
        }

        if (_bots is not null)
        {
            try
            {
                moved |= await _bots.StepAsync(tables, clock, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                // A bot's step that fails holds no table back: the hands go on by the clock, a bot's turn runs out as a person's would.
                Fail(ex);
            }
        }

        if (moved)
        {
            _narrator.Wake();
        }

        _confirmed.RemoveWhere(hand => !tables.Any(t => t.HandId == hand));
    }

    /// <summary>The table's next step, if one is due; true when something was written.</summary>
    private async Task<bool> StepTableAsync(PokerLease lease, PokerTableLook table, DateTimeOffset clock, bool tidy, CancellationToken stop)
    {
        switch (table.Status)
        {
            case PokerHandStatus.Acting when table.TurnSeat is null:
                return await _store.CloseAsync(lease, table.HandId!.Value, _random, _random, stop);

            case PokerHandStatus.Acting when table.TurnEndsAt <= clock:
                return await _store.TimeOutAsync(lease, table.TableId, stop);

            case PokerHandStatus.Closed:
                return await SettleAsync(lease, table.HandId!.Value, stop);

            case PokerHandStatus.Settled when table.ConfirmAt <= clock && !_confirmed.Contains(table.HandId!.Value):
            {
                // Marked done once every chore ran: one that fails is tried again at the next tick (each is idempotent).
                var moved = await ConfirmAsync(table.TableId, table.HandId!.Value, stop);
                _confirmed.Add(table.HandId!.Value);
                return moved;
            }

            case PokerHandStatus.Settled when table.EndsAt <= clock:
            case null:
                return (tidy || table.Seated >= Deal.MinimumPlayers) && await NextHandAsync(lease, table, stop);
        }

        return false;
    }

    // Phase 8 (THIET-KE §6 M7): each sitting that asked for an auto cash-out above its stack gets it; the leavings asked during the hand.
    private async Task<bool> ConfirmAsync(long tableId, long handId, CancellationToken stop)
    {
        var moved = false;
        foreach (var seat in await _store.ReadSeatsAsync(tableId, stop))
        {
            if (seat.AutoCashOut is not null)
            {
                moved |= await _store.AutoCashOutAsync(seat.Id, handId, stop) > 0;
            }

            if (seat.LeaveAfterHand)
            {
                moved |= (await _store.EndSittingAsync(seat.Id, PokerLeft.LeftTable, stop)).IsDone;
            }
        }

        return moved;
    }

    // Between two hands: the sittings due to end end (asked to leave, sat out too long, nobody watching), the short stacks are topped up
    // — or end, short of money — and the next hand is dealt where two or more can be.
    private async Task<bool> NextHandAsync(PokerLease lease, PokerTableLook table, CancellationToken stop)
    {
        var moved = false;
        foreach (var (seatId, why) in await _store.SittingsDueToEndAsync(table.TableId, stop))
        {
            moved |= (await _store.EndSittingAsync(seatId, why, stop)).IsDone;
        }

        var level = (await _store.ReadTableAsync(table.TableId, stop))?.Level;
        foreach (var seat in await _store.ReadSeatsAsync(table.TableId, stop))
        {
            if (level is null || !seat.BoughtIn || seat.SittingOut || seat.LeaveAfterHand || seat.Stack >= level.MinAmount)
            {
                continue;
            }

            var (toppedUp, isShort) = await _store.TopUpAsync(seat.Id, stop);
            moved |= toppedUp;
            if (isShort)
            {
                moved |= (await _store.EndSittingAsync(seat.Id, PokerLeft.ShortForTopUp, stop)).IsDone;
            }
        }

        return await _store.DealAsync(lease, table.TableId, _random, _random, stop) is not null || moved;
    }

    private async Task<bool> SettleAsync(PokerLease lease, long handId, CancellationToken stop)
    {
        try
        {
            return await _store.SettleAsync(lease, handId, stop);
        }
        catch (PokerStackMismatchException mismatch)
        {
            // The brake: nothing is paid, and the hand waits for a person. Said once a tick at most, through the throttle.
            if (_failures.TryWrite(out var heldBack))
            {
                Log.StackMismatch(_logger, mismatch, mismatch.HandId, heldBack);
            }

            return false;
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Poker AOF's driver holds the lease, epoch {Epoch}; {CaughtUp} tables named their last hand again")]
        public static partial void LeaseTaken(ILogger logger, long epoch, int caughtUp);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A step of Poker AOF's driver could not reach the database: {Reason}; tried again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A step of Poker AOF's driver failed; tried again at the next tick ({HeldBack} held back)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Critical, Message = "Poker AOF hand {HandId}: a dealt stack moved before its settlement — nothing is paid, the hand waits for a person ({HeldBack} held back)")]
        public static partial void StackMismatch(ILogger logger, Exception exception, long handId, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Poker AOF's lease could not be offered at the drain; it runs out by itself")]
        public static partial void OfferFailed(ILogger logger, Exception exception);
    }
}
