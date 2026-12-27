using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// Drives ONE live game's rounds of ours from the host that holds its lease (docs/THIET-KE-LIVE.md §5.7). Every host runs one per game;
/// one holds the game's lease and drives, the others keep asking for it. A turn reads what each unfinished round needs
/// (<see cref="LiveBetStore.ReadDueAsync"/>) and does it — close, settle, freeze, refund — then opens our round on the Dealer's newest
/// betting round: each a transition the database applies only from the status it expects and only for the lease's epoch.
/// </summary>
/// <remarks>
/// <para>The lease, its keeper on its own clock, the self-fence and the give-up are Tài Xỉu's driver's, unchanged in what they do
/// (<see cref="RoundDriver"/>, where every reason is written; <see cref="LeaseTiming.Production"/>: a 10 s lease renewed every 2 s,
/// fenced after 6 s without a renewal). What differs is the round: its result comes from the Dealer, so nothing is drawn at the close,
/// and a late close harms nothing — a bet is refused at our close time by its own statement —, so a round is never voided for a close
/// its driver missed; a round no driver could settle in time is frozen and refunded by the void-after.</para>
/// <para>A drain hands the lease over and voids nothing: the database is the truth, and the next holder goes on from it.</para>
/// <para>The steps run a sweep apart (<see cref="Sweep"/>) — the path that is always right; <see cref="Wake"/> cuts a sweep short
/// (the feed's news that a Dealer round opened or got its result): faster, never needed.</para>
/// </remarks>
internal sealed partial class LiveRoundDriver : IAsyncDisposable
{
    /// <summary>The longest a turn waits for the next when nothing was due.</summary>
    internal static readonly TimeSpan Sweep = TimeSpan.FromSeconds(1);

    /// <summary>How often the pops the source told of rounds already ended are looked for, and the payments that failed tried again.</summary>
    internal static readonly TimeSpan SourcePopsEvery = TimeSpan.FromSeconds(5);

    /// <summary>How often what the table showed of its guests long ago is let go (<see cref="LiveBetStore.GuestsKept"/>).</summary>
    internal static readonly TimeSpan ForgetEvery = TimeSpan.FromMinutes(10);

    /// <summary>The most late pops one turn decides: the others wait for the next.</summary>
    private const int MostLatePops = 20;

    internal static readonly TimeSpan DisposalWait = RoundDriver.DisposalWait;
    private static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(1);

    private readonly LiveBetStore _store;
    private readonly LiveJackpotStore? _jackpot;
    private readonly ILiveShownStakes? _shown;
    private readonly ILiveResultDiagnosis? _diagnosis;
    private readonly ILivePortalJackpot? _portalJackpot;
    private readonly short _gameId;
    private readonly LiveRoundTiming _rounds;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private LiveLease? _lease;
    private long _renewedAt;
    private int _fenced;
    private long _sourcePopsAt;
    private long _forgotAt;
    private Task? _drive;
    private Task? _keep;
    private int _steppingStopped;
    private int _stopped;
    private int _disposed;

    /// <param name="jackpot">The Sunwin pops (§5.14): decided before each settlement and each refund; null, none (a game without a jackpot).</param>
    /// <param name="shown">What the table showed of its guests, kept at each close for a pop to share on; null, none.</param>
    /// <param name="diagnosis">Why the game's rules cannot read a result, logged when a round is frozen for it (live-core-12); null, none.</param>
    /// <param name="portalJackpot">
    /// The game's jackpot (docs/THIET-KE-HU.md §13.10), its source's while the source tells one: decided before each settlement, the pops the
    /// source tells later once theirs has ended; null, none.
    /// </param>
    internal LiveRoundDriver(
        LiveBetStore store, short gameId, LiveRoundTiming rounds, TimeProvider time, ILogger logger, string host, LeaseTiming timing,
        LiveJackpotStore? jackpot = null, ILiveShownStakes? shown = null, ILiveResultDiagnosis? diagnosis = null, ILivePortalJackpot? portalJackpot = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rounds);
        if (!rounds.AreSound)
        {
            throw new ArgumentException($"Live game {gameId}: its round timing cannot be played under.", nameof(rounds));
        }

