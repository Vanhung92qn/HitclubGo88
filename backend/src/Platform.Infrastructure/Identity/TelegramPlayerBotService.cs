using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Identity;

/// <summary>The poller's pace; tests shorten it.</summary>
public sealed record TelegramPollTimings(
    TimeSpan Idle, TimeSpan LockRetry, TimeSpan ErrorPause, TimeSpan ConflictPause, int LongPollSeconds, TimeSpan HeardEvery, TimeSpan SweepEvery)
{
    public static readonly TelegramPollTimings Production = new(
        Idle: TimeSpan.FromSeconds(5),
        LockRetry: TimeSpan.FromSeconds(15),
        ErrorPause: TimeSpan.FromSeconds(5),
        ConflictPause: TimeSpan.FromSeconds(30),
        LongPollSeconds: 50,
        HeardEvery: TimeSpan.FromSeconds(30),
        SweepEvery: TimeSpan.FromHours(1));
}

/// <summary>
/// The players' bot in the worker (docs/THIET-KE-XAC-MINH-SDT.md §4): long polling, never a webhook — no public route. Each turn reads the
/// bot's row (the admin's page may change it at any moment):
/// <list type="bullet">
///   <item>no token: idle;</item>
///   <item>a token this host's key cannot open (no key, another key): the version is recorded as "key" for the page, and nothing runs;</item>
///   <item>a version not checked yet: getMe, and what it said is written for that version only — even while the bot is off;</item>
///   <item>off: idle (nothing polls);</item>
///   <item>a good token: one poller per database — the session advisory lock "TGPLAYER" on a connection of its own (no pool, so closing
///   it always lets the lock go) — asks getUpdates from the next offset and hands each update to <paramref name="handle"/> (<see cref="TelegramPlayerBot.HandleAsync"/>).</item>
/// </list>
/// An update is confirmed (the offset moves past it) only once it was handled; one that failed comes back from Telegram, and its claim
/// keeps it from being answered twice — unless it failed <see cref="PoisonTries"/> turns in a row for a reason other than the database
/// being away: then it is passed over, or it would hold every later update back. A new token restarts from offset 0: each bot numbers its own updates. Nothing here logs a token.
/// </summary>
public sealed partial class TelegramPlayerBotService(
    TelegramBotStore bots,
    TelegramTokenSealer sealer,
    TelegramBotApi api,
    Func<string, long, TelegramUpdate, CancellationToken, Task> handle,
    PhoneStore phones,
    NpgsqlDataSource lockSource,
    TelegramOptions options,
    TelegramPollTimings timings,
    TimeProvider time,
    ILogger<TelegramPlayerBotService> logger) : BackgroundService
{
    /// <summary>What the page reads when this host's key does not open the token.</summary>
    public const string KeyError = "key";

    /// <summary>What the page reads when Telegram says the token is not a bot's.</summary>
    public const string UnauthorizedError = "unauthorized";

    /// <summary>The players' bot's lock, a database's: "TGPLAYER" in ASCII.</summary>
    private const long LockKey = 0x5447_504C_4159_4552;

    private const string StillHeld =
        """
        SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_locks AS l
                        WHERE l.locktype = 'advisory' AND l.pid = pg_catalog.pg_backend_pid() AND l.granted AND l.objsubid = 1
                          AND ((l.classid::bigint << 32) | l.objid::bigint) = $1)
        """;

    /// <summary>How many turns in a row one update may fail before it is passed over.</summary>
    public const int PoisonTries = 3;

    /// <summary>At most this many of the admins' unlink notices a turn: a Telegram that fails holds the poll back by that little.</summary>
    public const int NoticesPerTurn = 5;

    /// <summary>An admin's unlink older than this is not told any more (the bot was off meanwhile): a day-old notice tells nothing new.</summary>
    public static readonly TimeSpan NoticeLife = TimeSpan.FromDays(1);

    private NpgsqlConnection? _lock;
    private int? _pollingVersion;
    private long _offset;
    private (long UpdateId, int Failures)? _failingUpdate;
    private int? _warnedVersion;
    private DateTimeOffset _lastHeard = DateTimeOffset.MinValue;
    private DateTimeOffset _nextSweep = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.KeyProblem is { } problem)
        {
            Log.KeyUnusable(logger, problem);
        }
        else if (!sealer.HasKey)
        {
            Log.NoKey(logger);
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TimeSpan pause;
                try
                {
                    pause = await TurnAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // A database or bot failure: its type only (no URL, no token), and the turn is tried again.
                    Log.TurnFailed(logger, ex.GetType().Name);
                    pause = timings.ErrorPause;
                }

                if (pause > TimeSpan.Zero)
                {
                    await Task.Delay(pause, time, stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            await ReleaseLockAsync().ConfigureAwait(false);
        }
    }

    /// <summary>One turn; returns how long to wait before the next.</summary>
    internal async Task<TimeSpan> TurnAsync(CancellationToken cancellationToken)
    {
        await SweepWhenDueAsync(cancellationToken).ConfigureAwait(false);

        var state = await bots.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (state.SealedToken is null)
        {
            await ReleaseLockAsync().ConfigureAwait(false);
            return timings.Idle;
        }

        // A new token is checked (and a key that does not open it is told) even while the bot is off: the page asks the admin to wait
        // for the bot's name before turning it on (e2e 1e caught the order the other way round). Only polling waits for the switch.
        if (sealer.Open(state.SealedToken) is not { } token)
        {
            if (_warnedVersion != state.Version)
            {
                Log.KeyCannotOpen(logger, state.Version);
                _warnedVersion = state.Version;
            }

            if (state.CheckedVersion != state.Version || state.CheckError != KeyError)
            {
                await bots.RecordCheckAsync(state.Version, null, null, KeyError, cancellationToken).ConfigureAwait(false);
            }

            await ReleaseLockAsync().ConfigureAwait(false);
            return timings.Idle;
        }

        if (state.CheckedVersion != state.Version)
        {
            return await CheckAsync(state.Version, token, cancellationToken).ConfigureAwait(false);
        }

        if (!state.Enabled || !state.IsChecked || state.BotId is not { } botId)
        {
            await ReleaseLockAsync().ConfigureAwait(false);
            return timings.Idle;
        }

        if (!await HoldLockAsync(cancellationToken).ConfigureAwait(false))
        {
            return timings.LockRetry;
        }

        IReadOnlyList<TelegramUpdate> updates;
        try
        {
            if (_pollingVersion != state.Version)
            {
                await api.DeleteWebhookAsync(token, cancellationToken).ConfigureAwait(false);
                _pollingVersion = state.Version;
                _offset = 0;
                Log.Polling(logger, state.Version, state.Username);

                // Telegram answered: the page's "last heard" is set now, not only when the first long poll returns (up to 50 s later).
                await HeardAsync(cancellationToken).ConfigureAwait(false);
            }

            await TellUnlinksAsync(token, cancellationToken).ConfigureAwait(false);
            updates = await api.GetUpdatesAsync(token, _offset, timings.LongPollSeconds, cancellationToken).ConfigureAwait(false);
        }
        catch (TelegramCallException ex)
        {
            return await PollFailedAsync(state.Version, ex, cancellationToken).ConfigureAwait(false);
        }

        await HeardAsync(cancellationToken).ConfigureAwait(false);
        foreach (var update in updates.OrderBy(u => u.UpdateId))
        {
            try
            {
                await handle(token, botId, update, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && !DatabaseErrors.IsTransient(ex) && IsPoison(update.UpdateId))
            {
                // The same update failed every time — not the database being away, which comes back: it would hold every later update
                // back for good. It is passed over with one line (its id and the kind of failure, nothing of its text), not the whole bot.
                Log.UpdateSkipped(logger, update.UpdateId, ex.GetType().Name, PoisonTries);
            }

            _offset = Math.Max(_offset, update.UpdateId + 1);
        }

        _failingUpdate = null;
        return TimeSpan.Zero;
    }

    private async Task<TimeSpan> CheckAsync(int version, string token, CancellationToken cancellationToken)
    {
        TelegramMe me;
        try
        {
            me = await api.GetMeAsync(token, cancellationToken).ConfigureAwait(false);
        }
        catch (TelegramCallException ex) when (ex.Failure == TelegramFailure.Unauthorized)
        {
            await bots.RecordCheckAsync(version, null, null, UnauthorizedError, cancellationToken).ConfigureAwait(false);
            return timings.Idle;
        }
        catch (TelegramCallException ex)
        {
            // Telegram did not answer: nothing is known of the token yet, so nothing is recorded as its check.
            await bots.RecordPollAsync(ex.Failure.ToString(), cancellationToken).ConfigureAwait(false);
            return timings.ErrorPause;
        }

        if (!me.IsBot || me.Username is not { } username)
        {
            await bots.RecordCheckAsync(version, null, null, "not-a-bot", cancellationToken).ConfigureAwait(false);
            return timings.Idle;
        }

        // Dropped when the admin set a newer token meanwhile (WHERE version = this one): that one gets its own check.
        if (await bots.RecordCheckAsync(version, me.Id, username, null, cancellationToken).ConfigureAwait(false))
        {
            Log.Checked(logger, version, username);
        }

        return TimeSpan.Zero;
    }

    /// <summary>
    /// Tells a number's owner that an admin removed it (V491, the owner chose "bot báo"): neutral words, never the admin's reason, to the
    /// chat the link was made from. At most <see cref="NoticesPerTurn"/>; Telegram saying no for good marks the notice not sent, anything
    /// else (unreachable, 5xx, a rate limit) leaves it for a later turn and ends this step, so the poll goes on.
    /// </summary>
    private async Task TellUnlinksAsync(string token, CancellationToken cancellationToken)
    {
        foreach (var notice in await phones.ReadNoticesAsync(NoticesPerTurn, cancellationToken).ConfigureAwait(false))
        {
            if (time.GetUtcNow() - notice.At > NoticeLife)
            {
                await phones.MarkNoticeAsync(notice.EventId, PhoneNoticeFate.TooOld, cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                await api.SendMessageAsync(
                    token, notice.TelegramChatId, PhoneBotWords.AdminUnlinked(PhoneNumbers.Hinted(notice.Phone)), null, cancellationToken).ConfigureAwait(false);
            }
            catch (TelegramCallException ex) when (ex.Failure is TelegramFailure.Forbidden or TelegramFailure.ChatNotFound or TelegramFailure.BadRequest)
            {
                await phones.MarkNoticeAsync(notice.EventId, PhoneNoticeFate.NotSent, cancellationToken).ConfigureAwait(false);
                continue;
            }
            catch (TelegramCallException ex)
            {
                Log.NoticeLater(logger, notice.EventId, ex.Failure);
                return;
            }

            await phones.MarkNoticeAsync(notice.EventId, PhoneNoticeFate.Sent, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<TimeSpan> PollFailedAsync(int version, TelegramCallException ex, CancellationToken cancellationToken)
    {
        switch (ex.Failure)
        {
            case TelegramFailure.Unauthorized:
                // The token was revoked: the feature closes until the admin sets another.
                await bots.RecordCheckAsync(version, null, null, UnauthorizedError, cancellationToken).ConfigureAwait(false);
                _pollingVersion = null;
                return timings.Idle;
            case TelegramFailure.Conflict:
                // Another getUpdates for this bot (outside this database's lock), or a webhook: the next turn deletes the webhook again.
                _pollingVersion = null;
                await bots.RecordPollAsync("conflict", cancellationToken).ConfigureAwait(false);
                return timings.ConflictPause;
            case TelegramFailure.RateLimited when ex.RetryAfter is { } wait:
                await bots.RecordPollAsync("rate-limited", cancellationToken).ConfigureAwait(false);
                return wait;
            default:
                await bots.RecordPollAsync(ex.Failure.ToString(), cancellationToken).ConfigureAwait(false);
                return timings.ErrorPause;
        }
    }

    /// <summary>
    /// Counts a failure of <paramref name="updateId"/>: false (fail the turn, try it again) until it has failed <see cref="PoisonTries"/>
    /// turns in a row, then true (pass it over).
    /// </summary>
    private bool IsPoison(long updateId)
    {
        var failures = _failingUpdate is { } failing && failing.UpdateId == updateId ? failing.Failures + 1 : 1;
        if (failures >= PoisonTries)
        {
            _failingUpdate = null;
            return true;
        }

        _failingUpdate = (updateId, failures);
        return false;
    }

    /// <summary>The page's "last heard from Telegram", written at most every <see cref="TelegramPollTimings.HeardEvery"/>.</summary>
    private async Task HeardAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now - _lastHeard >= timings.HeardEvery)
        {
            await bots.RecordPollAsync(null, cancellationToken).ConfigureAwait(false);
            _lastHeard = now;
        }
    }

    private async Task SweepWhenDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now >= _nextSweep)
        {
            _nextSweep = now + timings.SweepEvery;
            await phones.SweepAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> HoldLockAsync(CancellationToken cancellationToken)
    {
        if (_lock is not null)
        {
            try
            {
                await using var check = new NpgsqlCommand(StillHeld, _lock);
                check.Parameters.Add(new NpgsqlParameter { Value = LockKey });
                if (await check.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
                {
                    return true;
                }
            }
            catch (NpgsqlException)
            {
                // The lock's connection broke: the lock went with it.
            }

            await ReleaseLockAsync().ConfigureAwait(false);
        }

        var connection = await lockSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var take = new NpgsqlCommand("SELECT pg_catalog.pg_try_advisory_lock($1)", connection);
            take.Parameters.Add(new NpgsqlParameter { Value = LockKey });
            if (await take.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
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

    /// <summary>Lets the lock go (the host's stop, the bot switched off; a test hands the lock to another poller).</summary>
    internal async Task ReleaseLockAsync()
    {
        if (_lock is { } connection)
        {
            _lock = null;
            _pollingVersion = null;
            await connection.DisposeAsync().ConfigureAwait(false); // no pool: closing ends the session, and the lock with it
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram bot key unusable ({Problem}): phone verification is closed on this host")]
        public static partial void KeyUnusable(ILogger logger, string problem);

        [LoggerMessage(Level = LogLevel.Information, Message = "No Telegram bot key on this host: phone verification is closed")]
        public static partial void NoKey(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The bot token of version {Version} does not open with this host's key: closed until the admin sets the token again")]
        public static partial void KeyCannotOpen(ILogger logger, int version);

        [LoggerMessage(Level = LogLevel.Information, Message = "Bot token version {Version} checked: @{Username}")]
        public static partial void Checked(ILogger logger, int version, string username);

        [LoggerMessage(Level = LogLevel.Information, Message = "The players' bot polls with token version {Version} (@{Username})")]
        public static partial void Polling(ILogger logger, int version, string? username);

        [LoggerMessage(Level = LogLevel.Information, Message = "The players' bot took its lock: this host polls")]
        public static partial void LockTaken(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A turn of the players' bot failed: {Kind}")]
        public static partial void TurnFailed(ILogger logger, string kind);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram update {UpdateId} passed over: it failed {Tries} turns in a row ({Kind})")]
        public static partial void UpdateSkipped(ILogger logger, long updateId, string kind, int tries);

        [LoggerMessage(Level = LogLevel.Information, Message = "The unlink notice of phone event {EventId} waits for a later turn ({Kind})")]
        public static partial void NoticeLater(ILogger logger, long eventId, TelegramFailure kind);
    }
}
