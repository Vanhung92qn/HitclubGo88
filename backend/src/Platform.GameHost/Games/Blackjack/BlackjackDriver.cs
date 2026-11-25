using Games.Blackjack;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Blackjack;

/// <summary>
/// What happens at the tables by the clock (docs/THIET-KE-BLACKJACK.md §4, §7): betting closes and the cards go out, checking ends, a turn runs
/// out and the seat stands, the dealer plays and the round is paid, the next round opens. Whoever holds the game's one lease; every step is a
/// transition conditional on the round and the lease, so a step two hosts both take applies once. A round is all in the database: at a drain
/// the lease is offered and the next host goes on where this one stopped, nothing voided and nothing lost. A round that has stood past its
/// clock for <see cref="GivenUpAfter"/> — its steps failing — is refunded, or its brake holds for a person (CLAUDE.md rule 16).
/// </summary>
internal sealed partial class BlackjackDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>How often the rooms are looked at: the bar after which a move that ended a round is paid.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);

    /// <summary>A round past its clock this long is given up.</summary>
    public static readonly TimeSpan GivenUpAfter = TimeSpan.FromMinutes(10);

    /// <summary>What was told this long ago goes: the rounds' own rows are their record.</summary>
    private static readonly TimeSpan ToldKept = TimeSpan.FromHours(1);

    private static readonly TimeSpan TidyEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ForgetEvery = TimeSpan.FromMinutes(10);

    private readonly BlackjackRoundStore _store;
    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<long, long> _overdueSince = [];
    private readonly Guid _holder = Guid.NewGuid();
    private volatile BlackjackLease? _lease;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _stopped;
    private long _tidyDue;
    private long _forgetDue;

    public BlackjackDriver(BlackjackRoundStore store, IRandomSource random, TimeProvider time, ILogger<BlackjackDriver> logger)
        : this(store, random, time, logger, Environment.MachineName, LeaseTiming.Production)
    {
    }

    internal BlackjackDriver(BlackjackRoundStore store, IRandomSource random, TimeProvider time, ILogger logger, string host, LeaseTiming timing)
    {
        _store = store;
        _random = random;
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
        _supervised = BackgroundLoops.SuperviseAsync("Blackjack's driver", _stop.Token, _drive, _keep);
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
                // Then it runs out by itself, in seconds.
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
    /// Takes the lease when it is free and, before any step runs under it, has every room name its newest round again
    /// (<see cref="BlackjackRoundStore.CatchUpNewestRoundsAsync"/>): a host of the code before V500 opens rounds without naming them, and
    /// during a deploy it drives on after the migration until it gives the lease up. The lease is the driver's only once that is done; a
    /// catch-up that fails leaves it to the next try, which takes the lease again (it is this host's).
    /// </summary>
    internal async Task<BlackjackLease?> TakeLeaseAsync(CancellationToken stop)
    {
        if (await _store.TryAcquireLeaseAsync(_host, _holder, _timing.Lifetime, stop) is not { } taken)
        {
            return null;
        }

        var caughtUp = await _store.CatchUpNewestRoundsAsync(stop);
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

    /// <summary>One look at every room and each room's next step. One room that fails holds no other back.</summary>
    internal async Task StepAsync(BlackjackLease lease, CancellationToken stop)
    {
        var look = await _store.LookAtRoomsAsync(stop);
        var tidy = _time.GetTimestamp() >= _tidyDue;
        foreach (var room in look.Rooms)
        {
            try
            {
                await StepRoomAsync(lease, room, tidy, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Fail(ex);
            }
        }

        if (tidy)
        {
            _tidyDue = _time.GetTimestamp() + (long)(TidyEvery.TotalSeconds * _time.TimestampFrequency);
        }

        if (_time.GetTimestamp() >= _forgetDue)
        {
            _forgetDue = _time.GetTimestamp() + (long)(ForgetEvery.TotalSeconds * _time.TimestampFrequency);
            await _store.ForgetToldAsync(ToldKept, stop);
        }
    }

    private async Task StepRoomAsync(BlackjackLease lease, BlackjackRoomLook room, bool tidy, CancellationToken stop)
    {
        if (tidy && room.SeatsTaken > room.SeatsAlive)
        {
            await _store.EndStaleSeatsAsync(room.Room, stop);
        }

        if (room.RoundId is not { } roundId || room.Status is not { } status)
        {
            await OpenIfAnyoneAsync(lease, room, stop);
            return;
        }

        if (await GiveUpIfStuckAsync(lease, room, roundId, stop))
        {
            return;
        }

        switch (status)
        {
            case BlackjackRoundStatus.Betting when room.PhaseDue:
                if (await _store.CloseBettingAsync(lease, roundId, room.Room, stop))
                {
                    await _store.DealAsync(lease, roundId, room.Room, _random, stop);
                }

                break;

            case BlackjackRoundStatus.Dealing:
                await _store.DealAsync(lease, roundId, room.Room, _random, stop);
                break;

            case BlackjackRoundStatus.Checking:
                // Due, or everyone has left the round: the store says which.
                await _store.EndCheckingAsync(lease, roundId, room.Room, stop);
                break;

            case BlackjackRoundStatus.Playing when room.PhaseDue:
                await _store.StandForTurnAsync(lease, roundId, room.Room, stop);
                break;

            case BlackjackRoundStatus.DealerTurn:
                await _store.SettleAsync(lease, roundId, room.Room, _random, stop);
                break;

            case BlackjackRoundStatus.Voiding:
                await _store.VoidAsync(lease, roundId, room.Room, stop);
                break;

            case BlackjackRoundStatus.Settled or BlackjackRoundStatus.Voided when room.NextMayOpen:
                await OpenIfAnyoneAsync(lease, room, stop);
                break;
        }
    }

    private async Task OpenIfAnyoneAsync(BlackjackLease lease, BlackjackRoomLook room, CancellationToken stop)
    {
        if (room.SeatsAlive > 0 || room.Room == BlackjackRoundStore.AlwaysPlaying)
        {
            await _store.OpenAsync(lease, room.Room, stop);
        }
    }

    /// <summary>A round that keeps standing past its clock: only a step that keeps failing leaves it there, and it cannot wait for ever with money in it.</summary>
    private async Task<bool> GiveUpIfStuckAsync(BlackjackLease lease, BlackjackRoomLook room, long roundId, CancellationToken stop)
    {
        var live = room.Status is not (BlackjackRoundStatus.Settled or BlackjackRoundStatus.Voided or BlackjackRoundStatus.Voiding);
        var stuck = live && (room.PhaseDue || room.Status == BlackjackRoundStatus.Dealing || room.Status == BlackjackRoundStatus.DealerTurn);
        if (!stuck)
        {
            _overdueSince.Remove(roundId);
            return false;
        }

        if (!_overdueSince.TryGetValue(roundId, out var since))
        {
            _overdueSince[roundId] = _time.GetTimestamp();
            return false;
        }

        if (_time.GetElapsedTime(since) < GivenUpAfter)
        {
            return false;
        }

        Log.GivenUp(_logger, roundId, room.Room);
        _overdueSince.Remove(roundId);
        return await _store.FreezeForVoidAsync(lease, roundId, stop);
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Blackjack's driver holds the lease, epoch {Epoch}; {CaughtUp} rooms named their newest round again")]
        public static partial void LeaseTaken(ILogger logger, long epoch, int caughtUp);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A step of Blackjack's driver could not reach the database: {Reason}; tried again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A step of Blackjack's driver failed; tried again at the next tick ({HeldBack} held back)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Blackjack round {RoundId} of room {Room} stood past its clock too long: frozen, to refund what stands in it")]
        public static partial void GivenUp(ILogger logger, long roundId, short room);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Blackjack's lease could not be offered at the drain; it runs out by itself")]
        public static partial void OfferFailed(ILogger logger, Exception exception);
    }
}
