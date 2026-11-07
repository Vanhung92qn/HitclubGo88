using System.Globalization;
using Games.Slots;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.Slots.Bots;

/// <summary>
/// The bots of the mini slots (docs/THIET-KE-MINI-SLOT.md §12): once a second, each pool of a game whose bots are on may get a
/// spin by a bot of the card reserve, as often as <see cref="SlotBotPlan"/> says for the hour, with the plan's share for the
/// jackpot and now and then a pop. A bot's spin is a player's (<see cref="SlotSpinStore"/>): one ledger transaction, its own
/// idempotency key, refused when the game is closed or the bot cannot pay. One host drives the bots of a database: the one that
/// holds its advisory lock; the others wait for it.
/// </summary>
/// <remarks>
/// Levers like the others: nothing spins while public sign-up is open (the lab gate). A spin whose outcome is not known is
/// asked again with the SAME order, never a new one (CLAUDE.md rule 10); what no attempt settles is left as it is.
/// </remarks>
/// <param name="lockSource">A source WITHOUT pooling, for the lock's session alone: closing its connection always ends the
/// session, so a lock is never left behind in a pool when the host lets it go, whatever went wrong.</param>
internal sealed partial class SlotBotDriver(
    SlotSpinStore store,
    ICardBotReserve reserve,
    NpgsqlDataSource dataSource,
    NpgsqlDataSource lockSource,
    BusinessCalendar calendar,
    TimeProvider time,
    IRandomSource random,
    IConfiguration configuration,
    ILogger<SlotBotDriver> logger,
    IReadOnlyList<SlotBotPool>? plan = null,
    BotFund? fund = null) : BackgroundService, IAsyncDisposable
{
    /// <summary>
    /// A bot below this when the reserve is read is topped up to <see cref="RefillTo"/> from the coin issuance (<see cref="BotFund"/>),
    /// while the bots of a big slot are on (<see cref="RefillsOn"/>): they lose more than they put in the jackpots, giving up their free
    /// spins (docs/THIET-KE-SLOT-LON.md §19.2), and the card tables draw on the same reserve, whose seats want 20 million at the least.
    /// Thirty million is twelve of Hải Tặc's dearest spins.
    /// </summary>
    public const long RefillFloor = 30_000_000;

    /// <summary>What a bot run low is topped up to.</summary>
    public const long RefillTo = 60_000_000;

    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>How often the switches are read: turning bots on or off takes this long at most.</summary>
    private static readonly TimeSpan SwitchesEvery = TimeSpan.FromSeconds(30);

    /// <summary>How often the reserve is read: who has a live login, and what each holds, a minute old at most.</summary>
    private static readonly TimeSpan ReserveEvery = TimeSpan.FromMinutes(1);

    /// <summary>How often a host without the lock asks for it, and how often the holder sees it still holds it.</summary>
    private static readonly TimeSpan LockEvery = TimeSpan.FromSeconds(15);

    /// <summary>How often the pools are planned again from their seeds: a seed changed in the database counts within this.</summary>
    private static readonly TimeSpan PlanEvery = TimeSpan.FromMinutes(5);

    /// <summary>The most of a pause a tick makes up for: a host that stalled spins no burst afterwards.</summary>
    private static readonly TimeSpan MostElapsed = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan SummaryEvery = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);
    private const int Attempts = 3;
    private const int PerMillion = 1_000_000;

    /// <summary>The bots' lock, a database's: "SLOTBOTS" in ASCII.</summary>
    private const long LockKey = 0x534C_4F54_424F_5453;

    // Whether this session holds the bots' lock (a bigint key: classid is its high half, objid its low, objsubid 1).
    private const string StillHeld =
        """
        SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_locks AS l
                        WHERE l.locktype = 'advisory' AND l.pid = pg_catalog.pg_backend_pid() AND l.granted AND l.objsubid = 1
                          AND ((l.classid::bigint << 32) | l.objid::bigint) = $1)
        """;

    private IReadOnlyList<SlotBotPool> _pools = plan ?? [];
    private DateTimeOffset? _planAt;
    private readonly HashSet<(short Game, long Stake)> _unplanned = [];
    private HashSet<short> _enabled = [];
    private DateTimeOffset? _enabledAt;
    private List<CardBotRow> _bots = [];
    private DateTimeOffset? _botsAt;
    private NpgsqlConnection? _lock;
    private DateTimeOffset? _lockAt;
    private DateTimeOffset? _lastTick;
    private DateTimeOffset? _summaryAt;
    private long _spins;
    private long _contributed;

    /// <summary>Whether this host drives the bots now.</summary>
    public bool HoldsTheLock => _lock is not null;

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
            // Stopping: no new spin starts. One in flight was whole or not at all, as every spin.
        }
        finally
        {
            await ReleaseAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Lets the lock go, then stops: the host's way at its end after StopAsync, and a test's.</summary>
    public async ValueTask DisposeAsync()
    {
        await ReleaseAsync().ConfigureAwait(false);
        Dispose();
    }

    /// <summary>Stops. A lock still held goes with its connection, which is no pool's: closing it ends the session.</summary>
    public override void Dispose()
    {
        if (_lock is { } held)
        {
            _lock = null;
            held.Dispose();
        }

        base.Dispose();
    }

    /// <summary>One tick: the bots' spins of this second. Returns the spins taken.</summary>
    public async Task<int> TickAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var elapsed = _lastTick is { } last ? now - last : Tick;
        _lastTick = now;
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await ReleaseAsync().ConfigureAwait(false);
            return 0;
        }

        var enabled = await EnabledAsync(now, cancellationToken).ConfigureAwait(false);
        if (enabled.Count == 0)
        {
            await ReleaseAsync().ConfigureAwait(false);
            return 0;
        }

        if (!await HoldAsync(now, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        var pools = await PoolsAsync(now, cancellationToken).ConfigureAwait(false);
        var fullness = BotAudience.OfDay(now, calendar.TimeZone);
        var seconds = Math.Clamp(elapsed.TotalSeconds, 0, MostElapsed.TotalSeconds);
        var spun = 0;
        foreach (var pool in pools)
        {
            if (!enabled.Contains(pool.GameId))
            {
                continue;
            }

            var chance = (int)Math.Round(PerMillion * fullness * seconds / pool.PeakEvery.TotalSeconds);
            if (random.NextBelow(PerMillion) < chance && await SpinAsync(pool, now, cancellationToken).ConfigureAwait(false))
            {
                spun++;
            }
        }

        if (_summaryAt is not { } summary || now - summary >= SummaryEvery)
        {
            _summaryAt = now;
            Log.Summary(logger, _spins, _contributed);
        }

        return spun;
    }

    private async Task<bool> SpinAsync(SlotBotPool pool, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var bots = await BotsAsync(now, cancellationToken).ConfigureAwait(false);
        var able = new List<int>();
        for (var i = 0; i < bots.Count; i++)
        {
            if (bots[i].Balance >= pool.TotalBet)
            {
                able.Add(i);
            }
        }

        if (able.Count == 0)
        {
            return false;
        }

        var index = able[random.NextBelow(able.Count)];
        var bot = bots[index];
        var order = new SlotSpinOrder(
            await store.NextSpinIdAsync(cancellationToken).ConfigureAwait(false),
            Guid.NewGuid(),
            pool.GameId,
            bot.PlayerId,
            bot.LoginId,
            pool.Stake,
            pool.Lines,
            new SlotBotTerms(pool.Contribution));

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var result = await store.SpinAsync(order, cancellationToken).ConfigureAwait(false);
                if (result.Taken is { } taken)
                {
                    bots[index] = bot with { Balance = bot.Balance - taken.TotalBet + taken.Paid };
                    _spins++;
                    _contributed += pool.Contribution;
                    return true;
                }

                Refused(result.Refusal!.Value, bot, pool);
                return false;
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException
                                       || (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex)))
            {
                if (attempt == Attempts)
                {
                    // Left as it is: the same order was asked every time, so it is one spin or none, and the board tells which.
                    // The bot's balance as remembered is no longer known either (CLAUDE.md rule 12): read it again.
                    Forget(bot);
                    Log.SpinNotSettled(logger, pool.GameId, order.SpinId, ex);
                    return false;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Nothing the ledger names as retryable: a conflict, an invariant, a fault of the chooser. It says nothing of the
                // key (ILedger's contract): the spin may be applied, never asked again with another key. Seen, not retried.
                Forget(bot);
                Log.SpinFailed(logger, pool.GameId, order.SpinId, order.RequestId, ex);
                return false;
            }

            await Task.Delay(Pause, time, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Refused(SlotSpinRefusal refusal, CardBotRow bot, SlotBotPool pool)
    {
        switch (refusal)
        {
            case SlotSpinRefusal.InsufficientFunds:
            case SlotSpinRefusal.SessionEnded:
                // A minute-old row: the bot sits out until the reserve is read again.
                Forget(bot);
                break;
            case SlotSpinRefusal.GameClosed:
                break;
            default:
                // The plan and the store disagree, or the bot is no bot: nothing was written, and it is a fault to see.
                Log.SpinRefused(logger, pool.GameId, pool.Stake, bot.PlayerId, refusal);
                break;
        }
    }

    private void Forget(CardBotRow bot) => _bots.RemoveAll(row => row.PlayerId == bot.PlayerId);

    /// <summary>
    /// The games whose bots are on and whose switch is open, read every <see cref="SwitchesEvery"/>. Switches not read are
    /// switches off until the next read (CLAUDE.md rule 16): no bot spins on a guess.
    /// </summary>
    private async Task<HashSet<short>> EnabledAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_enabledAt is { } at && now - at < SwitchesEvery)
        {
            return _enabled;
        }

        _enabledAt = now;
        var enabled = new HashSet<short>();
        try
        {
            await using var command = dataSource.CreateCommand(
                $"SELECT b.game_id FROM game.slot_bots AS b WHERE b.enabled AND {GameSwitchStore.IsOpen("b.game_id")}");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                enabled.Add(reader.GetInt16(0));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.SwitchesNotRead(logger, ex);
            enabled.Clear();
        }

        _enabled = enabled;
        return enabled;
    }

    private async Task<List<CardBotRow>> BotsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_botsAt is { } at && now - at < ReserveEvery)
        {
            return _bots;
        }

        _bots = [.. await reserve.ReadAsync(cancellationToken).ConfigureAwait(false)];
        _botsAt = now;
        if (fund is not null && RefillsOn() && _bots.Any(bot => bot.Balance < RefillFloor))
        {
            // As Tài Xỉu's bots are (owner, 2026-10-11/12: no loss cap): a coin_issue, keyed per bot and per minute on a cycle of the
            // slots' own, then the reserve as it now stands (CLAUDE.md rule 12). A refill that fails leaves the bots what they hold.
            var cycle = string.Create(CultureInfo.InvariantCulture, $"slot-{now.ToUnixTimeSeconds() / 60}");
            try
            {
                var low = _bots.Where(bot => bot.Balance < RefillFloor).Select(bot => bot.PlayerId).ToList();
                if (await fund.RefillAsync(low, RefillFloor, RefillTo, cycle, cancellationToken).ConfigureAwait(false) > 0)
                {
                    _bots = [.. await reserve.ReadAsync(cancellationToken).ConfigureAwait(false)];
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.RefillFailed(logger, ex);
            }
        }

        return _bots;
    }

    /// <summary>
    /// Whether the bots run low are topped up: only while the bots of a game with free spins are on — a big slot's, whose bots give
    /// theirs up and lose for it (§19.2). With the mini slots' bots alone, the reserve is left as it was before the big slots' bots.
    /// </summary>
    private bool RefillsOn() => _enabled.Any(game => SlotMachines.Of(game) is { HasFreeSpins: true });

    /// <summary>
    /// Each pool of each mini slot, planned from its seed as the database holds it, every <see cref="PlanEvery"/>. A pool
    /// the plan refuses (a seed too large for the bot's bet to grow by the owner's share) is left out, said once; the others
    /// are planned all the same. A plan given (the tests') is kept as it is.
    /// </summary>
    private async Task<IReadOnlyList<SlotBotPool>> PoolsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (plan is not null || (_planAt is { } at && now - at < PlanEvery))
        {
            return _pools;
        }

        _planAt = now;
        var peakSeconds = SlotBotPlan.PeakSecondsADay(calendar.TimeZone);
        var pools = new List<SlotBotPool>();
        await using var command = dataSource.CreateCommand("SELECT p.game_id, p.stake, p.seed FROM game.slot_pool AS p ORDER BY p.game_id, p.stake");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = reader.GetInt16(0);
            var stake = reader.GetInt64(1);
            // A version the bots do not spin: its pools are not planned.
            if (SlotMachines.Of(game) is not { JackpotBots: true } machine)
            {
                continue;
            }

            try
            {
                pools.Add(SlotBotPlan.For(machine, stake, reader.GetInt64(2), peakSeconds));
                _unplanned.Remove((game, stake));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                if (_unplanned.Add((game, stake)))
                {
                    Log.PoolNotPlanned(logger, game, stake, ex);
                }
            }
        }

        _pools = pools;
        return pools;
    }

    /// <summary>
    /// Holds the bots' lock on a connection of its own, or asks for it every <see cref="LockEvery"/>. The lock is a session's:
    /// a host that dies or loses its connection lets it go, and another host takes the bots over. The holder sees it still
    /// holds it in pg_locks every <see cref="LockEvery"/>; a connection that cannot say so is closed, and with it the lock.
    /// </summary>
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

    /// <summary>Lets the lock go: unlocked if the session answers, and its connection closed either way, which ends the session.</summary>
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
            // Closing the connection below ends the session, and the lock with it.
            Log.LockLost(logger, ex);
        }
        finally
        {
            await held.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "The mini slots' bots are driven from this host.")]
        public static partial void LockTaken(ILogger logger);

        [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "The mini slots' bots' lock was lost or let go uncleanly; another host may take them over.")]
        public static partial void LockLost(ILogger logger, Exception? exception);

        [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "A tick of the mini slots' bots failed; the next tick tries again.")]
        public static partial void TickFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "A bot's spin {SpinId} of game {GameId} is not settled after every attempt of the same order; it is one spin or none.")]
        public static partial void SpinNotSettled(ILogger logger, short gameId, long spinId, Exception exception);

        [LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "A bot's spin of game {GameId} at {Stake} by player {PlayerId} was refused: {Refusal}. Nothing was written.")]
        public static partial void SpinRefused(ILogger logger, short gameId, long stake, long playerId, SlotSpinRefusal refusal);

        [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "The mini slots' bots since this host started: {Spins} spins, {Contributed} put in the jackpots.")]
        public static partial void Summary(ILogger logger, long spins, long contributed);

        [LoggerMessage(EventId = 8, Level = LogLevel.Warning, Message = "The mini slots' bot switches could not be read: no bot spins until they are.")]
        public static partial void SwitchesNotRead(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 9, Level = LogLevel.Error, Message = "A bot's spin {SpinId} (request {RequestId}) of game {GameId} failed on no retryable error: it may be applied, and is not asked again. Reconciliation tells.")]
        public static partial void SpinFailed(ILogger logger, short gameId, long spinId, Guid requestId, Exception exception);

        [LoggerMessage(EventId = 11, Level = LogLevel.Warning, Message = "The slots' bots run low could not be topped up; they spin with what they hold, and are asked again at the next read of the reserve.")]
        public static partial void RefillFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 10, Level = LogLevel.Error, Message = "Game {GameId}'s pool at {Stake} cannot be planned for the bots; its bots leave it alone until it can.")]
        public static partial void PoolNotPlanned(ILogger logger, short gameId, long stake, Exception exception);
    }
}
