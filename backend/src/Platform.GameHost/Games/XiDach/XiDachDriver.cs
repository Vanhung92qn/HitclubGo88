using Games.XiDach;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// What happens at Xì Dách's tables by the clock (docs/THIET-KE-XI-HOANG-GIA.md §3, §7): a round opens where someone sits (or at the
/// table that always plays), betting closes and the cards go out, "chống non" draws, a solo hand's turn runs out, the dealer's plan is
/// laid, the round is paid. Whoever holds the game's one lease; every step is a transition conditional on the round and the lease, so a
/// step two hosts both take applies once. A round is all in the database: at a drain the lease is offered and the next host goes on
/// where this one stopped. A dealt round is never voided (its results have begun to show): one whose settlement keeps failing waits for
/// a person, its brake held (CLAUDE.md rule 16).
/// </summary>
internal sealed partial class XiDachDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    /// <summary>How often the tables are looked at.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);

    private static readonly TimeSpan TidyEvery = TimeSpan.FromSeconds(5);

    private readonly XiDachRoundStore _store;
    private readonly IRandomSource _random;
    private readonly IXiDachNarrator _narrator;
    private readonly XiDachGuests? _guests;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Guid _holder = Guid.NewGuid();

    // Rounds whose "chống non" ran here: the store's step is idempotent, this only spares it a transaction a tick.
    private readonly HashSet<long> _autoDrawn = [];

    // The guests' next decisions, by round and guest (docs/THIET-KE-XI-HOANG-GIA.md §19.3, Q28): laid when this host first sees a public round
    // drawing, from its rows. A guest whose turn this host never saw — a lease taken over — decides from then on, or at "chống non".
    private readonly Dictionary<long, Dictionary<long, DateTimeOffset>> _guestTurns = [];
    private volatile XiDachLease? _lease;
    private Task? _drive;
    private Task? _keep;
    private Task? _supervised;
    private int _stopped;
    private long _tidyDue;

    public XiDachDriver(XiDachRoundStore store, IRandomSource random, IXiDachNarrator narrator, XiDachGuests guests, TimeProvider time, ILogger<XiDachDriver> logger)
        : this(store, random, narrator, time, logger, Environment.MachineName, LeaseTiming.Production, guests)
    {
        if (guests.Nameless)
        {
            Log.GuestsNameless(logger, store.GameId);
        }
    }

    internal XiDachDriver(
        XiDachRoundStore store, IRandomSource random, IXiDachNarrator narrator, TimeProvider time, ILogger logger, string host, LeaseTiming timing, XiDachGuests? guests = null)
    {
        _store = store;
        _random = random;
        _narrator = narrator;
        _guests = guests;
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
        _supervised = BackgroundLoops.SuperviseAsync("Xi Dach's driver", _stop.Token, _drive, _keep);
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
    /// Takes the lease when it is free and, before any step runs under it, has every table name its newest round again
    /// (<see cref="XiDachRoundStore.CatchUpNewestRoundsAsync"/>): a host of the code before V501 opens rounds without naming them, and
    /// during a deploy it drives on after the migration until it gives the lease up. The lease is the driver's only once that is done; a
    /// catch-up that fails leaves it to the next try, which takes the lease again (it is this host's).
    /// </summary>
    internal async Task<XiDachLease?> TakeLeaseAsync(CancellationToken stop)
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

    /// <summary>One look at every table and each table's next step. One table that fails holds no other back.</summary>
    internal async Task StepAsync(XiDachLease lease, CancellationToken stop)
    {
        if (_time.GetTimestamp() >= _tidyDue)
        {
            _tidyDue = _time.GetTimestamp() + (long)(TidyEvery.TotalSeconds * _time.TimestampFrequency);
            if (await _store.EndStaleSeatsAsync(stop) > 0)
            {
                _narrator.Wake();
            }

            // A table no player sits at opens no round: its guests leave here (§19.3, Q24) — whether guests are on or not.
            if (await _store.EndIdleGuestsAsync(stop) > 0)
            {
                _narrator.Wake();
            }

            if (_guests is { } guests)
            {
                await guests.RefreshAsync(_time.GetUtcNow(), stop);
            }
        }

        var look = await _store.LookAtTablesAsync(stop);
        var moved = false;
        foreach (var table in look.Tables)
        {
            try
            {
                moved |= await StepTableAsync(lease, table, look.Clock, stop);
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

        _autoDrawn.RemoveWhere(round => !look.Tables.Any(table => table.RoundId == round && table.Status == XiDachRoundStatus.Drawing));
        foreach (var round in _guestTurns.Keys.Where(round => !look.Tables.Any(table => table.RoundId == round && table.Status == XiDachRoundStatus.Drawing)).ToList())
        {
            _guestTurns.Remove(round);
        }
    }

    /// <summary>The table's next step, if one is due; true when something was written.</summary>
    private async Task<bool> StepTableAsync(XiDachLease lease, XiDachTableLook table, DateTimeOffset clock, CancellationToken stop)
    {
        if (table.RoundId is not { } roundId || table.Status is not { } status)
        {
            return await OpenAsync(lease, table, stop);
        }

        switch (status)
        {
            case XiDachRoundStatus.Betting when table.ClosesAt <= clock:
                var dealt = await _store.DealAsync(lease, roundId, _random, stop);
                if (dealt == XiDachDealOutcome.SwitchClosed)
                {
                    // The game was closed while the round took bets: its stakes go back, the round never dealt.
                    return await _store.VoidAsync(lease, roundId, stop);
                }

                return dealt != XiDachDealOutcome.NotDue;

            case XiDachRoundStatus.Drawing when table.HostAt <= clock:
                return await _store.PlanAsync(lease, roundId, _random, stop);

            case XiDachRoundStatus.Drawing when table.Kind == XiDachTableKind.Solo && table.TurnEndsAt <= clock:
                return await _store.EndSoloTurnAsync(lease, roundId, _random, stop);

            case XiDachRoundStatus.Drawing when table.Kind == XiDachTableKind.Public && table.AutoDrawAt <= clock && !_autoDrawn.Contains(roundId):
                var drew = await _store.AutoDrawAsync(lease, roundId, _random, stop);
                _autoDrawn.Add(roundId);
                return drew > 0;

            case XiDachRoundStatus.Drawing when table.Kind == XiDachTableKind.Public && table.AutoDrawAt > clock:
                return await GuestTurnsAsync(lease, roundId, clock, stop);

            case XiDachRoundStatus.Dealer when table.FinishAt <= clock:
                return await SettleAsync(lease, roundId, stop);

            case XiDachRoundStatus.Settled or XiDachRoundStatus.Empty or XiDachRoundStatus.Voided when table.EndsAt is not { } ends || ends <= clock:
                return await OpenAsync(lease, table, stop);
        }

        return false;
    }

    /// <summary>
    /// A round opens where someone sits, or at the table that always plays; at a public table the guests' plan is asked by the store once the
    /// round is in, under the table's lock (<see cref="XiDachGuests.Plan"/>) — off, the guests leave.
    /// </summary>
    private async Task<bool> OpenAsync(XiDachLease lease, XiDachTableLook table, CancellationToken stop)
    {
        if (table.SeatsAlive == 0 && !table.AlwaysOn)
        {
            return false;
        }

        Func<XiDachGuestSight, XiDachGuestPlan?>? planner = table.Kind == XiDachTableKind.Public && _guests is { } guests ? guests.Plan : null;
        return await _store.OpenAsync(lease, table.TableId, planner, stop) is not null;
    }

    /// <summary>
    /// The guests of a public round drawing decide when their time comes (§19.3, Q28): each open guest hand once 2–7 s have passed since the draw
    /// began or since its last card, by the store's step under the lease (<see cref="XiDachRoundStore.GuestMoveAsync"/>). True when one moved.
    /// </summary>
    private async Task<bool> GuestTurnsAsync(XiDachLease lease, long roundId, DateTimeOffset clock, CancellationToken stop)
    {
        if (!_guestTurns.TryGetValue(roundId, out var turns))
        {
            turns = [];
            var (round, _) = await _store.ReadRoundAsync(roundId, stop);
            if (round is { Status: XiDachRoundStatus.Drawing, DrawAt: { } drawAt })
            {
                var start = drawAt > clock ? drawAt : clock;
                // A hand fixed at the deal (a natural on either side) has no turn (R6, Q5).
                foreach (var hand in round.Hands.Where(hand => round.IsGuest(hand.Key) && !hand.IsDone && hand.DealerCount is null))
                {
                    turns[hand.Key.PlayerId] = start + GuestBrain.Pause(_random);
                }
            }

            _guestTurns[roundId] = turns;
        }

        var moved = false;
        foreach (var (guest, due) in turns.ToList())
        {
            if (due > clock)
            {
                continue;
            }

            var act = await _store.GuestMoveAsync(lease, roundId, guest, _random, stop);
            if (act == XiDachGuestAct.Drew)
            {
                turns[guest] = clock + GuestBrain.Pause(_random);
            }
            else
            {
                turns.Remove(guest);
            }

            moved |= act != XiDachGuestAct.None;
        }

        return moved;
    }

    private async Task<bool> SettleAsync(XiDachLease lease, long roundId, CancellationToken stop)
    {
        try
        {
            return await _store.SettleAsync(lease, roundId, stop);
        }
        catch (XiDachEscrowMismatchException mismatch)
        {
            // The brake: nothing is paid, and the round waits for a person. Said once a tick at most, through the throttle.
            if (_failures.TryWrite(out var heldBack))
            {
                Log.EscrowMismatch(_logger, mismatch, mismatch.RoundId, heldBack);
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Xi Dach's driver holds the lease, epoch {Epoch}; {CaughtUp} tables named their newest round again")]
        public static partial void LeaseTaken(ILogger logger, long epoch, int caughtUp);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A step of Xi Dach's driver could not reach the database: {Reason}; tried again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A step of Xi Dach's driver failed; tried again at the next tick ({HeldBack} held back)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Critical, Message = "Xi Dach round {RoundId}: its escrow does not hold its stakes — nothing is paid, the round waits for a person ({HeldBack} held back)")]
        public static partial void EscrowMismatch(ILogger logger, Exception exception, long roundId, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xi Dach's lease could not be offered at the drain; it runs out by itself")]
        public static partial void OfferFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xi Dach game {GameId}'s guests are on but Crowd:Uses has no line for it: no guest will ever sit at its tables")]
        public static partial void GuestsNameless(ILogger logger, short gameId);
    }
}