        _store = store;
        _jackpot = jackpot;
        _shown = shown;
        _diagnosis = diagnosis;
        _portalJackpot = portalJackpot;
        _gameId = gameId;
        _rounds = rounds;
        _time = time;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public short GameId => _gameId;

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public LiveLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Starts its two loops — the steps, and the lease's keeper — and returns them, for the host to supervise.</summary>
    public Task[] Start()
    {
        _drive = DriveAsync(_stopSteps.Token);
        _keep = KeepAsync(_stop.Token);
        return [_drive, _keep];
    }

    /// <summary>Cuts the wait for the next turn short (a wake already pending is enough). Never blocks, never throws.</summary>
    public void Wake() => Volatile.Read(ref _wake).TrySetResult();

    /// <summary>Stops stepping, offers the lease to the other hosts, then stops its keeper: the next holder goes on from the database.</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await StopSteppingAsync(cancellationToken);
        try
        {
            if (Lease is { } lease)
            {
                try
                {
                    var offered = await WithinBudgetAsync(token => _store.OfferLeaseAsync(lease, token), cancellationToken);
                    Log.Offered(_logger, _gameId, lease.Epoch, offered);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    // Not offered: it expires in its own time, and another host takes it then.
                    Log.NotOffered(_logger, _gameId, lease.Epoch, DatabaseWork.Describe(ex));
                }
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
                        Log.Unavailable(_logger, _gameId, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.Failed(_logger, ex, _gameId, heldBack);
                    }
                }

                wait = AfterFailure;
            }

            if (wait <= TimeSpan.Zero)
            {
                continue;
            }

