using Games.XocDia;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.XocDia;

/// <summary>A room of a Xóc Đĩa version as its driver steps it: its index, the minimum its rounds are opened with, how logs and numbers name it.</summary>
internal sealed record XocDiaDriverRoom(short Index, long MinimumStake, string Name, string Tag);

/// <summary>
/// What a version's driver steps (<see cref="XocDiaDriver"/>): its rooms in the order a turn steps them and the schedule every
/// round is opened under — and the words its logs say it by: <paramref name="Game"/> ("Xóc Đĩa"), <paramref name="RoomsWord"/>
/// ("the four rooms"), the <paramref name="Migration"/> that brought its switch row in.
/// </summary>
internal sealed record XocDiaDriverOptions(string Game, string RoomsWord, string Migration, RoundSchedule Schedule, IReadOnlyList<XocDiaDriverRoom> Rooms);

/// <summary>
/// Drives a Xóc Đĩa version's rounds in its rooms from the host that holds the version's lease (docs/THIET-KE-XOC-DIA.md §4.6;
/// the family's since 2026-10-16, §12.2 6b: Tứ Linh's driver moved here, a move plus parameters). Every host runs one per
/// version; one holds the lease and drives all its rooms, the others keep asking for it. A turn reads each room's newest round
/// and takes there the ONE step that is due — open, close, settle or void — each a transition the database applies only from
/// the status it expects and only for the lease's epoch.
/// </summary>
/// <remarks>
/// The lease, its keeper, the self-fence and the hand-over are Tài Xỉu's driver's as Sicbo's driver has them, unchanged in
/// what they do (<see cref="RoundDriver"/>: every reason is written there, from five rounds of review). What differs:
/// <list type="bullet">
/// <item><b>Its rooms, one lease.</b> A turn steps each room in turn; each room's step stands alone — a room whose step
///   fails waits <see cref="AfterFailure"/> and the others go on — and the turn sleeps until the soonest room is due.</item>
/// <item><b>Open</b>: the round is drawn HERE — four coins and a key (<see cref="RoundDraw.Draw"/>, the cryptographic
///   source) — and inserted with them: its MD5 exists before any bet. A refused opening draws anew at the next attempt:
///   nothing drawn is ever kept or chosen between (rule 15).</item>
/// <item><b>Close</b> at the round's close time, nothing computed; <b>settle</b> at its settlement time (after the plate is
///   opened), held to the database's clock by the statement; <b>next</b> once the round has ended.</item>
/// <item><b>Drain</b> (§4.6; the Dual contract's L5): a draining host closes a round in its last seconds, offers the lease
///   and waits for a successor — and NEVER voids. With nobody to take the lease it stops and leaves its rounds live under
///   the lease: whoever drives next applies the rounds' own rules (E7) — a round no driver was present at the close of is
///   refunded whole, a closed one is settled. A host leaving is never a reason to refund a round.</item>
/// </list>
/// </remarks>
internal partial class XocDiaDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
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

    private readonly IXocDiaRoundStore _store;
    private readonly IGameSwitches? _switches;
    private readonly XocDiaDriverOptions _options;
    private readonly Dictionary<short, XocDiaDriverRoom> _rooms;
    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private readonly XocDiaMetrics _metrics;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private XocDiaLease? _lease;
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

    /// <param name="options">The version's rooms, schedule and words (<see cref="XocDiaDriverOptions"/>).</param>
    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    protected XocDiaDriver(
        IXocDiaRoundStore store,
        XocDiaDriverOptions options,
        IRandomSource random,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null)
    {
        _store = store;
        _switches = switches;
        _options = options;
        _rooms = options.Rooms.ToDictionary(room => room.Index);
        _random = random;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public XocDiaLease? Lease => Volatile.Read(ref _lease);

    /// <summary>Two loops — the steps, and the lease's keeper on its own clock — started and supervised here (as <see cref="RoundDriver.StartAsync"/>).</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync($"{_options.Game}'s round driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its rounds over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Stop stepping, then hand the rounds over — never end them (§4.6).</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await StopSteppingAsync(cancellationToken);
        try
        {
            if (Lease is { } lease)
            {
                var drain = new Draining(_rooms.ToDictionary(room => room.Key, room => room.Value.Name));
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await HandOverAsync(lease, drain, cancellationToken);
                }
                finally
                {
                    await SayHowTheRoomsWereLeftAsync(lease, drain, cancellationToken);
                }
            }
        }
        finally
        {
            await StopDrivingAsync(cancellationToken);
        }
    }

    /// <summary>The last lines of a drain that was driving: how each room was left, as the database says it.</summary>
    private async Task SayHowTheRoomsWereLeftAsync(XocDiaLease lease, Draining drain, CancellationToken cancellationToken)
    {
        XocDiaLeaseStanding standing;
        var rounds = new List<XocDiaRoundRecord>(_options.Rooms.Count);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            standing = await WithinBudgetAsync(_store.ReadLeaseStandingAsync, cancellationToken);
            foreach (var room in _options.Rooms)
            {
                if (await WithinBudgetAsync(token => _store.ReadLatestRoundAsync(room.Index, token), cancellationToken) is { } round)
                {
                    rounds.Add(round);
                }
            }
        }
        catch (Exception ex)
        {
            var reason = cancellationToken.IsCancellationRequested ? "the drain ran out of its time" : DatabaseWork.Describe(ex);
            Log.DrainedUnread(_logger, _options.Game, lease.Epoch, reason, drain.LastRead);
            return;
        }

        var mine = standing.IsHeldAs(lease);
        if (!mine)
        {
            GiveUp(lease);
        }

        if (rounds.Count == 0)
        {
            Log.DrainedNoRound(_logger, _options.Game, lease.Epoch);
            return;
        }

        foreach (var round in rounds)
        {
            var room = RoomOf(round).Name;
            if (!mine)
            {
                Log.DrainedElsewhere(_logger, _options.Game, lease.Epoch, room, round.Gn, round.Status);
            }
            else if (round.IsLive)
            {
                // By design (§4.6): left live under the lease, for whoever drives next to finish by the round's own rules.
                Log.DrainedLive(_logger, _options.Game, room, round.Gn, round.Status, lease.Epoch);
            }
            else
            {
                Log.DrainedEnded(_logger, _options.Game, room, round.Gn, round.Status);
            }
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

    /// <summary>The drain, turn by turn, each on fresh facts (as <see cref="RoundDriver"/>'s, without its end of the round).</summary>
    private async Task HandOverAsync(XocDiaLease lease, Draining drain, CancellationToken cancellationToken)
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

                var rounds = new List<XocDiaRoundRecord>(_options.Rooms.Count);
                foreach (var room in _options.Rooms)
                {
                    if (await WithinBudgetAsync(token => _store.ReadLatestRoundAsync(room.Index, token), cancellationToken) is { } round)
                    {
                        rounds.Add(round);
                    }
                }

                drain.Read(rounds);
                if (await DrainStepAsync(lease, rounds, drain, cancellationToken) is not { } next)
                {
                    return;
                }

                wait = next;
            }
            catch (Exception ex) when (Passes(ex) && !cancellationToken.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Unavailable(_logger, _options.Game, DatabaseWork.Describe(ex), heldBack);
                }

                drain.Unanswered();
                wait = AfterFailure;
            }

            await Task.Delay(wait, _time, cancellationToken);
        }
    }

    /// <summary>
    /// The one step of a drain's turn: close a round in its last seconds (in any room), offer, wait for a successor — closing
    /// a round whose time comes meanwhile, as the holder that was present at it. Null once there is nothing more to do: the
    /// lease is offered and nobody took it in time. Nothing is frozen or voided here (§4.6).
    /// </summary>
    private async Task<TimeSpan?> DrainStepAsync(XocDiaLease lease, IReadOnlyList<XocDiaRoundRecord> rounds, Draining drain, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        foreach (var round in rounds)
        {
            if (round.Status != XocDiaRoundStatus.Open || round.Times.Closes - now >= HandOverGuard || drain.GaveUpClosing.Contains(round.Id))
            {
                continue;
            }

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

            var room = RoomOf(round).Name;
            Log.NotClosed(_logger, _options.Game, room, round.Gn, HandOverGuard);
            drain.GaveUpClosing.Add(round.Id);
            drain.RefusedSince = null;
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

        foreach (var overdue in rounds)
        {
            if (overdue.Status == XocDiaRoundStatus.Open && now >= overdue.Times.Closes && !drain.GaveUpClosing.Contains(overdue.Id)
                && await CloseOrRefundMissedAsync(lease, overdue, cancellationToken))
            {
                drain.WaitAgain();
                return TimeSpan.Zero;
            }
        }

        if (!drain.WaitedOut(_time, _timing.Acquire))
        {
            return HandOverPoll;
        }

        Log.NoSuccessor(_logger, _options.Game, lease.Epoch);
        return null;
    }

    /// <summary>The database says <paramref name="lease"/> is another holder's: dropped once, and said as what happened.</summary>
    private void GiveUp(XocDiaLease lease)
    {
        if (Interlocked.CompareExchange(ref _lease, null, lease) != lease)
        {
            return;
        }

        if (Interlocked.Read(ref _offeredEpoch) == lease.Epoch)
        {
            Log.HandedOver(_logger, _options.Game, lease.Epoch);
            _metrics.Lease("handed-over");
        }
        else if (Interlocked.Read(ref _offerSentEpoch) == lease.Epoch)
        {
            Log.TakenPerhapsOnOffer(_logger, _options.Game, lease.Epoch);
            _metrics.Lease("taken");
        }
        else
        {
            Log.Lost(_logger, _options.Game, lease.Epoch);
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
                        Log.Unavailable(_logger, _options.Game, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.Failed(_logger, ex, _options.Game, heldBack);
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

    /// <summary>One turn: take the lease when this host has none, else the step due in each room.</summary>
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
            Log.Acquired(_logger, _options.Game, acquired.Epoch, _host, _options.RoomsWord);
            _metrics.Lease("acquired");
            return TimeSpan.Zero;
        }

        if (SelfFenced)
        {
            return Recheck;
        }

        var next = await StepRoomsAsync(lease, stop);
        return next < _timing.Renew ? next : _timing.Renew;
    }

    /// <summary>The version's room a round is of (by its index).</summary>
    private XocDiaDriverRoom RoomOf(XocDiaRoundRecord round) => _rooms[round.Room];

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
                        Log.Resumed(_logger, _options.Game, lease.Epoch);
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
                    Log.Unavailable(_logger, _options.Game, DatabaseWork.Describe(ex), heldBack);
                }
            }

            if (SelfFenced && Interlocked.Exchange(ref _fenced, 1) == 0)
            {
                Log.Lapsed(_logger, _options.Game, lease.Epoch, _timing.SelfFence);
                _metrics.Lease("lapsed");
            }
        }
    }

    private Task<bool> RenewWithinBudgetAsync(XocDiaLease lease, CancellationToken stop) =>
        WithinBudgetAsync(token => _store.RenewLeaseAsync(lease, _timing.Lifetime, token), stop);

    private async Task<T> WithinBudgetAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken stop)
    {
        using var budget = new CancellationTokenSource(_timing.RenewBudget, _time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        return await query(bounded.Token);
    }

    /// <summary>A round due to close: refunded when no driver was there at its close time, closed otherwise (freeze asked first, as Tài Xỉu's).</summary>
    private async Task<bool> CloseOrRefundMissedAsync(XocDiaLease lease, XocDiaRoundRecord round, CancellationToken cancellationToken)
    {
        var room = RoomOf(round);
        if (await _store.FreezeMissedCloseAsync(lease, round.Id, cancellationToken))
        {
            Log.MissedClose(_logger, _options.Game, room.Name, round.Gn);
            _metrics.Transition("freeze", room.Tag);
            return true;
        }

        if (await CloseAsync(lease, round, cancellationToken))
        {
            Log.Closed(_logger, _options.Game, room.Name, round.Gn);
            _metrics.Transition("close", room.Tag);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Closes the round's betting (the store's close). A version whose room keeps a jackpot closes that room's rounds with
    /// the jackpot's part in the same transaction (Tứ Linh's Hoàng Kim Long — LAB ONLY).
    /// </summary>
    protected virtual Task<bool> CloseAsync(XocDiaLease lease, XocDiaRoundRecord round, CancellationToken cancellationToken) =>
        _store.CloseAsync(lease, round.Id, cancellationToken);

    /// <summary>The version's store, for a version's own close (<see cref="CloseAsync(XocDiaLease, XocDiaRoundRecord, CancellationToken)"/>).</summary>
    protected IXocDiaRoundStore Store => _store;

    /// <summary>
    /// When the room's next round is asked for after <paramref name="round"/>, settled: at its end — or later, where a version's room
    /// gives a round more time to be shown (2009's Phoenix pop). Never sooner: the database opens no round before the last has ended.
    /// </summary>
    protected virtual DateTimeOffset NextOpensAt(XocDiaRoundRecord round) => round.Times.Ends;

    /// <summary>
    /// Each room's step, each on its own: a room whose step fails is told and waits <see cref="AfterFailure"/>, and the others
    /// are stepped all the same — one room's fault never stands the others still. Returns how long until the soonest
    /// room is due.
    /// </summary>
    private async Task<TimeSpan> StepRoomsAsync(XocDiaLease lease, CancellationToken stop)
    {
        var next = TimeSpan.MaxValue;
        foreach (var room in _options.Rooms)
        {
            TimeSpan wait;
            try
            {
                wait = await StepAsync(lease, room, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    if (DatabaseWork.IsTransient(ex))
                    {
                        Log.RoomUnavailable(_logger, _options.Game, room.Name, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.RoomFailed(_logger, ex, _options.Game, room.Name, heldBack);
                    }
                }

                wait = AfterFailure;
            }

            if (wait < next)
            {
                next = wait;
            }
        }

        return next;
    }

    /// <summary>The one step due now in <paramref name="room"/>, if any; returns how long until its next one.</summary>
    private async Task<TimeSpan> StepAsync(XocDiaLease lease, XocDiaDriverRoom room, CancellationToken stop)
    {
        var round = await _store.ReadLatestRoundAsync(room.Index, stop);
        var now = _time.GetUtcNow();
        switch (round)
        {
            case null:
            case { Status: XocDiaRoundStatus.Voided }:
                return await OpenAsync(lease, room, stop);

            case { Status: XocDiaRoundStatus.Settled }:
                // This host's clock only says when to ask: the database opens no round in the room before its last one has ended.
                var opens = NextOpensAt(round);
                return now < opens ? opens - now : await OpenAsync(lease, room, stop);

            case { Status: XocDiaRoundStatus.Open }:
                if (now < round.Times.Closes)
                {
                    return round.Times.Closes - now;
                }

                return await CloseOrRefundMissedAsync(lease, round, stop) ? TimeSpan.Zero : Recheck;

            case { Status: XocDiaRoundStatus.Closed }:
                if (now < round.Times.Settles)
                {
                    return round.Times.Settles - now;
                }

                // Held to the database's clock by the statement: a host whose clock runs ahead is told "not yet".
                if (await _store.SettleAsync(lease, round.Id, stop))
                {
                    Log.Settled(_logger, _options.Game, room.Name, round.Gn);
                    _metrics.Transition("settle", room.Tag);
                    return TimeSpan.Zero;
                }

                return Recheck;

            case { Status: XocDiaRoundStatus.Voiding }:
                if (await _store.VoidAsync(lease, round.Id, stop))
                {
                    Log.Voided(_logger, _options.Game, room.Name, round.Gn);
                    _metrics.Transition("void", room.Tag);
                    return TimeSpan.Zero;
                }

                return Recheck;

            default:
                throw new InvalidOperationException($"{_options.Game} round {round.Id} (room {room.Name}) is in a state the driver does not know: {round.Status}.");
        }
    }

    /// <summary>
    /// Draws the room's next round and asks the database for it. Refused — not yet due, the lease just lost — the room comes
    /// back at once, and draws anew; refused because the game is closed by its switch, every <see cref="PausedPoll"/>.
    /// </summary>
    private async Task<TimeSpan> OpenAsync(XocDiaLease lease, XocDiaDriverRoom room, CancellationToken stop)
    {
        var draw = RoundDraw.Draw(_random);
        if (await _store.OpenAsync(lease, room.Index, _options.Schedule, room.MinimumStake, draw, stop) is not { } opened)
        {
            return await IsPausedAsync(stop) ? PausedPoll : Recheck;
        }

        if (Interlocked.Exchange(ref _paused, 0) == 1)
        {
            Log.GoesOn(_logger, _options.Game, room.Name, opened.Gn);
        }

        Log.Opened(_logger, _options.Game, room.Name, opened.Gn, opened.Id);
        _metrics.Transition("open", room.Tag);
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
                Log.NoSwitch(_logger, _options.Game, _store.GameId, _options.Migration);
            }
            else
            {
                Log.Paused(_logger, _options.Game, state.ChangedBy, state.ChangedAt, state.Note ?? "no note", PausedPoll);
            }
        }

        return true;
    }

    /// <summary>What one drain has established so far — each of it from an answer of the database (as Tài Xỉu's Draining).</summary>
    /// <param name="names">The version's rooms by index, as its logs name them.</param>
    private sealed class Draining(IReadOnlyDictionary<short, string> names)
    {
        private readonly IReadOnlyDictionary<short, string> _names = names;
        private bool _read;
        private IReadOnlyList<XocDiaRoundRecord> _rounds = [];
        private TimeSpan _waited;
        private TimeSpan _waitedWithoutJumps;
        private long? _lastWaitingTurn;
        private long? _jumped;
        private bool _lastTurnWasSlow;

        public bool Offered { get; set; }

        public long TurnBegan { get; set; }

        public long? RefusedSince { get; set; }

        /// <summary>Rounds the database kept refusing to close for <see cref="HandOverGuard"/>: the drain goes on with them open.</summary>
        public HashSet<long> GaveUpClosing { get; } = [];

        public string LastRead =>
            !_read ? "nothing"
            : _rounds.Count == 0 ? "no round"
            : string.Join(", ", _rounds.Select(round => $"{_names[round.Room]} #{round.Gn} {round.Status}"));

        public void Read(IReadOnlyList<XocDiaRoundRecord> rounds)
        {
            _read = true;
            _rounds = rounds;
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
        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: this host ({Host}) drives {Rooms} now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, string game, long epoch, string host, string rooms);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, string game, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, string game, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, string game, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game} {Room}: round #{Gn} opened (id {RoundId})")]
        public static partial void Opened(ILogger logger, string game, string room, long gn, long roundId);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: paused — the game's switch was closed by {By} at {At:o} ({Note}); no round is opened in any room until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string game, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "{Game}: game {GameId} has no row in game.game_switch, so the database opens no round for it; migration {Migration} inserts that row")]
        public static partial void NoSwitch(ILogger logger, string game, short gameId, string migration);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game} {Room}: the game's switch is open again; the game goes on with round #{Gn}")]
        public static partial void GoesOn(ILogger logger, string game, string room, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game} {Room}: round #{Gn} closed")]
        public static partial void Closed(ILogger logger, string game, string room, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game} {Room}: round #{Gn} settled")]
        public static partial void Settled(ILogger logger, string game, string room, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game} {Room}: round #{Gn} voided and refunded")]
        public static partial void Voided(ILogger logger, string game, string room, long gn);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game} {Room}: round #{Gn} was still open past its close with no driver to close it; frozen to be refunded")]
        public static partial void MissedClose(ILogger logger, string game, string room, long gn);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, string game, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: lease epoch {Epoch} was taken by another host; it may have been on offer — this host's offer of it got no answer; this one stops driving")]
        public static partial void TakenPerhapsOnOffer(ILogger logger, string game, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: nobody took lease epoch {Epoch}; the rounds are left live under it for whoever drives next (no round is voided because a host leaves)")]
        public static partial void NoSuccessor(ILogger logger, string game, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game} {Room}: round #{Gn} could not be closed: for {Waited} the database answered that it is not due; the drain goes on with it open")]
        public static partial void NotClosed(ILogger logger, string game, string room, long gn, TimeSpan waited);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: drain done: lease epoch {Epoch} is another host's now; {Room} round #{Gn} was {Status} and goes on there")]
        public static partial void DrainedElsewhere(ILogger logger, string game, long epoch, string room, long gn, XocDiaRoundStatus status);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: drain done: {Room} round #{Gn} is {Status}")]
        public static partial void DrainedEnded(ILogger logger, string game, string room, long gn, XocDiaRoundStatus status);

        [LoggerMessage(Level = LogLevel.Information, Message = "{Game}: drain done: lease epoch {Epoch}, and the game has no round yet")]
        public static partial void DrainedNoRound(ILogger logger, string game, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: drain done with {Room} round #{Gn} still {Status} under lease epoch {Epoch}: whoever drives next finishes it by its rules — a close no driver was present for is refunded, a closed round settled")]
        public static partial void DrainedLive(ILogger logger, string game, string room, long gn, XocDiaRoundStatus status, long epoch);

        [LoggerMessage(Level = LogLevel.Error, Message = "{Game}: drain done, lease epoch {Epoch}; how the rooms were left could not be read: {Reason}; the drain last read {LastRead}")]
        public static partial void DrainedUnread(ILogger logger, string game, long epoch, string reason, string lastRead);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string game, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "{Game}: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, string game, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "{Game} {Room}: the room's step could not reach the database: {Reason}; {HeldBack} more since the last line; the other rooms go on")]
        public static partial void RoomUnavailable(ILogger logger, string game, string room, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "{Game} {Room}: the room's step failed; {HeldBack} more since the last line; the other rooms go on")]
        public static partial void RoomFailed(ILogger logger, Exception exception, string game, string room, long heldBack);
    }
}
