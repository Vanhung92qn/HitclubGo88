using System.Collections.Concurrent;
using Games.TrenDuoi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Slots.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.TrenDuoi.Bots;

/// <summary>A bot's pace, and how many bots play at once: the owner's numbers by default, a test's faster ones.</summary>
internal sealed record TrenDuoiBotTimings(TimeSpan LeastThink, TimeSpan MostThink, int MostAtOnce)
{
    public static readonly TrenDuoiBotTimings Default = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6), 6);
}

/// <summary>
/// Trên Dưới's bots (docs/THIET-KE-TREN-DUOI.md §16): once a second, each stake may get a session by a bot of the card reserve, as
/// often as <see cref="TrenDuoiBotPlan"/> says for the hour, so that each jackpot grows by the share every session gives it; and
/// each of the admin's pop orders gets a bot's session that collects three aces. A bot's session is a player's
/// (<see cref="TrenDuoiSessionStore"/>): every move its own ledger transaction, refused when the game is closed or the bot cannot
/// pay. One host drives the bots of a database: the one that holds their advisory lock.
/// </summary>
/// <remarks>
/// Levers like the others: nothing plays while public sign-up is open (the lab gate), nor while the switch is off. A move whose
/// outcome is not known is read back from the session's row, never asked again under another key (CLAUDE.md rule 10); a session
/// a bot leaves (a host stopping, a fault) is the sweep's like any player's: the game guesses for it when its time runs out.
/// </remarks>
/// <param name="lockSource">A source WITHOUT pooling, for the lock's session alone: closing its connection always ends the
/// session, so a lock is never left behind in a pool.</param>
internal sealed partial class TrenDuoiBotDriver(
    TrenDuoiSessionStore store,
    ICardBotReserve reserve,
    NpgsqlDataSource dataSource,
    NpgsqlDataSource lockSource,
    BusinessCalendar calendar,
    TimeProvider time,
    IRandomSource random,
    IConfiguration configuration,
    ILogger<TrenDuoiBotDriver> logger,
    TrenDuoiBotTimings? timings = null,
    IReadOnlyList<TrenDuoiBotPool>? plan = null) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>How often the switch is read: turning bots on or off takes this long at most.</summary>
    private static readonly TimeSpan SwitchEvery = TimeSpan.FromSeconds(30);

    /// <summary>How often the admin's pop orders are read.</summary>
    private static readonly TimeSpan OrdersEvery = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan ReserveEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LockEvery = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PlanEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MostElapsed = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SummaryEvery = TimeSpan.FromMinutes(10);

    /// <summary>What a bot leaving at a host's stop has to stop its session: past it, the sweep has it.</summary>
    private static readonly TimeSpan LeaveWithin = TimeSpan.FromSeconds(3);

    /// <summary>A pop session's guesses at most: three aces take three, an ace first card fewer; a lever read that failed, more.</summary>
    private const int MostPopGuesses = 8;

    private const int PerMillion = 1_000_000;

    /// <summary>The bots' lock, a database's: "TRENDUOI" in ASCII.</summary>
    private const long LockKey = 0x5452_454E_4455_4F49;

    private const string StillHeld =
        """
        SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_locks AS l
                        WHERE l.locktype = 'advisory' AND l.pid = pg_catalog.pg_backend_pid() AND l.granted AND l.objsubid = 1
                          AND ((l.classid::bigint << 32) | l.objid::bigint) = $1)
        """;

    private readonly TrenDuoiBotTimings _timings = timings ?? TrenDuoiBotTimings.Default;
    private readonly ConcurrentDictionary<long, Task> _playing = new();
    private readonly ConcurrentDictionary<long, byte> _popping = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private IReadOnlyList<TrenDuoiBotPool> _pools = plan ?? [];
    private DateTimeOffset? _planAt;
    private readonly HashSet<long> _unplanned = [];
    private bool _enabled;
    private DateTimeOffset? _enabledAt;
    private List<CardBotRow> _bots = [];
    private DateTimeOffset? _botsAt;
    private List<(long Id, long Stake)> _orders = [];
    private DateTimeOffset? _ordersAt;

    /// <summary>The orders a session of this host took, or found gone, since the orders were last read: none is tried twice.</summary>
    private readonly HashSet<long> _ordersDone = [];
    private NpgsqlConnection? _lock;
    private DateTimeOffset? _lockAt;
    private DateTimeOffset? _lastTick;
    private DateTimeOffset? _summaryAt;
    private long _sessions;
    private long _pops;
    private int _disposed;

    /// <summary>Whether this host drives the bots now.</summary>
    public bool HoldsTheLock => _lock is not null;

    /// <summary>Done when every bot's session started so far is over: a test's way to wait for them.</summary>
    public Task WhenIdleAsync() => Task.WhenAll(_playing.Values);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await TickAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    Log.TickFailed(logger, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: no new session starts; the ones in play stop if they can (LeaveAsync).
        }
        finally
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
            await WhenIdleAsync().ConfigureAwait(false);
            await ReleaseAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        await _stopping.CancelAsync().ConfigureAwait(false);
        await WhenIdleAsync().ConfigureAwait(false);
        await ReleaseAsync().ConfigureAwait(false);
        Dispose();
    }

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_lock is { } held)
        {
            _lock = null;
            held.Dispose();
        }

        _stopping.Dispose();
        base.Dispose();
    }

    /// <summary>One tick: the bots' sessions that start this second, pop orders' first. Returns how many started.</summary>
    public async Task<int> TickAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var elapsed = _lastTick is { } last ? now - last : Tick;
        _lastTick = now;
        if (_stopping.IsCancellationRequested || !IdentityOptions.RegistrationClosed(configuration)
            || !await EnabledAsync(now, cancellationToken).ConfigureAwait(false))
        {
            await ReleaseAsync().ConfigureAwait(false);
            return 0;
        }

        if (!await HoldAsync(now, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        var started = 0;
        foreach (var (id, stake) in await OrdersAsync(now, cancellationToken).ConfigureAwait(false))
        {
            bool done;
            lock (_gate)
            {
                done = _ordersDone.Contains(id);
            }

            if (!done && !_popping.ContainsKey(id) && await StartAsync(stake, id, now, cancellationToken).ConfigureAwait(false))
            {
                started++;
            }
        }

        var fullness = BotAudience.OfDay(now, calendar.TimeZone);
        var seconds = Math.Clamp(elapsed.TotalSeconds, 0, MostElapsed.TotalSeconds);
        foreach (var pool in await PoolsAsync(now, cancellationToken).ConfigureAwait(false))
        {
            var chance = (int)Math.Round(PerMillion * fullness * seconds / pool.PeakEvery.TotalSeconds);
            if (Next(PerMillion) < chance && await StartAsync(pool.Stake, null, now, cancellationToken).ConfigureAwait(false))
            {
                started++;
            }
        }

        if (_summaryAt is not { } summary || now - summary >= SummaryEvery)
        {
            _summaryAt = now;
            var sessions = Interlocked.Read(ref _sessions);
            var pops = Interlocked.Read(ref _pops);
            Log.Summary(logger, sessions, pops);
        }

        return started;
    }

    /// <summary>
    /// A bot of the reserve that is not playing and can pay the stake starts a session of its own, in the background. A pop
    /// order's session starts whatever the number of bots playing; another waits for one of them to end.
    /// </summary>
    private async Task<bool> StartAsync(long stake, long? popOrder, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (popOrder is null && _playing.Count >= _timings.MostAtOnce)
        {
            return false;
        }

        var bots = await BotsAsync(now, cancellationToken).ConfigureAwait(false);
        CardBotRow bot;
        lock (_gate)
        {
            var able = bots.Where(row => row.Balance >= stake && !_playing.ContainsKey(row.PlayerId)).ToList();
            if (able.Count == 0)
            {
                return false;
            }

            bot = able[Next(able.Count)];
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_playing.TryAdd(bot.PlayerId, done.Task))
        {
            return false;
        }

        if (popOrder is { } order && !_popping.TryAdd(order, 0))
        {
            _playing.TryRemove(bot.PlayerId, out _);
            done.TrySetResult();
            return false;
        }

        var stopping = _stopping.Token;
        _ = Task.Run(
            async () =>
            {
                try
                {
                    await PlayAsync(bot, stake, popOrder, stopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    // The host stopped while the session opened: it is one session or none, and the sweep has it if one.
                    Forget(bot);
                }
                catch (Exception ex)
                {
                    // Whatever the fault, the balance as remembered is no longer known (CLAUDE.md rule 12): read it again.
                    Forget(bot);
                    Log.PlayFailed(logger, bot.PlayerId, stake, ex);
                }
                finally
                {
                    _playing.TryRemove(bot.PlayerId, out _);
                    if (popOrder is { } taken)
                    {
                        lock (_gate)
                        {
                            _ordersDone.Add(taken);
                        }

                        _popping.TryRemove(taken, out _);
                    }

                    done.TrySetResult();
                }
            },
            CancellationToken.None);
        return true;
    }

    /// <summary>One bot's session, from its bet to its stop or its loss.</summary>
    private async Task PlayAsync(CardBotRow bot, long stake, long? popOrder, CancellationToken stopping)
    {
        var watch = Guid.NewGuid();
        var open = await store.OpenAsync(bot.PlayerId, bot.LoginId, stake, watch, stopping, popOrder).ConfigureAwait(false);
        if (open.Session is not { } opened)
        {
            Refused(open.Refusal, bot, stake, popOrder);
            return;
        }

        Interlocked.Increment(ref _sessions);
        DateTimeOffset? readAt;
        lock (_gate)
        {
            readAt = _botsAt;
        }

        var play = new Play(opened.SessionId, bot.PlayerId, watch, new Card(opened.Card), opened.Stake) { Moved = -stake, ReserveReadAt = readAt };
        var goal = popOrder is null ? TrenDuoiBotPlan.Goal(stake, LockedRandom.Of(this)) : null;
        try
        {
            while (true)
            {
                await Task.Delay(Think(), time, stopping).ConfigureAwait(false);
                var stops = goal is not null
                    ? TrenDuoiBotPlan.Stops(play.Step, play.Credit, goal)
                    : play.Step >= 1 && (play.Popped || play.Step >= MostPopGuesses);
                if (stops)
                {
                    await StopAsync(play, stopping).ConfigureAwait(false);
                    Remember(bot, play);
                    return;
                }

                var direction = goal is not null ? TrenDuoiBotPlan.Choose(play.Current, LockedRandom.Of(this)) : BotPop.Collecting(play.Current);
                var guess = await store.GuessAsync(play.SessionId, play.PlayerId, watch, direction, play.Step, stopping).ConfigureAwait(false);
                if (guess.Step is { } step)
                {
                    play.Step = step.Number;
                    play.Current = new Card(step.Card);
                    play.Credit = step.Credit;
                    if (step.Jackpot is { } won)
                    {
                        play.Popped = true;
                        play.Moved += won;
                        Interlocked.Increment(ref _pops);
                        Log.Popped(logger, stake, bot.PlayerId, play.SessionId, won);
                    }

                    if (step.Lost)
                    {
                        Remember(bot, play);
                        return;
                    }

                    // A pop session whose collecting guess showed no ace (a lever that could not be read shows the stored card):
                    // the order cannot be carried out by this session; it stops while it holds something. The board says so.
                    if (step.AtCeiling || (goal is null && !play.Popped && !play.Current.IsAce))
                    {
                        await StopAsync(play, stopping).ConfigureAwait(false);
                        Remember(bot, play);
                        return;
                    }

                    continue;
                }

                switch (guess.Unserved)
                {
                    case TrenDuoiUnserved.Repeated:
                        // Within the quiet time of the last step: think again.
                        continue;
                    case TrenDuoiUnserved.AtCeiling:
                        await StopAsync(play, stopping).ConfigureAwait(false);
                        Remember(bot, play);
                        return;
                    default:
                        // Stale (the sweep or another host moved it) or a guess refused: the row says where it stands. What
                        // the bot holds is no longer what it saw: read again with the reserve.
                        play.Known = false;
                        if (!await ReadBackAsync(play, stopping).ConfigureAwait(false))
                        {
                            Forget(bot);
                            return;
                        }

                        // A pop session that lost sight of a step does not know whether it popped: it stops rather than guess on.
                        if (goal is null && play.Step >= 1)
                        {
                            await StopAsync(play, stopping).ConfigureAwait(false);
                            Forget(bot);
                            return;
                        }

                        continue;
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            await LeaveAsync(play).ConfigureAwait(false);
            Forget(bot);
        }
    }

    /// <summary>The stop: the credit paid. A stale stop reads the row back and stops from where it stands, once.</summary>
    private async Task StopAsync(Play play, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var stop = await store.StopAsync(play.SessionId, play.PlayerId, play.Watch, play.Step, cancellationToken).ConfigureAwait(false);
            if (stop.Paid is { } paid)
            {
                play.Moved += paid;
                return;
            }

            play.Known = false;
            if (stop.Unserved != TrenDuoiUnserved.Stale || !await ReadBackAsync(play, cancellationToken).ConfigureAwait(false) || play.Step == 0)
            {
                return;
            }
        }
    }

    /// <summary>
    /// The bot's balance as its session moved it — its stake out, its stop and its jackpot in — or, when the bot does not know all
    /// it moved (a stale answer, a session it lost sight of), forgotten until the reserve is read again (CLAUDE.md rule 12).
    /// </summary>
    private void Remember(CardBotRow bot, Play play)
    {
        lock (_gate)
        {
            // The reserve read again while the session played already holds its moves, or some of them: read it once more.
            if (!play.Known || _botsAt != play.ReserveReadAt)
            {
                _bots.RemoveAll(row => row.PlayerId == bot.PlayerId);
                return;
            }

            var index = _bots.FindIndex(row => row.PlayerId == bot.PlayerId);
            if (index >= 0)
            {
                _bots[index] = _bots[index] with { Balance = _bots[index].Balance + play.Moved };
            }
        }
    }

    /// <summary>A host stopping: the bot stops its session if it can, within a few seconds; otherwise the sweep has it.</summary>
    private async Task LeaveAsync(Play play)
    {
        if (play.Step == 0)
        {
            return;
        }

        using var within = new CancellationTokenSource(LeaveWithin, time);
        try
        {
            await StopAsync(play, within.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.LeftOpen(logger, play.SessionId, ex);
        }
    }

    /// <summary>Where the session stands, from its row (it says whether a move applied): false when it is over.</summary>
    private async Task<bool> ReadBackAsync(Play play, CancellationToken cancellationToken)
    {
        if (await store.ClaimAsync(play.PlayerId, play.Watch, cancellationToken).ConfigureAwait(false) is not { } view || view.SessionId != play.SessionId)
        {
            return false;
        }

        play.Step = view.Step;
        play.Credit = view.Credit;
        play.Current = new Card(view.Cards[^1]);
        return true;
    }

    private void Refused(TrenDuoiOpenRefusal refusal, CardBotRow bot, long stake, long? popOrder)
    {
        switch (refusal)
        {
            case TrenDuoiOpenRefusal.InsufficientFunds:
            case TrenDuoiOpenRefusal.SessionEnded:
            case TrenDuoiOpenRefusal.AlreadyOpen:
                // A minute-old row of the reserve: the bot sits out until the next read.
                Forget(bot);
                break;
            case TrenDuoiOpenRefusal.Closed:
                break;
            case TrenDuoiOpenRefusal.PopOrderGone:
                // Cancelled, or taken by another host in the instant both drove: the next read of the orders tells.
                Log.PopOrderGone(logger, popOrder ?? 0, stake);
                break;
            default:
                // The driver and the store disagree, or the bot is no bot: nothing was written, and it is a fault to see.
                Log.OpenRefused(logger, stake, bot.PlayerId, refusal);
                break;
        }
    }

    private void Forget(CardBotRow bot)
    {
        lock (_gate)
        {
            _bots.RemoveAll(row => row.PlayerId == bot.PlayerId);
        }
    }

    private TimeSpan Think()
    {
        var least = _timings.LeastThink > store.Options.Quiet ? _timings.LeastThink : store.Options.Quiet + TimeSpan.FromMilliseconds(100);
        var span = Math.Max(0, (int)(_timings.MostThink - least).TotalMilliseconds);
        return least + TimeSpan.FromMilliseconds(Next(span + 1));
    }

    private int Next(int exclusiveMax)
    {
        lock (_gate)
        {
            return random.NextBelow(exclusiveMax);
        }
    }

    /// <summary>Whether the bots are on and the game open, read every <see cref="SwitchEvery"/>; a switch not read is off (rule 16).</summary>
    private async Task<bool> EnabledAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_enabledAt is { } at && now - at < SwitchEvery)
        {
            return _enabled;
        }

        _enabledAt = now;
        try
        {
            await using var command = dataSource.CreateCommand(
                $"SELECT coalesce((SELECT b.enabled FROM game.trenduoi_bots AS b WHERE b.game_id = {TrenDuoiOptions.GameId} AND {GameSwitchStore.IsOpen("b.game_id")}), false)");
            _enabled = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.SwitchNotRead(logger, ex);
            _enabled = false;
        }

        return _enabled;
    }

    /// <summary>The admin's pending pop orders, oldest first, read every <see cref="OrdersEvery"/>. A read that fails is none.</summary>
    private async Task<List<(long Id, long Stake)>> OrdersAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_ordersAt is { } at && now - at < OrdersEvery)
        {
            return _orders;
        }

        _ordersAt = now;
        var orders = new List<(long Id, long Stake)>();
        try
        {
            await using var command = dataSource.CreateCommand("SELECT o.id, o.stake FROM game.trenduoi_pop_order AS o WHERE o.status = 1 ORDER BY o.id");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                orders.Add((reader.GetInt64(0), reader.GetInt64(1)));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.OrdersNotRead(logger, ex);
            orders.Clear();
        }

        lock (_gate)
        {
            _ordersDone.Clear();
        }

        _orders = orders;
        return orders;
    }

    private async Task<List<CardBotRow>> BotsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_botsAt is { } at && now - at < ReserveEvery)
            {
                return _bots;
            }
        }

        var bots = (await reserve.ReadAsync(cancellationToken).ConfigureAwait(false)).ToList();
        lock (_gate)
        {
            _bots = bots;
            _botsAt = now;
            return _bots;
        }
    }

    /// <summary>
    /// Each stake planned from its seed and share as the database holds them, every <see cref="PlanEvery"/>. A stake the plan
    /// refuses is left out, said once; the others are planned all the same. A plan given (the tests') is kept as it is.
    /// </summary>
    private async Task<IReadOnlyList<TrenDuoiBotPool>> PoolsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (plan is not null || (_planAt is { } at && now - at < PlanEvery))
        {
            return _pools;
        }

        _planAt = now;
        var peakSeconds = SlotBotPlan.PeakSecondsADay(calendar.TimeZone);
        var pools = new List<TrenDuoiBotPool>();
        await using var command = dataSource.CreateCommand("SELECT j.stake, j.seed, j.contribute_bp FROM game.trenduoi_jackpot AS j ORDER BY j.stake");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var stake = reader.GetInt64(0);
            try
            {
                pools.Add(TrenDuoiBotPlan.For(stake, reader.GetInt64(1), reader.GetInt32(2), peakSeconds));
                _unplanned.Remove(stake);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OverflowException)
            {
                if (_unplanned.Add(stake))
                {
                    Log.PoolNotPlanned(logger, stake, ex);
                }
            }
        }

        _pools = pools;
        return pools;
    }

    /// <summary>Holds the bots' lock on a connection of its own, or asks for it every <see cref="LockEvery"/> (as the mini slots' bots do).</summary>
    private async Task<bool> HoldAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_lock is { } held)
        {
            if (_lockAt is { } seen && now - seen < LockEvery)
            {
                return true;
            }

            try
            {
                await using var check = new NpgsqlCommand(StillHeld, held);
                check.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = LockKey });
                if (await check.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
                {
                    _lockAt = now;
                    return true;
                }

                Log.LockLost(logger, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.LockLost(logger, ex);
            }

            _lock = null;
            _lockAt = now;
            await held.DisposeAsync().ConfigureAwait(false);
            return false;
        }

        if (_lockAt is { } asked && now - asked < LockEvery)
        {
            return false;
        }

        _lockAt = now;
        var connection = await lockSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var take = new NpgsqlCommand("SELECT pg_try_advisory_lock($1)", connection);
            take.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = LockKey });
            if ((bool)(await take.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!)
            {
                _lock = connection;
                Log.LockTaken(logger);
                return true;
            }
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        await connection.DisposeAsync().ConfigureAwait(false);
        return false;
    }

    /// <summary>Lets the lock go: unlocked if the session answers, its connection closed either way.</summary>
    private async Task ReleaseAsync()
    {
        if (_lock is not { } held)
        {
            return;
        }

        _lock = null;
        _lockAt = null;
        try
        {
            await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock($1)", held);
            unlock.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = LockKey });
            await unlock.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            Log.LockLost(logger, ex);
        }
        finally
        {
            await held.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Where one bot's session stands, as the bot last saw it.</summary>
    private sealed class Play(long sessionId, long playerId, Guid watch, Card current, long credit)
    {
        public long SessionId { get; } = sessionId;

        public long PlayerId { get; } = playerId;

        public Guid Watch { get; } = watch;

        public Card Current { get; set; } = current;

        public long Credit { get; set; } = credit;

        public int Step { get; set; }

        public bool Popped { get; set; }

        /// <summary>What the session moved in or out of the bot's wallet, as far as the bot saw it.</summary>
        public long Moved { get; set; }

        /// <summary>Whether <see cref="Moved"/> is all of it: no answer was stale, no move unknown.</summary>
        public bool Known { get; set; } = true;

        /// <summary>When the reserve the bot's balance came from was read: a newer read already counts the session's moves.</summary>
        public DateTimeOffset? ReserveReadAt { get; init; }
    }

    /// <summary>The driver's random source behind its lock: the sessions in play draw from it at once.</summary>
    private sealed class LockedRandom(TrenDuoiBotDriver driver) : IRandomSource
    {
        public static LockedRandom Of(TrenDuoiBotDriver driver) => new(driver);

        public int NextBelow(int exclusiveMax) => driver.Next(exclusiveMax);
    }

    private static partial class Log
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Trên Dưới's bots are driven from this host.")]
        public static partial void LockTaken(ILogger logger);

        [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Trên Dưới's bots' lock was lost or let go uncleanly; another host may take them over.")]
        public static partial void LockLost(ILogger logger, Exception? exception);

        [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "A tick of Trên Dưới's bots failed; the next tick tries again.")]
        public static partial void TickFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 4, Level = LogLevel.Error, Message = "A bot's session of {Stake} by player {PlayerId} failed; the session stands as its row says, and the sweep guesses for it when its time runs out.")]
        public static partial void PlayFailed(ILogger logger, long playerId, long stake, Exception exception);

        [LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "A bot's session of {Stake} by player {PlayerId} was refused: {Refusal}. Nothing was written.")]
        public static partial void OpenRefused(ILogger logger, long stake, long playerId, TrenDuoiOpenRefusal refusal);

        [LoggerMessage(EventId = 6, Level = LogLevel.Information, Message = "A bot popped the jackpot of {Stake} on the admin's order: player {PlayerId}, session {SessionId}, won {JackpotWon}.")]
        public static partial void Popped(ILogger logger, long stake, long playerId, long sessionId, long jackpotWon);

        [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "Trên Dưới's bots since this host started: {Sessions} sessions, {Pops} pops.")]
        public static partial void Summary(ILogger logger, long sessions, long pops);

        [LoggerMessage(EventId = 8, Level = LogLevel.Warning, Message = "Trên Dưới's bot switch could not be read: no bot plays until it is.")]
        public static partial void SwitchNotRead(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 9, Level = LogLevel.Warning, Message = "The admin's pop orders could not be read: none is carried out until they are.")]
        public static partial void OrdersNotRead(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 10, Level = LogLevel.Information, Message = "Pop order {OrderId} of {Stake} was gone when a bot's session opened for it (cancelled, or taken).")]
        public static partial void PopOrderGone(ILogger logger, long orderId, long stake);

        [LoggerMessage(EventId = 11, Level = LogLevel.Error, Message = "The jackpot of {Stake} cannot be planned for the bots; they leave it alone until it can.")]
        public static partial void PoolNotPlanned(ILogger logger, long stake, Exception exception);

        [LoggerMessage(EventId = 12, Level = LogLevel.Warning, Message = "A bot left session {SessionId} open at the host's stop; the sweep guesses for it when its time runs out.")]
        public static partial void LeftOpen(ILogger logger, long sessionId, Exception exception);
    }
}