            try
            {
                await WaitForTheNextTurnAsync(wait, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// The sweep, or sooner on a wake. A wake that comes while the turn runs is kept for the wait after it; a signal that fired is
    /// replaced, so the next wake cuts the next wait — never two waits for one wake, never a wake lost.
    /// </summary>
    private async Task WaitForTheNextTurnAsync(TimeSpan wait, CancellationToken stop)
    {
        var signal = Volatile.Read(ref _wake);
        if (!signal.Task.IsCompleted)
        {
            using var delay = CancellationTokenSource.CreateLinkedTokenSource(stop);
            await Task.WhenAny(Task.Delay(wait, _time, delay.Token), signal.Task);
            await delay.CancelAsync();
            stop.ThrowIfCancellationRequested();
        }

        if (signal.Task.IsCompleted)
        {
            Interlocked.CompareExchange(ref _wake, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), signal);
        }
    }

    /// <summary>One turn: take the lease when this host has none, else the steps that are due.</summary>
    private async Task<TimeSpan> TurnAsync(CancellationToken stop)
    {
        if (Lease is not { } lease)
        {
            if (await _store.TryAcquireLeaseAsync(_gameId, _host, _holder, _timing.Lifetime, stop) is not { } acquired)
            {
                return _timing.Acquire;
            }

            Interlocked.Exchange(ref _renewedAt, _time.GetTimestamp());
            Interlocked.Exchange(ref _fenced, 0);
            Volatile.Write(ref _lease, acquired);
            Log.Acquired(_logger, _gameId, acquired.Epoch, _host);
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

    /// <summary>
    /// What each unfinished round needs, then our next round: zero when anything moved (the next turn at once — one step may make the
    /// next due), the sweep otherwise. A round whose step fails — its escrow does not hold its stakes, or anything else — is left where it
    /// is, said, and the others and the next opening go on: one round must never hold its game's other rounds (review of C2.6). What a
    /// failed step may have done is decided again next turn, under the same keys and the same status conditions.
    /// </summary>
    private async Task<TimeSpan> StepAsync(LiveLease lease, CancellationToken stop)
    {
        var moved = false;
        foreach (var step in await _store.ReadDueAsync(_gameId, _rounds, stop))
        {
            try
            {
                moved |= step.Due switch
                {
                    LiveRoundDue.Close => await CloseAsync(lease, stop) > 0,
                    LiveRoundDue.Settle => await SettleAsync(lease, step.RoundId, stop),
                    LiveRoundDue.FreezeResultBeforeClose => await FreezeAsync(lease, step, LiveVoidReason.ResultBeforeClose, stop),
                    LiveRoundDue.FreezeNoResult => await FreezeAsync(lease, step, LiveVoidReason.NoResultInTime, stop),
                    LiveRoundDue.FreezeUnreadable => await FreezeAsync(lease, step, LiveVoidReason.UnreadableResult, stop),
                    LiveRoundDue.Refund => await RefundAsync(lease, step.RoundId, stop),
                    _ => false,
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.StepFailed(_logger, ex, _gameId, step.RoundId, step.Due, heldBack);
                }
            }
        }

        if (await _store.OpenNextAsync(lease, _rounds, stop) is { } opened)
        {
            Log.Opened(_logger, _gameId, opened.Id, opened.SessionId, opened.ClosesAt);
            moved = true;
        }

        await ShareLateSourcePopsAsync(lease, stop);
        return moved ? TimeSpan.Zero : Sweep;
    }

    private Task<int> CloseAsync(LiveLease lease, CancellationToken stop) =>
        _portalJackpot is { Runs: true } jackpot ? _store.CloseDueKeepingTableAsync(lease, jackpot, stop) : _store.CloseDueAsync(lease, _shown, stop);

    private async Task<bool> SettleAsync(LiveLease lease, long roundId, CancellationToken stop)
    {
        try
        {
            // A Sunwin pop on the round is decided — and its players paid — BEFORE the round settles (§5.14): a pop that cannot be
            // decided now throws, and the round waits for the next turn, decided again under the same key.
            await DecideJackpotAsync(lease, roundId, stop);
            await DecidePortalJackpotAsync(lease, roundId, stop);
            await ShareSourcePopAsync(lease, roundId, stop);
            if (!await _store.SettleAsync(lease, roundId, stop))
            {
                return false;
            }

            Log.Settled(_logger, _gameId, roundId);
            return true;
        }
        catch (LiveEscrowMismatchException mismatch)
        {
            // The brake held: nothing is paid, the round stays closed for the reconciliation and an operator (CLAUDE.md rule 16).
            if (_failures.TryWrite(out var heldBack))
            {
                Log.EscrowMismatch(_logger, mismatch, _gameId, roundId, heldBack);
            }

            return false;
        }
    }

    private async Task<bool> FreezeAsync(LiveLease lease, LiveRoundStep step, LiveVoidReason reason, CancellationToken stop)
    {
        if (!await _store.FreezeAsync(lease, step.RoundId, reason, _rounds, step.ResultRaw, stop))
        {
            return false;
        }

        Log.Frozen(_logger, _gameId, step.RoundId, reason);
        if (reason == LiveVoidReason.UnreadableResult && _diagnosis is not null && step.ResultRaw is { } raw)
        {
            TellWhyUnreadable(step.RoundId, raw);
        }

        return true;
    }

    /// <summary>
    /// After the freeze's COMMIT, so it never throws: the game's diagnosis of the result its rules could not read, logged with its code
    /// (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.14). A diagnosis that throws, or sees nothing, is said so — the freeze stands either way.
    /// </summary>
    private void TellWhyUnreadable(long roundId, string resultRaw)
    {
        try
        {
            if (_diagnosis!.Diagnose(resultRaw) is { } problem)
            {
                Log.Unreadable(_logger, _gameId, roundId, problem.Code, problem.Detail);
            }
            else
            {
                Log.UnreadableUndiagnosed(_logger, _gameId, roundId);
            }
        }
        catch (Exception ex)
        {
            Log.DiagnosisFailed(_logger, ex, _gameId, roundId);
        }
    }

    private async Task<bool> RefundAsync(LiveLease lease, long roundId, CancellationToken stop)
    {
        try
        {
            // A voided round pays no pop (the owner's Q-J5): a pop on it is recorded so, and its guests let go, before its refund.
            await DecideJackpotAsync(lease, roundId, stop);
            if (!await _store.RefundAsync(lease, roundId, stop))
            {
                return false;
            }

            Log.Refunded(_logger, _gameId, roundId);
            return true;
        }
        catch (LiveEscrowMismatchException mismatch)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.EscrowMismatch(_logger, mismatch, _gameId, roundId, heldBack);
            }

            return false;
        }
    }

    /// <summary>Decides a round's Sunwin pop (§5.14) and says it; nothing for a game without a jackpot.</summary>
    private async Task DecideJackpotAsync(LiveLease lease, long roundId, CancellationToken stop)
    {
        if (_jackpot is null || await _jackpot.DecideAsync(lease, roundId, stop) is not { } pop)
        {
            return;
        }

        if (pop.Reason == LiveJackpotReason.GuestsUnknown)
        {
            // The owner's Q-J6: not paid automatically, recorded and told.
            Log.JackpotGuestsUnknown(_logger, _gameId, roundId, pop.SessionId, pop.Jackpot ?? 0);
        }
        else
        {
            Log.JackpotDecided(_logger, _gameId, roundId, pop.SessionId, pop.Gates, pop.Reason, pop.Jackpot ?? 0, pop.Paid);
        }
    }

    /// <summary>
    /// The portal's own jackpot of a round about to settle (docs/THIET-KE-HU.md §13.10) — its ask decided, the players' shares paid —, said
    /// when the round had an ask. Nothing for a game without one, nor at a refund: a refunded round pops nothing.
    /// </summary>
    private async Task DecidePortalJackpotAsync(LiveLease lease, long roundId, CancellationToken stop)
    {
        if (_portalJackpot is null || await _store.DecidePortalJackpotAsync(lease, roundId, _portalJackpot, stop) is not { } ask)
        {
            return;
        }

        if (ask.Status == JackpotPopStatus.Popped)
        {
            Log.PortalJackpotPopped(_logger, _gameId, roundId, ask.Gn, ask.Id, ask.Gate, ask.Amount ?? 0);
        }
        else
        {
            Log.PortalJackpotNotPopped(_logger, _gameId, roundId, ask.Gn, ask.Id, ask.Gate, ask.Reason ?? "");
        }
    }

    /// <summary>
    /// The pop of the source's jackpot told with the result of a round about to settle (docs/THIET-KE-HU.md §13.10): shared, its players paid, so
    /// the table shows it with the result. It never holds the round's own money up: what fails is said, and the round settles — a pop decided is
    /// paid later under the same key, one not decided comes again with the source's history (<see cref="ShareLateSourcePopsAsync"/>).
    /// </summary>
    private async Task ShareSourcePopAsync(LiveLease lease, long roundId, CancellationToken stop)
    {
        if (_portalJackpot is null)
        {
            return;
        }

        try
        {
            if (_portalJackpot.Runs && await _store.ShareSourcePopAsync(lease, roundId, _portalJackpot, stop) is { } decision)
            {
                Say(decision);
            }

            Say(await _store.PaySourcePopsAsync(_gameId, roundId, stop));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            SourcePopFailed(ex);
        }
    }

    /// <summary>
    /// Every <see cref="SourcePopsEvery"/>: the pops the source told of rounds of ours that ended without them, decided one by one, and every
    /// player owed a share paid — the jackpot switched off since or not: a pop decided is a pop paid. Beside the rounds: it holds none up.
    /// </summary>
    private async Task ShareLateSourcePopsAsync(LiveLease lease, CancellationToken stop)
    {
        if (_portalJackpot is null || !IsDue(ref _sourcePopsAt, SourcePopsEvery))
        {
            return;
        }

        try
        {
            for (var pops = 0; pops < MostLatePops && _portalJackpot.Runs && await _store.ShareLateSourcePopAsync(lease, _portalJackpot, stop) is { } decision; pops++)
            {
                Say(decision);
            }

            Say(await _store.PaySourcePopsAsync(_gameId, roundId: null, stop));
            if (IsDue(ref _forgotAt, ForgetEvery))
            {
                await _store.ForgetOldGuestsAsync(_gameId, stop);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            SourcePopFailed(ex);
        }
    }

    /// <summary>Whether <paramref name="every"/> went by since <paramref name="last"/>, which is then now; the first time, at once.</summary>
    private bool IsDue(ref long last, TimeSpan every)
    {
        if (last != 0 && _time.GetElapsedTime(last) < every)
        {
            return false;
        }

        last = _time.GetTimestamp();
        return true;
    }

    private void Say(LiveSourcePopDecision decision)
    {
        if (decision.Pop is { } pop)
        {
            Log.SourcePopShared(_logger, _gameId, decision.RoundId, decision.SessionId, pop.Id, pop.Gate, pop.Amount ?? 0, decision.Late);
        }
        else if (decision.Reason is LiveSourcePopUnshared.GuestsUnknown)
        {
            Log.SourcePopGuestsUnknown(_logger, _gameId, decision.RoundId, decision.SessionId);
        }
        else
        {
            Log.SourcePopNotShared(_logger, _gameId, decision.RoundId, decision.SessionId, decision.Reason);
        }
    }

    private void Say(IReadOnlyList<LiveSourcePopPayment> payments)
    {
        foreach (var payment in payments)
        {
            if (payment.Failure is { } failure)
            {
                Log.SourcePopUnpaid(_logger, failure, _gameId, payment.RoundId, payment.SessionId);
            }
            else if (payment.Paid is { } paid)
            {
                var sum = paid.Players.Sum(player => player.Won);
                Log.SourcePopPaid(_logger, _gameId, paid.RoundId, paid.SessionId, paid.Players.Count, sum);
                if (paid.Late)
                {
                    _portalJackpot!.PaidLate(paid);
                }
            }
        }
    }

    private void SourcePopFailed(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            Log.SourcePopFailed(_logger, exception, _gameId, heldBack);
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
                if (await WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop))
                {
                    Interlocked.Exchange(ref _renewedAt, _time.GetTimestamp());
                    if (Interlocked.Exchange(ref _fenced, 0) == 1)
                    {
                        Log.Resumed(_logger, _gameId, lease.Epoch);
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
                    Log.Unavailable(_logger, _gameId, DatabaseWork.Describe(ex), heldBack);
                }
            }

            if (SelfFenced && Interlocked.Exchange(ref _fenced, 1) == 0)
            {
                Log.Lapsed(_logger, _gameId, lease.Epoch, _timing.SelfFence);
            }
        }
    }

