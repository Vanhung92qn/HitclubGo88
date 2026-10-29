using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Drives Lô Đề (gid 302) from the host that holds game 302's lease (docs/THIET-KE-LO-DE.md §5.2). Every host runs one; one
/// holds the lease and drives. A turn reads the game's draws still to end, with the database's clock, and takes the steps
/// that are due — each a transition the database applies only from the status it expects, at its time on its own clock,
/// for the lease's epoch (<see cref="LoDeDrawStore"/>):
/// <list type="bullet">
/// <item><b>Close</b> a draw at its cutoff (15 minutes before its station draws): its tickets frozen, no sheet yet.</item>
/// <item><b>Open</b> the week's draws: every station's draw of today and the next seven days, as the stations' calendar has them
///   (game.lode_station), each on sale from its opening until its cutoff (<see cref="LoDeClassicOptions.DaysAhead"/>).</item>
/// <item><b>Read the results</b> of a region whose draw time has come and that has a closed draw without its sheet, or — the
///   game open — a station of its day without its sheet kept, drawn on or not (the results calendar shows them all): both sources
///   (<see cref="ILoDeSheetSources"/>), every <see cref="LoDeClassicOptions.ReadEvery"/> in the reading window, every
///   <see cref="LoDeClassicOptions.ReadLaterEvery"/> after it. A station's sheet is KEPT (game.lode_sheet, for good) only
///   when the two show it whole and the same (<see cref="SheetAgreement"/>); a draw's sheet is always the kept one.</item>
/// <item><b>Settle</b> a closed draw that has its sheet.</item>
/// <item><b>Void</b> and refund a closed draw <see cref="LoDeClassicOptions.VoidAfter"/> after its draw time with no sheet kept —
///   sources that never agreed, a station that did not draw. Never one whose sheet is kept.</item>
/// </list>
/// The readings come last in a turn, each bounded (<see cref="LoDeSheetSources.Timeout"/>): a source slow to answer delays no
/// close, settlement or void.
/// Two sources that differ on a number are never settled on, nor is one taken over the other (CLAUDE.md rule 16): said, and
/// read again until they agree or the draw is voided. 302 has no lever (§11): its results are the state's.
/// </summary>
/// <remarks>
/// The lease, its keeper on its own clock, the self-fence and the drain's hand-over are Lô Đề Nhanh's driver's
/// (<see cref="SieuToc.LoDeSieuTocDriver"/>, itself Tài Xỉu's <see cref="RoundDriver"/>), unchanged in what they do.
/// </remarks>
internal sealed partial class LoDeClassicDriver : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    public static readonly TimeSpan HandOverWait = RoundDriver.HandOverWait;

    /// <summary>The stations' calendar is read again this often: it changes with the lottery, seldom.</summary>
    public static readonly TimeSpan StationsEvery = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan HandOverPoll = TimeSpan.FromMilliseconds(200);
    internal static readonly TimeSpan DisposalWait = RoundDriver.DisposalWait;
    private static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan SettleBackoff = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan PausedPoll = RoundDriver.PausedPoll;

    private readonly LoDeDrawStore _store;
    private readonly LoDeClassicStore _classic;
    private readonly ILoDeSheetSources _sources;
    private readonly IGameSwitches? _switches;
    private readonly LoDeClassicOptions _options;
    private readonly BusinessCalendar _calendar;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _host;
    private readonly LeaseTiming _timing;
    private readonly Guid _holder = Guid.NewGuid();
    private readonly CancellationTokenSource _stopSteps = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;

    // The step loop's alone (the drain steps only after that loop has ended), as Lô Đề Nhanh's.
    // Draws known to exist or to be past their sale — never asked to open again this run.
    private readonly HashSet<(string Station, string Key)> _known = [];

    // When each region's sources may be read again (the database's clock).
    private readonly Dictionary<Region, DateTimeOffset> _readAt = [];

    // The station days whose sheet is kept already: not offered again.
    private readonly HashSet<(string Station, DateOnly Day)> _kept = [];

    // The names a source showed on a day that no station of the calendar draws under: each said once.
    private readonly HashSet<(LoDeResultSource Source, string Name, DateOnly Day)> _unlisted = [];

    // When each closed draw whose settlement failed may be asked again (host timestamps).
    private readonly Dictionary<long, long> _settleAgainAt = [];
    private (DateTimeOffset At, IReadOnlyList<LoDeStation> Stations)? _stations;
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

    public LoDeClassicDriver(
        LoDeDrawStore store,
        LoDeClassicStore classic,
        ILoDeSheetSources sources,
        IGameSwitches switches,
        LoDeClassicOptions options,
        BusinessCalendar calendar,
        TimeProvider time,
        ILogger<LoDeClassicDriver> logger)
        : this(store, classic, sources, options, calendar, time, logger, Environment.MachineName, LeaseTiming.Production,
            switches ?? throw new ArgumentNullException(nameof(switches)))
    {
    }

    /// <param name="switches">Where the game's switch is read, to tell "closed by its switch" from the other refusals; null in tests.</param>
    internal LoDeClassicDriver(
        LoDeDrawStore store,
        LoDeClassicStore classic,
        ILoDeSheetSources sources,
        LoDeClassicOptions options,
        BusinessCalendar calendar,
        TimeProvider time,
        ILogger logger,
        string host,
        LeaseTiming timing,
        IGameSwitches? switches = null)
    {
        _store = store;
        _classic = classic;
        _sources = sources;
        _switches = switches;
        _options = options;
        _calendar = calendar;
        _time = time;
        _logger = logger;
        _host = host;
        _timing = timing;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    private static short GameId => LoDeClassicOptions.GameId;

    /// <summary>The lease this driver holds now; null when another host drives, or before it took one.</summary>
    public LoDeLease? Lease => Volatile.Read(ref _lease);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stopSteps = _stopSteps.Token;
        _drive = DriveAsync(stopSteps);
        _keep = KeepAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Lô Đề's draw driver", stopSteps, _drive, _keep);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) stops the driver and hands its lease over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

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

    /// <summary>One turn: take the lease when this host has none, else the steps that are due; how long until the next turn.</summary>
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
    /// Every due step, on the database's clock as the read of the draws saw it; how long until the next is due: the closes,
    /// the week's openings, the readings of the regions that wait for results, the settlements, the voids — a step that fails
    /// leaves the others to go on.
    /// </summary>
    private async Task<TimeSpan> StepAsync(LoDeLease lease, CancellationToken stop)
    {
        var live = await _store.ReadLiveDrawsAsync(GameId, stop);
        var now = live.Now;
        var stations = await StationsAsync(now, stop);
        var wait = _timing.Renew;

        foreach (var open in live.Draws.Where(draw => draw.Status == LoDeDrawStatus.Open))
        {
            wait = Min(wait, now < open.ClosesAt ? open.ClosesAt - now : await GuardedAsync(open.Stream, () => CloseAsync(lease, open, stop), stop));
        }

        wait = Min(wait, await GuardedAsync("the week's draws", () => OpenWeekAsync(lease, stations, live, now, stop), stop));

        var written = new HashSet<long>();
        var waiting = live.Draws.Where(draw => draw.Status == LoDeDrawStatus.Closed && draw.Sheet is null && now >= draw.SettlesAt).ToList();
        if (waiting.Count > 0)
        {
            wait = Min(wait, await GuardedAsync("the kept sheets", () => WriteKeptAsync(lease, waiting, written, stop), stop));
        }

        foreach (var gone in _settleAgainAt.Keys.Where(id => !live.Draws.Any(draw => draw.Id == id && draw.Status == LoDeDrawStatus.Closed)).ToList())
        {
            _settleAgainAt.Remove(gone);
        }

        foreach (var closed in live.Draws.Where(draw => draw.Status == LoDeDrawStatus.Closed && draw.Sheet is not null))
        {
            wait = Min(wait, await SettleAsync(lease, closed, stop));
        }

        var voided = new HashSet<long>();
        foreach (var stale in waiting.Where(draw => !written.Contains(draw.Id) && now >= draw.SettlesAt + _options.VoidAfter))
        {
            wait = Min(wait, await GuardedAsync(stale.Stream, () => VoidAsync(lease, stale, voided, stop), stop));
        }

        // Last: the sources, over the network (review of step 5b, HIGH). A region is read for its draws waiting for a sheet, and,
        // the game open, on its own from its draw time until every station of its day has its sheet kept: the results calendar
        // shows every station, drawn on or not (owner, 2026-10-29 — the South and Central had no draw on 302's first day). A
        // game closed by its switch reads only for the draws it still has in play.
        var unread = waiting.Where(draw => !written.Contains(draw.Id) && !voided.Contains(draw.Id)).ToList();
        var today = _calendar.BusinessDayOf(now);
        var drawnToday = Enum.GetValues<Region>().Where(region => now >= _options.DrawTimeOf(region, today, _calendar)
            && stations.Any(station => station.Region == region && station.DrawsOn(today) && !_kept.Contains((station.Code, today)))).ToList();
        if (drawnToday.Count > 0 && await IsPausedAsync(stop))
        {
            drawnToday.Clear();
        }

        foreach (var region in unread.Select(draw => draw.Region).Concat(drawnToday).Distinct().ToList())
        {
            var ofRegion = unread.Where(draw => draw.Region == region).ToList();
            wait = Min(wait, await GuardedAsync($"the {region}'s results", () => ReadResultsAsync(lease, region, ofRegion, stations, now, written, stop), stop));
        }

        return written.Count > 0 ? Recheck : wait;
    }

    private async Task<IReadOnlyList<LoDeStation>> StationsAsync(DateTimeOffset now, CancellationToken stop)
    {
        if (_stations is { } known && now - known.At < StationsEvery && now >= known.At)
        {
            return known.Stations;
        }

        var stations = await _classic.ReadStationsAsync(stop);
        _stations = (now, stations);
        return stations;
    }

    private async Task<TimeSpan> GuardedAsync(string what, Func<Task<TimeSpan>> step, CancellationToken stop)
    {
        try
        {
            return await step();
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.StepFailed(_logger, ex, what, heldBack);
            }

            return AfterFailure;
        }
    }

    /// <summary>A draw closed at its cutoff: its tickets frozen, its sheet still to come from the sources.</summary>
    private async Task<TimeSpan> CloseAsync(LoDeLease lease, LoDeDrawRecord open, CancellationToken stop)
    {
        if (!await _store.CloseAsync(lease, open.Id, chooser: null, stop))
        {
            return Recheck;
        }

        Log.Closed(_logger, open.Stream, open.DrawKey);
        return TimeSpan.Zero;
    }

    /// <summary>
    /// Every station's draw of today and the next <see cref="LoDeClassicOptions.DaysAhead"/> − 1 days that the database has not
    /// got, opened now: a draw whose cutoff passed is not (its day's sale is over). Refused because the game is closed by its
    /// switch, asked again every <see cref="PausedPoll"/>; refused while the draw is there already, ended, never asked again
    /// this run; refused otherwise — this host's lease lapsed for that instant — asked again at the next turn (review of step
    /// 5b, MEDIUM: such a refusal was taken for "there already", and its station day never opened that run).
    /// </summary>
    private async Task<TimeSpan> OpenWeekAsync(LoDeLease lease, IReadOnlyList<LoDeStation> stations, LoDeLiveDraws live, DateTimeOffset now, CancellationToken stop)
    {
        var today = _calendar.BusinessDayOf(now);
        var existing = live.Draws.Select(draw => (draw.Stream, draw.DrawKey)).ToHashSet();
        _known.RemoveWhere(known => string.CompareOrdinal(known.Key, LoDeClassicOptions.KeyOf(today)) < 0);
        for (var day = today; day < today.AddDays(_options.DaysAhead); day = day.AddDays(1))
        {
            foreach (var station in stations.Where(station => station.DrawsOn(day)))
            {
                var key = (station.Code, LoDeClassicOptions.KeyOf(day));
                if (existing.Contains(key) || _known.Contains(key))
                {
                    continue;
                }

                var plan = _options.PlanOf(station, day, now, _calendar);
                if (now >= plan.ClosesAt)
                {
                    _known.Add(key);
                    continue;
                }

                if (await _store.OpenAsync(lease, plan, stop) is { } opened)
                {
                    if (Interlocked.Exchange(ref _paused, 0) == 1)
                    {
                        Log.GoesOn(_logger, station.Code, opened.DrawKey);
                    }

                    Log.Opened(_logger, station.Code, opened.DrawKey, opened.Id);
                    continue;
                }

                if (await IsPausedAsync(stop))
                {
                    return PausedPoll;
                }

                if (await _store.ReadDrawAsync(GameId, station.Code, key.Item2, stop) is not null)
                {
                    _known.Add(key);
                }
                else if (_failures.TryWrite(out var heldBack))
                {
                    Log.OpenRefused(_logger, station.Code, key.Item2, heldBack);
                }
            }
        }

        // The next opening is the day after the week's last: at the turn of the business day.
        return _calendar.StartOf(today.AddDays(1)) - now;
    }

    /// <summary>
    /// Each waiting draw whose station's sheet of its day is kept already — by an earlier reading, or confirmed by hand —
    /// written that sheet, whether or not the sources are read this turn: one read a day of them.
    /// </summary>
    private async Task<TimeSpan> WriteKeptAsync(LoDeLease lease, IReadOnlyList<LoDeDrawRecord> waiting, HashSet<long> written, CancellationToken stop)
    {
        foreach (var day in waiting.Select(draw => draw.BusinessDay).Distinct().ToList())
        {
            var kept = (await _classic.ReadSheetsOfDayAsync(day, stop)).ToDictionary(sheet => sheet.Station, StringComparer.Ordinal);
            foreach (var draw in waiting.Where(draw => draw.BusinessDay == day))
            {
                if (kept.TryGetValue(draw.Stream, out var sheet))
                {
                    await WriteAsync(lease, draw, sheet, written, stop);
                }
            }
        }

        return TimeSpan.MaxValue;
    }

    /// <summary>
    /// The results of <paramref name="region"/> for its draws waiting for a sheet, when its sources' time to be read has come: both
    /// read; every station's sheet the two agree on kept (the waiting ones and any other of the pages' days — the results
    /// calendar shows them); each waiting draw's sheet written from its kept one. A sheet the two differ on is said, never kept;
    /// one the two agree on that differs from the one kept before is said loudly, and the kept one stands.
    /// </summary>
    private async Task<TimeSpan> ReadResultsAsync(
        LoDeLease lease, Region region, IReadOnlyList<LoDeDrawRecord> draws, IReadOnlyList<LoDeStation> stations, DateTimeOffset now, HashSet<long> written, CancellationToken stop)
    {
        if (_readAt.TryGetValue(region, out var at) && now < at)
        {
            return at - now;
        }

        var drawsAt = _options.DrawTimeOf(region, _calendar.BusinessDayOf(now), _calendar);
        var next = now >= drawsAt && now < drawsAt + _options.ReadingWindow ? _options.ReadEvery : _options.ReadLaterEvery;
        _readAt[region] = now + next;

        var xskt = await _sources.ReadAsync(LoDeResultSource.Xskt, region, stop);
        var minhNgoc = await _sources.ReadAsync(LoDeResultSource.MinhNgoc, region, stop);
        if (xskt is null || minhNgoc is null)
        {
            return next;
        }

        var ofRegion = stations.Where(station => station.Region == region).ToList();
        SayUnlisted(LoDeResultSource.Xskt, xskt, ofRegion);
        SayUnlisted(LoDeResultSource.MinhNgoc, minhNgoc, ofRegion);
        var days = xskt.Sheets.Select(sheet => sheet.Day).Concat(draws.Select(draw => draw.BusinessDay)).Distinct().ToList();
        var keptNow = new Dictionary<(string Station, DateOnly Day), LoDeKeptSheet>();
        foreach (var day in days)
        {
            foreach (var station in ofRegion.Where(station => station.DrawsOn(day) && !_kept.Contains((station.Code, day))))
            {
                var agreement = SheetAgreement.Of(station, day, xskt, minhNgoc);
                if (agreement.Kind == AgreementKind.Differ)
                {
                    Log.Differ(_logger, station.Code, day);
                    continue;
                }

                if (agreement is not { Kind: AgreementKind.Agreed, Sheet: { } sheet })
                {
                    continue;
                }

                try
                {
                    keptNow[(station.Code, day)] = await _classic.KeepSheetAsync(station.Code, station.Region, day, sheet, LoDeSheetSource.Sources, stop);
                    Log.Kept(_logger, station.Code, day);
                }
                catch (LoDeSheetMismatchException ex)
                {
                    // Kept before, and the two now agree on another: draws may be settled on the kept one, which stands. The
                    // region's other station days go on.
                    Log.KeptDiffers(_logger, ex, station.Code, day);
                }

                _kept.Add((station.Code, day));
            }
        }

        foreach (var draw in draws)
        {
            if (keptNow.TryGetValue((draw.Stream, draw.BusinessDay), out var kept))
            {
                await WriteAsync(lease, draw, kept, written, stop);
            }
        }

        return next;
    }

    /// <summary>
    /// Each sheet <paramref name="source"/> shows that no station of the calendar draws on its day under that name, said once: a
    /// station the lottery added or moved, or a name the source changed — the calendar's draw of it is never settled (§5.2).
    /// </summary>
    private void SayUnlisted(LoDeResultSource source, SourceReading reading, IReadOnlyList<LoDeStation> ofRegion)
    {
        foreach (var sheet in reading.Sheets)
        {
            var name = SheetAgreement.Normalized(sheet.Station);
            if (!ofRegion.Any(station => station.DrawsOn(sheet.Day) && SheetAgreement.Normalized(SheetAgreement.NameOf(station, source)) == name)
                && _unlisted.Add((source, sheet.Station, sheet.Day)))
            {
                Log.Unlisted(_logger, source, sheet.Station, sheet.Day);
            }
        }
    }

    private async Task WriteAsync(LoDeLease lease, LoDeDrawRecord draw, LoDeKeptSheet kept, HashSet<long> written, CancellationToken stop)
    {
        if (await _store.WriteSheetAsync(lease, draw.Id, kept.Sheet, kept.From, stop))
        {
            written.Add(draw.Id);
            Log.SheetWritten(_logger, draw.Stream, draw.DrawKey);
        }
    }

    private async Task<TimeSpan> SettleAsync(LoDeLease lease, LoDeDrawRecord draw, CancellationToken stop)
    {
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
    /// A closed draw with no sheet a day after its time: voided and refunded — never when its station's sheet of its day is kept
    /// by now (the store refuses it, and the next turn writes that sheet).
    /// </summary>
    private async Task<TimeSpan> VoidAsync(LoDeLease lease, LoDeDrawRecord draw, HashSet<long> voided, CancellationToken stop)
    {
        if (!await _store.VoidAsync(lease, draw.Id, stop))
        {
            return Recheck;
        }

        voided.Add(draw.Id);
        Log.Voided(_logger, draw.Stream, draw.DrawKey, _options.VoidAfter);
        return TimeSpan.MaxValue;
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: this host ({Host}) drives the draws now (lease epoch {Epoch})")]
        public static partial void Acquired(ILogger logger, long epoch, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: lease epoch {Epoch} was taken by another host; this one stops driving")]
        public static partial void Lost(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: lease epoch {Epoch} handed over to another host")]
        public static partial void HandedOver(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: lease epoch {Epoch} not renewed for {SelfFence}; this host takes no step until a renewal succeeds")]
        public static partial void Lapsed(ILogger logger, long epoch, TimeSpan selfFence);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: lease epoch {Epoch} renewed again; this host goes on driving")]
        public static partial void Resumed(ILogger logger, long epoch);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: nobody took lease epoch {Epoch} within {Wait}; the draws stay as they are, for the host that takes the lease next")]
        public static partial void NoSuccessor(ILogger logger, long epoch, TimeSpan wait);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Lô Đề: station {Station} opened draw {DrawKey} (id {DrawId})")]
        public static partial void Opened(ILogger logger, string station, string drawKey, long drawId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: the opening of station {Station}'s draw {DrawKey} was refused, the game open and no such draw there (this host's lease lapsed for that instant?); it is asked again at the next turn; {HeldBack} more since the last line")]
        public static partial void OpenRefused(ILogger logger, string station, string drawKey, long heldBack);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: station {Station} closed draw {DrawKey} at its cutoff")]
        public static partial void Closed(ILogger logger, string station, string drawKey);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: the two sources agree on station {Station}'s sheet of {Day:yyyy-MM-dd}; kept")]
        public static partial void Kept(ILogger logger, string station, DateOnly day);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: the two sources DIFFER on station {Station}'s sheet of {Day:yyyy-MM-dd}; nothing is kept or settled, and both are read again")]
        public static partial void Differ(ILogger logger, string station, DateOnly day);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề: the two sources now agree on a sheet of station {Station}'s {Day:yyyy-MM-dd} that is NOT the one kept; the kept one stands (draws may be settled on it) — look at game.lode_sheet and at the sources")]
        public static partial void KeptDiffers(ILogger logger, Exception exception, string station, DateOnly day);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: {Source} shows a sheet of \"{Name}\" on {Day:yyyy-MM-dd}, and no station of game.lode_station draws then under that name; that day's draw of the station meant is never settled — look at the calendar")]
        public static partial void Unlisted(ILogger logger, LoDeResultSource source, string name, DateOnly day);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: station {Station}'s draw {DrawKey} has its sheet")]
        public static partial void SheetWritten(ILogger logger, string station, string drawKey);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: station {Station} settled draw {DrawKey}")]
        public static partial void Settled(ILogger logger, string station, string drawKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: station {Station}'s draw {DrawKey} voided and refunded: no sheet the two sources agree on {After} after its time")]
        public static partial void Voided(ILogger logger, string station, string drawKey, TimeSpan after);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: paused — the game's switch was closed by {By} at {At:o} ({Note}); no draw is opened until it is opened again, and this host asks every {Poll}")]
        public static partial void Paused(ILogger logger, string by, DateTimeOffset at, string note, TimeSpan poll);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề: game {GameId} has no row in game.game_switch, so the database opens no draw for it; migration V130 inserts that row")]
        public static partial void NoSwitch(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề: the game's switch is open again; station {Station} goes on with draw {DrawKey}")]
        public static partial void GoesOn(ILogger logger, string station, string drawKey);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề: station {Station} could not settle draw {DrawKey}; it is asked again in {Backoff}, under the same key, and the game goes on; {HeldBack} more since the last line")]
        public static partial void SettlementFailed(ILogger logger, Exception exception, string station, string drawKey, TimeSpan backoff, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề: {What} failed; the other steps go on, and it is asked again in a few seconds; {HeldBack} more since the last line")]
        public static partial void StepFailed(ILogger logger, Exception exception, string what, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: the driver's turn could not reach the database: {Reason}; {HeldBack} more since the last line")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề: the driver's turn failed; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);
    }
}
