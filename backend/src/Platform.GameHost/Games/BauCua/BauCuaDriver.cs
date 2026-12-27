using Games.BauCua;
using Games.BauCua.FourReels;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// Drives a Bau Cua version's rounds from the host that holds its game's lease (docs/THIET-KE-BAU-CUA.md §4.6) — one driver
/// a version (BauCuaHosting), its logs saying its gid. Every host runs one; one holds the lease and drives, the others keep
/// asking for it. A turn reads the newest round and takes the ONE step that is
/// due — open, close, settle, freeze or void — each a transition the database applies only from the status it expects and
/// only for the lease's epoch.
/// </summary>
/// <remarks>
/// The lease, its keeper, the self-fence, the hand-over and the drain are Tài Xỉu's driver's, unchanged in what they do
/// (<see cref="RoundDriver"/>: every reason is written there, from five rounds of review). What differs is the round:
/// <list type="bullet">
/// <item><b>Open</b>: the three animals are drawn HERE (<see cref="Dice.Roll"/>, the cryptographic source) and inserted with
///   the round; an assert-only trigger forbids changing them. A refused opening draws anew at the next attempt: nothing
///   drawn is ever kept or chosen between. No bonus, no MD5 (unlike Sicbo).</item>
/// <item><b>Close</b>: at the round's close time, nothing computed: the result is in the row.</item>
/// <item><b>Settle</b>: at the round's settlement time (after the result phase), held to the database's clock by the
///   statement; the money reaches the wallets after the client has shown the result.</item>
/// <item><b>Next</b>: once the round has ended (phase 4 over), on the database's clock.</item>
/// </list>
/// Recovery is the owner's E7, as for Tài Xỉu: a round whose close no driver was present for is refunded whole; one whose
/// driver held the lease at its close is closed, however late; a closed round is always settled.
/// </remarks>
internal sealed partial class BauCuaDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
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

    private readonly IBauCuaRoundStore _store;
    private readonly IGameSwitches? _switches;
    private readonly BauCuaOptions _options;
    private readonly IRandomSource _random;
    private readonly BauCuaJackpot? _jackpot;
    private readonly TimeProvider _time;
    private readonly BauCuaMetrics _metrics;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private readonly Lock _drainGate = new();
    private Task? _draining;
    private BauCuaLease? _lease;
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

    public BauCuaDriver(
        IBauCuaRoundStore store, IGameSwitches switches, BauCuaOptions options, IRandomSource random, TimeProvider time, BauCuaMetrics metrics, BauCuaJackpot jackpot, ILogger<BauCuaDriver> logger)
        : this(
            store,
            options,
            random,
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
    /// <param name="jackpot">The version's jackpot, whose asks its closes decide (docs/THIET-KE-HU.md model A); null in tests: none.</param>
    internal BauCuaDriver(
        IBauCuaRoundStore store,
        BauCuaOptions options,
        IRandomSource random,
        TimeProvider time,
        BauCuaMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null,
        BauCuaJackpot? jackpot = null)
    {
        _store = store;
        _switches = switches;
        _options = options;
        _random = random;
        _jackpot = jackpot;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public BauCuaLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Two loops — the steps, and the lease's keeper on its own clock — started and supervised here (as <see cref="RoundDriver.StartAsync"/>).</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("BauCua's round driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its round over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Stop stepping, then hand the round over — or, with nobody to take it, end it (as <see cref="RoundDriver.DrainAsync"/>).
    /// Once: a second call — a stop asked twice — waits for the first, never a second hand-over racing the first's end of
    /// the round, nor one reading a database the host has since let go.
    /// </summary>
    public Task DrainAsync(CancellationToken cancellationToken)
    {
        lock (_drainGate)
        {
            return _draining ??= DrainOnceAsync(cancellationToken);
        }
    }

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
    private async Task SayHowTheRoundWasLeftAsync(BauCuaLease lease, Draining drain, CancellationToken cancellationToken)
    {
        BauCuaStanding standing;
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
                Log.DrainedUnread(_logger, _options.GameId, lease.Epoch, reason, drain.LastRead);
            }
            else
            {
                Log.DrainedElsewhereUnread(_logger, _options.GameId, lease.Epoch, reason, drain.LastRead);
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
            Log.DrainedNoRound(_logger, _options.GameId, lease.Epoch);
        }
        else if (!mine && standing.OnlyARefundIsLeft)
        {
            var why = round.Status == BauCuaRoundStatus.Voiding ? "it is frozen" : "it was still open past its close time when the lease was taken";
            Log.DrainedToARefund(_logger, _options.GameId, lease.Epoch, round.Gn, round.Status, why);
        }
        else if (!mine)
        {
            Log.DrainedElsewhere(_logger, _options.GameId, lease.Epoch, round.Gn, round.Status);
        }
        else if (round.Status is BauCuaRoundStatus.Settled or BauCuaRoundStatus.Voided)
        {
            Log.DrainedEnded(_logger, _options.GameId, round.Gn, round.Status);
        }
        else
        {
            Log.DrainedLive(_logger, _options.GameId, round.Gn, round.Status, lease.Epoch);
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
    private async Task HandOverOrEndAsync(BauCuaLease lease, Draining drain, CancellationToken cancellationToken)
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
                    Log.Unavailable(_logger, _options.GameId, DatabaseWork.Describe(ex), heldBack);
                }

                drain.Unanswered();
                wait = AfterFailure;
            }

            await Task.Delay(wait, _time, cancellationToken);
        }
    }

    /// <summary>The one step of a drain's turn (as Tài Xỉu's DrainStepAsync): close a round in its last seconds, offer, wait, end.</summary>
    private async Task<TimeSpan?> DrainStepAsync(BauCuaLease lease, BauCuaRoundRecord? round, Draining drain, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (round is { Status: BauCuaRoundStatus.Open } && round.Times.Closes - now < HandOverGuard && drain.GaveUpClosing != round.Id)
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

            Log.NotClosed(_logger, _options.GameId, round.Gn, HandOverGuard);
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
            if (round is { Status: BauCuaRoundStatus.Open } overdue && now >= overdue.Times.Closes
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
            Log.NoSuccessor(_logger, _options.GameId, lease.Epoch);
        }

        return await EndRoundAsync(lease, round, cancellationToken);
    }

    /// <summary>The database says <paramref name="lease"/> is another holder's: dropped once, and said as what happened.</summary>
    private void GiveUp(BauCuaLease lease)
    {
        if (Interlocked.CompareExchange(ref _lease, null, lease) != lease)
        {
            return;
        }

        if (Interlocked.Read(ref _offeredEpoch) == lease.Epoch)
        {
            Log.HandedOver(_logger, _options.GameId, lease.Epoch);
            _metrics.Lease("handed-over");
        }
        else if (Interlocked.Read(ref _offerSentEpoch) == lease.Epoch)
        {
            Log.TakenPerhapsOnOffer(_logger, _options.GameId, lease.Epoch);
            _metrics.Lease("taken");
        }
        else
        {
            Log.Lost(_logger, _options.GameId, lease.Epoch);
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
                        Log.Unavailable(_logger, _options.GameId, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.Failed(_logger, _options.GameId, ex, heldBack);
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
            Log.Acquired(_logger, _options.GameId, acquired.Epoch, _host);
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
                        Log.Resumed(_logger, _options.GameId, lease.Epoch);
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
                    Log.Unavailable(_logger, _options.GameId, DatabaseWork.Describe(ex), heldBack);
                }
            }

            if (SelfFenced && Interlocked.Exchange(ref _fenced, 1) == 0)
            {
                Log.Lapsed(_logger, _options.GameId, lease.Epoch, _timing.SelfFence);
                _metrics.Lease("lapsed");
            }
        }
    }

    private Task<bool> RenewWithinBudgetAsync(BauCuaLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>A round due to close: refunded when no driver was there at its close time, closed otherwise (freeze asked first, as Tài Xỉu's).</summary>
    private async Task<bool> CloseOrRefundMissedAsync(BauCuaLease lease, BauCuaRoundRecord round, CancellationToken cancellationToken)
    {
        if (await _store.FreezeMissedCloseAsync(lease, round.Id, cancellationToken))
        {
            Log.MissedClose(_logger, _options.GameId, round.Gn);
            _metrics.Transition("freeze");
            return true;
        }

        if (await CloseAsync(lease, round, cancellationToken))
        {
            Log.Closed(_logger, _options.GameId, round.Gn);
            _metrics.Transition("close");
            return true;
        }

        return false;
    }

    /// <summary>
    /// The close, deciding the version's jackpot ask in its transaction when the jackpot runs (docs/THIET-KE-HU.md "Bầu Cua
    /// theo Mô hình A"): what the virtual table showed staked on each gate goes with it. The table cannot say yet — this host has not
    /// told the round —, or a failing jackpot part: never stops the close. The plain close follows, and the next close's sweep cancels
    /// the ask.
    /// </summary>
    private async Task<bool> CloseAsync(BauCuaLease lease, BauCuaRoundRecord round, CancellationToken cancellationToken)
    {
        if (_jackpot is not { On: true } jackpot)
        {
            return await _store.CloseAsync(lease, round.Id, cancellationToken);
        }

        if (jackpot.ShownToTheClose(round.Id) is not { } shown)
        {
            Log.JackpotUnknown(_logger, _options.GameId, round.Gn);
            return await _store.CloseAsync(lease, round.Id, cancellationToken);
        }

        BauCuaClose closed;
        try
        {
            closed = await _store.CloseAsync(lease, round.Id, shown, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            Log.JackpotFailed(_logger, failure, _options.GameId, round.Gn);
            return await _store.CloseAsync(lease, round.Id, cancellationToken);
        }

        if (closed.Jackpot is { } decided)
        {
            Log.JackpotDecided(_logger, _options.GameId, round.Gn, decided.Id, decided.Status, decided.Amount ?? 0, decided.Reason ?? string.Empty);
        }

        return closed.Closed;
    }

    /// <summary>The one step due now, if any; returns how long until the next one.</summary>
    private async Task<TimeSpan> StepAsync(BauCuaLease lease, CancellationToken stop)
    {
        var round = await _store.ReadLatestRoundAsync(stop);
        var now = _time.GetUtcNow();
        switch (round)
        {
            case null:
            case { Status: BauCuaRoundStatus.Voided }:
                return await OpenAsync(lease, stop);

            case { Status: BauCuaRoundStatus.Settled }:
                // This host's clock only says when to ask: the database opens no round before the last one has ended.
                return now < round.Times.Ends ? round.Times.Ends - now : await OpenAsync(lease, stop);

            case { Status: BauCuaRoundStatus.Open }:
                if (now < round.Times.Closes)
                {
                    return round.Times.Closes - now;
                }

                return await CloseOrRefundMissedAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            case { Status: BauCuaRoundStatus.Closed }:
                if (now < round.Times.Settles)
                {
                    return round.Times.Settles - now;
                }

                // Held to the database's clock by the statement: a host whose clock runs ahead is told "not yet".
                if (await _store.SettleAsync(lease, round.Id, stop))
                {
                    Log.Settled(_logger, _options.GameId, round.Gn);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: BauCuaRoundStatus.Voiding }:
                if (await _store.VoidAsync(lease, round.Id, stop))
                {
                    Log.Voided(_logger, _options.GameId, round.Gn);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"BauCua round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>
    /// Draws the next round and asks the database for it. Refused — not yet due, the lease just lost — the turn comes back
    /// at once, and draws anew; refused because the game is closed by its switch, it comes back every <see cref="PausedPoll"/>.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(BauCuaLease lease, CancellationToken stop)
    {
        if (_options.Bonus is { Plays: false })
        {
            // A Bonus version without an approved table opens nothing (its store refuses too, rule 16): it waits as a closed switch.
            if (Interlocked.Exchange(ref _paused, 1) == 0)
            {
                Log.NoBonusTable(_logger, _options.GameId, PausedPoll);
            }

            return PausedPoll;
        }

        var dice = Dice.Roll(_random);
        // The slot reels, from the same source, kept with the dice: Lộc Thú's two animals (V032); FourReels' four cells, drawn
        // again while all alike — only a pop shows four alike (V640).
        BauCuaReels? reels = _options.Reels switch
        {
            ReelLayout.Two => new BauCuaReels((Animal)_random.NextBelow(Gates.Count), (Animal)_random.NextBelow(Gates.Count)),
            ReelLayout.Four => BauCuaReels.Of(BauCuaFourReels.Draw(_random)),
            _ => null,
        };
        // The six-digit lucky number of the round, from the same source: Bầu Cua Mini shows one for every round (V910).
        int? ticket = _options.DrawsLuckyNumber ? BauCuaJackpotTicket.Draw(_random) : null;
        if (await _store.OpenAsync(lease, _options.Schedule, _options.MinimumStake, dice, reels, ticket, stop) is not { } opened)
        {
            return await IsPausedAsync(stop) ? PausedPoll : Recheck;
        }

        if (Interlocked.Exchange(ref _paused, 0) == 1)
        {
            Log.GoesOn(_logger, _options.GameId, opened.Gn);
        }

        Log.Opened(_logger, _options.GameId, opened.Gn, opened.Id);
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
                Log.Paused(_logger, _options.GameId, state.ChangedBy, state.ChangedAt, state.Note ?? "no note", PausedPoll);
            }
        }

        return true;
    }

    /// <summary>
    /// The game stops with nobody to take it: one step towards no round left live (as Tài Xỉu's EndRoundAsync) — an open round
    /// is refunded unless the database holds it due to close (then closed here), a frozen one refunded, a closed one settled
    /// WHEN IT IS DUE: never before the client has shown the result.
    /// </summary>
    private async Task<TimeSpan?> EndRoundAsync(BauCuaLease lease, BauCuaRoundRecord? round, CancellationToken cancellationToken)
    {
        switch (round)
        {
            case null:
            case { Status: BauCuaRoundStatus.Settled or BauCuaRoundStatus.Voided }:
                return null;

            case { Status: BauCuaRoundStatus.Open } open:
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

            case { Status: BauCuaRoundStatus.Voiding } frozen:
                if (await _store.VoidAsync(lease, frozen.Id, cancellationToken))
                {
                    Log.Voided(_logger, _options.GameId, frozen.Gn);
                    _metrics.Transition("void");
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: BauCuaRoundStatus.Closed } closed:
                var due = closed.Times.Settles - _time.GetUtcNow();
                if (due > TimeSpan.Zero)
                {
                    return due < HandOverPoll ? due : HandOverPoll;
                }

                if (await _store.SettleAsync(lease, closed.Id, cancellationToken))
                {
                    Log.Settled(_logger, _options.GameId, closed.Gn);
                    _metrics.Transition("settle");
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"BauCua round {round.Id} is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>What one drain has established so far — each of it from an answer of the database (as Tài Xỉu's Draining).</summary>
    private sealed class Draining
    {
        private bool _read;
        private BauCuaRoundRecord? _round;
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

        public void Read(BauCuaRoundRecord? round)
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: no bonus table is approved; no round opens (looked at again every {Poll})")]
        public static partial void NoBonusTable(ILogger logger, short gameId, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: this host ({Host}) drives the rounds now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, short gameId, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, short gameId, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: round #{Gn} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, short gameId, long gn, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: paused — the game's switch was closed by {By} at {At:o} ({Note}); no round is opened until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, short gameId, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "BauCua {GameId}: the game has no row in game.game_switch, so the database opens no round for it; the migration that adds the game inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: the game's switch is open again; the game goes on with round #{Gn}")]
        public static partial void GoesOn(ILogger logger, short gameId, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: round #{Gn} closed")]
        public static partial void Closed(ILogger logger, short gameId, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: round #{Gn}'s jackpot ask #{PopId} {Status} ({Amount}) {Reason}")]
        public static partial void JackpotDecided(ILogger logger, short gameId, long gn, long popId, JackpotPopStatus status, long amount, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: round #{Gn} closes without its jackpot: this host has not told the round, so it cannot say who the virtual table shows on a gate; the next close cancels its ask")]
        public static partial void JackpotUnknown(ILogger logger, short gameId, long gn);

        [LoggerMessage(Level = LogLevel.Error, Message = "BauCua {GameId}: round #{Gn}'s close could not decide its jackpot; it closes plainly, and the next close cancels the ask")]
        public static partial void JackpotFailed(ILogger logger, Exception exception, short gameId, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: round #{Gn} settled")]
        public static partial void Settled(ILogger logger, short gameId, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: round #{Gn} voided and refunded")]
        public static partial void Voided(ILogger logger, short gameId, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: round #{Gn} was still open past its close with no driver to close it; frozen to be refunded")]
        public static partial void MissedClose(ILogger logger, short gameId, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: lease epoch {Epoch} was taken by another host; it may have been on offer — this host's offer of it got no answer; this one stops driving")]
        public static partial void TakenPerhapsOnOffer(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: nobody took lease epoch {Epoch}; ending the round before the host exits")]
        public static partial void NoSuccessor(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: round #{Gn} could not be closed: for {Waited} the database answered that it is not due; the drain goes on with it open")]
        public static partial void NotClosed(ILogger logger, short gameId, long gn, TimeSpan waited);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: drain done: lease epoch {Epoch} is another host's now; round #{Gn} was {Status} and goes on there")]
        public static partial void DrainedElsewhere(ILogger logger, short gameId, long epoch, long gn, BauCuaRoundStatus status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: drain done: lease epoch {Epoch} is another host's now; round #{Gn} was {Status} and its new holder can only refund it: {Why}")]
        public static partial void DrainedToARefund(ILogger logger, short gameId, long epoch, long gn, BauCuaRoundStatus status, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: drain done: lease epoch {Epoch} is another host's now; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedElsewhereUnread(ILogger logger, short gameId, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: drain done: round #{Gn} is {Status}; no round is left live")]
        public static partial void DrainedEnded(ILogger logger, short gameId, long gn, BauCuaRoundStatus status);

        [LoggerMessage(Level = LogLevel.Information, Message = "BauCua {GameId}: drain done: lease epoch {Epoch}, and the game has no round yet")]
        public static partial void DrainedNoRound(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "BauCua {GameId}: drain done with round #{Gn} still {Status}: lease epoch {Epoch} is still this host's and the round was not ended")]
        public static partial void DrainedLive(ILogger logger, short gameId, long gn, BauCuaRoundStatus status, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "BauCua {GameId}: drain done, lease epoch {Epoch}; how the round was left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedUnread(ILogger logger, short gameId, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Warning, Message = "BauCua {GameId}: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, short gameId, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "BauCua {GameId}: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, short gameId, Exception exception, long heldBack);
    }
}