    /// <summary>The database says <paramref name="lease"/> is another holder's: dropped once.</summary>
    private void GiveUp(LiveLease lease)
    {
        if (Interlocked.CompareExchange(ref _lease, null, lease) == lease)
        {
            Log.Lost(_logger, _gameId, lease.Epoch);
        }
    }

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — Sunwin's jackpot popped on gate(s) {Gates}: {Reason}, jackpot {Jackpot}, the house paid {Paid}")]
        public static partial void JackpotDecided(ILogger logger, short gameId, long roundId, long sessionId, IReadOnlyList<short> gates, LiveJackpotReason reason, long jackpot, long paid);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — Sunwin's jackpot ({Jackpot}) popped, but what the table showed of its guests at close is not known: nothing is paid automatically (Q-J6); an operator decides")]
        public static partial void JackpotGuestsUnknown(ILogger logger, short gameId, long roundId, long sessionId, long jackpot);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — the portal's jackpot popped by ask {PopId} on gate {Gate}: {Amount}")]
        public static partial void PortalJackpotPopped(ILogger logger, short gameId, long roundId, long sessionId, long popId, int gate, long amount);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — ask {PopId} of the portal's jackpot on gate {Gate} did not pop: {Reason}")]
        public static partial void PortalJackpotNotPopped(ILogger logger, short gameId, long roundId, long sessionId, long popId, int gate, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — its source's jackpot popped, shared here as pop {PopId} on gate {Gate}: {Amount} (after the round had settled: {Late})")]
        public static partial void SourcePopShared(ILogger logger, short gameId, long roundId, long sessionId, long popId, int gate, long amount, bool late);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — its source's jackpot popped, not shared here: {Reason}")]
        public static partial void SourcePopNotShared(ILogger logger, short gameId, long roundId, long sessionId, LiveSourcePopUnshared? reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — its source's jackpot popped on a gate of our players', but what the table showed of its guests there is not known: nothing is paid; an operator decides")]
        public static partial void SourcePopGuestsUnknown(ILogger logger, short gameId, long roundId, long sessionId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — the pop of its source's jackpot paid {Players} player(s) {Paid}")]
        public static partial void SourcePopPaid(ILogger logger, short gameId, long roundId, long sessionId, int players, long paid);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live game {GameId}: round {RoundId} (Dealer #{SessionId}) — the players of its source's pop could not be paid; tried again under the same key, the round goes on")]
        public static partial void SourcePopUnpaid(ILogger logger, Exception exception, short gameId, long roundId, long sessionId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live game {GameId}: a pop of its source's jackpot could not be decided or paid just now; the rounds go on, it is tried again ({HeldBack} more held back)")]
        public static partial void SourcePopFailed(ILogger logger, Exception exception, short gameId, long heldBack);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: lease acquired (epoch {Epoch}) by {Host}")]
        public static partial void Acquired(ILogger logger, short gameId, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: lease epoch {Epoch} is another holder's now; this host stops driving the game")]
        public static partial void Lost(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: lease epoch {Epoch} not renewed for {SelfFence}: no step until it is")]
        public static partial void Lapsed(ILogger logger, short gameId, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: lease epoch {Epoch} renewed again; stepping on")]
        public static partial void Resumed(ILogger logger, short gameId, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: drained, lease epoch {Epoch} offered: {Offered}")]
        public static partial void Offered(ILogger logger, short gameId, long epoch, bool offered);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: drained, lease epoch {Epoch} not offered ({Reason}); it expires in its own time")]
        public static partial void NotOffered(ILogger logger, short gameId, long epoch, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} opened on Dealer round {SessionId}, closing at {ClosesAt:O}")]
        public static partial void Opened(ILogger logger, short gameId, long roundId, long sessionId, DateTimeOffset closesAt);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} settled")]
        public static partial void Settled(ILogger logger, short gameId, long roundId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: round {RoundId} frozen to be refunded ({Reason})")]
        public static partial void Frozen(ILogger logger, short gameId, long roundId, LiveVoidReason reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: round {RoundId}'s result does not read: {Code} ({Detail})")]
        public static partial void Unreadable(ILogger logger, short gameId, long roundId, string code, string detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: round {RoundId}'s result does not read, and the game's diagnosis sees no problem in it")]
        public static partial void UnreadableUndiagnosed(ILogger logger, short gameId, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live game {GameId}: the diagnosis of round {RoundId}'s result failed; the round stays frozen to be refunded")]
        public static partial void DiagnosisFailed(ILogger logger, Exception exception, short gameId, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live game {GameId}: round {RoundId} refunded")]
        public static partial void Refunded(ILogger logger, short gameId, long roundId);

        [LoggerMessage(Level = LogLevel.Critical, Message = "Live game {GameId}: round {RoundId}'s escrow does not hold its stakes; nothing is paid, the round stays for the reconciliation ({HeldBack} more held back)")]
        public static partial void EscrowMismatch(ILogger logger, Exception exception, short gameId, long roundId, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: the database is not reachable just now ({Reason}); {HeldBack} more held back")]
        public static partial void Unavailable(ILogger logger, short gameId, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live game {GameId}: a turn failed; {HeldBack} more held back")]
        public static partial void Failed(ILogger logger, Exception exception, short gameId, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live game {GameId}: round {RoundId} could not {Due}; it is left where it stands, the other rounds go on ({HeldBack} more held back)")]
        public static partial void StepFailed(ILogger logger, Exception exception, short gameId, long roundId, LiveRoundDue due, long heldBack);
    }
}
