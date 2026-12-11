using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Maintenance;

/// <summary>The operations bot's pace; tests shorten it.</summary>
public sealed record OpsAlertTimings(TimeSpan Tick, TimeSpan RoundEvery, TimeSpan LockRetry, TimeSpan ErrorPause, int LongPollSeconds, TimeSpan CheckEvery)
{
    public static readonly OpsAlertTimings Production = new(
        Tick: TimeSpan.FromSeconds(5),
        RoundEvery: TimeSpan.FromMinutes(1),
        LockRetry: TimeSpan.FromSeconds(15),
        ErrorPause: TimeSpan.FromSeconds(10),
        LongPollSeconds: 4,
        CheckEvery: TimeSpan.FromHours(1));
}

/// <summary>
/// The operations bot in the worker (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17). One per database — the session advisory lock "OPSALERT" on a
/// connection of its own (no pool: closing it lets the lock go). Each turn reads report.ops_bot (the admin's page may change it at any
/// moment) and:
/// <list type="bullet">
///   <item>checks a new token with getMe (even while off: the page waits for the bot's name), and the current one again every
///   <see cref="OpsAlertTimings.CheckEvery"/> while on — a revoked token is found before an alert needs it. The players' bot is refused
///   ("player-bot"): two pollers of one bot steal each other's updates;</item>
///   <item>while the page's binding is live, long-polls the bot for <c>/start &lt;code&gt;</c> in a private chat, and binds that chat
///   when the code's SHA-256 is the binding's (rule 18: a conditional UPDATE);</item>
///   <item>sends the test the page asked for;</item>
///   <item>every <see cref="OpsAlertTimings.RoundEvery"/>, judges as the pages "Bảo trì" and "Máy chủ" do (the same reads and verdicts),
///   plans with <see cref="OpsAlertPolicy"/>, sends the round's one message, and saves what it told;</item>
///   <item>then pings healthchecks.io: "alive", or <c>/fail</c> while the switch is on and the alerts cannot reach the owner. A round that
///   failed pings nothing: healthchecks.io's silence is the alarm.</item>
/// </list>
/// Delivery is at least once: a message whose save failed, or that Telegram may have delivered without answering, is sent again. Nothing
/// here logs a token, a chat id, a code or the ping URL.
/// </summary>
public sealed partial class OpsAlertService(
    OpsBotStore bots,
    OpsAlertStore alerts,
    OpsSecrets secrets,
    TelegramBotApi api,
    OpsHeartbeat heartbeat,
    MaintenanceAdmin maintenance,
    ServerAdmin server,
    BusinessCalendar calendar,
    NpgsqlDataSource lockSource,
    TelegramOptions options,
    OpsAlertTimings timings,
    TimeProvider time,
    ILogger<OpsAlertService> logger) : BackgroundService
{
    /// <summary>What the page reads when this host's key does not open the token.</summary>
    public const string KeyError = "key";

    public const string UnauthorizedError = "unauthorized";
    public const string NotABotError = "not-a-bot";

    /// <summary>The token is the players' bot's (identity.telegram_bot).</summary>
    public const string PlayerBotError = "player-bot";

    /// <summary>Why alerts cannot reach the owner, when the switch is on: no chat, a token not checked yet.</summary>
    public const string NoChat = "no-chat";

    public const string Checking = "checking";

    /// <summary>Sends failing this many rounds in a row turn the heartbeat into <c>/fail</c>.</summary>
    public const int SendFailuresBeforeFail = 3;

    /// <summary>The operations bot's lock, a database's: "OPSALERT" in ASCII.</summary>
    private const long LockKey = 0x4F50_5341_4C45_5254;

    private const string StillHeld =
        """
        SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_locks AS l
                        WHERE l.locktype = 'advisory' AND l.pid = pg_catalog.pg_backend_pid() AND l.granted AND l.objsubid = 1
                          AND ((l.classid::bigint << 32) | l.objid::bigint) = $1)
        """;

    private NpgsqlConnection? _lock;
    private DateTimeOffset _nextRound = DateTimeOffset.MinValue;
    private DateTimeOffset _nextCheck = DateTimeOffset.MinValue;
    private DateTimeOffset _sendPausedUntil = DateTimeOffset.MinValue;
    private int? _bindVersion;
    private long _offset;
    private int _sendFailures;
    private string? _lastSendError;
    private bool _capped;
    private int? _warnedVersion;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.KeyProblem is { } problem)
        {
            Log.KeyUnusable(logger, problem);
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
                    // Its type only: a database or Telegram failure. The turn is tried again after a pause, a round that failed at its next
                    // minute; no ping meanwhile — healthchecks.io's silence is the alarm.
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
        if (!await HoldLockAsync(cancellationToken).ConfigureAwait(false))
        {
            return timings.LockRetry;
        }

        var state = await bots.ReadAsync(cancellationToken).ConfigureAwait(false);
        string? token = null;
        if (state.SealedToken is { } sealedToken)
        {
            token = secrets.OpenToken(sealedToken);
            if (token is null)
            {
                if (_warnedVersion != state.Version)
                {
                    Log.KeyCannotOpen(logger, state.Version);
                    _warnedVersion = state.Version;
                }

                if (state.CheckedVersion != state.Version || state.CheckError != KeyError)
                {
                    await bots.RecordCheckAsync(state.Version, null, null, KeyError, cancellationToken).ConfigureAwait(false);
                    return TimeSpan.Zero;
                }
            }
            else if (CheckDue(state) && await CheckAsync(state, token, cancellationToken).ConfigureAwait(false))
            {
                return TimeSpan.Zero; // what the check wrote is read again
            }
        }

        var pause = timings.Tick;
        if (token is not null && state.IsChecked && state.LiveBindHash is { } bindHash)
        {
            pause = await ListenForBindingAsync(state, token, bindHash, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _bindVersion = null;
        }

        if (state.TestDue)
        {
            await TestAsync(state, token, cancellationToken).ConfigureAwait(false);
        }

        var now = time.GetUtcNow();
        if (now >= _nextRound)
        {
            _nextRound = now + timings.RoundEvery;
            await RoundAsync(state, token, cancellationToken).ConfigureAwait(false);
        }

        return pause;
    }

    // A version not checked yet; or, while the switch is on, the check of the current one an hour old.
    private bool CheckDue(OpsBotState state) =>
        time.GetUtcNow() >= _nextCheck
        && (state.CheckedVersion != state.Version || (state.Enabled && state.CheckedAt is { } at && state.Now - at >= timings.CheckEvery));

    /// <summary>getMe for the token of the state's version; true when something was written (read the state again).</summary>
    private async Task<bool> CheckAsync(OpsBotState state, string token, CancellationToken cancellationToken)
    {
        TelegramMe me;
        try
        {
            me = await api.GetMeAsync(token, cancellationToken).ConfigureAwait(false);
        }
        catch (TelegramCallException ex) when (ex.Failure == TelegramFailure.Unauthorized)
        {
            await bots.RecordCheckAsync(state.Version, null, null, UnauthorizedError, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TelegramCallException)
        {
            // Telegram did not answer: nothing is known of the token, nothing is written; asked again in a minute.
            _nextCheck = time.GetUtcNow() + timings.RoundEvery;
            return false;
        }

        var error = !me.IsBot || me.Username is null ? NotABotError : me.Id == state.PlayerBotId ? PlayerBotError : null;
        var written = error is null
            ? await bots.RecordCheckAsync(state.Version, me.Id, me.Username, null, cancellationToken).ConfigureAwait(false)
            : await bots.RecordCheckAsync(state.Version, null, null, error, cancellationToken).ConfigureAwait(false);
        if (written && error is null && state.CheckedVersion != state.Version)
        {
            Log.Checked(logger, state.Version, me.Username!);
        }

        return written;
    }

    /// <summary>
    /// One long poll of the bot while the page's binding is live: a private <c>/start &lt;code&gt;</c> whose code's SHA-256 is the
    /// binding's binds that chat, and is answered there. Updates are confirmed as they are read; a new token starts from 0.
    /// </summary>
    private async Task<TimeSpan> ListenForBindingAsync(OpsBotState state, string token, byte[] bindHash, CancellationToken cancellationToken)
    {
        IReadOnlyList<TelegramUpdate> updates;
        try
        {
            if (_bindVersion != state.Version)
            {
                await api.DeleteWebhookAsync(token, cancellationToken).ConfigureAwait(false);
                _bindVersion = state.Version;
                _offset = 0;
            }

            updates = await api.GetUpdatesAsync(token, _offset, timings.LongPollSeconds, cancellationToken).ConfigureAwait(false);
        }
        catch (TelegramCallException ex)
        {
            Log.ListenFailed(logger, ex.Failure);
            if (ex.Failure == TelegramFailure.Unauthorized)
            {
                await bots.RecordCheckAsync(state.Version, null, null, UnauthorizedError, cancellationToken).ConfigureAwait(false);
            }

            _bindVersion = null;
            return ex.Failure == TelegramFailure.RateLimited && ex.RetryAfter is { } wait ? wait : timings.ErrorPause;
        }

        foreach (var update in updates.OrderBy(u => u.UpdateId))
        {
            _offset = Math.Max(_offset, update.UpdateId + 1);
            if (BindingOf(update) is not { } asked
                || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(asked.Code)), bindHash)
                || !await bots.BindAsync(state.Version, bindHash, asked.ChatId, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            Log.Bound(logger, state.Version);
            var body = OpsAlertWords.Bound(state.QuietFrom, state.QuietUntil);
            try
            {
                await api.SendPlainAsync(token, asked.ChatId, body, silent: false, cancellationToken).ConfigureAwait(false);
                await alerts.LogAsync(new OpsSentMessage(OpsMessagePurpose.Bound, true, [], body), cancellationToken).ConfigureAwait(false);
            }
            catch (TelegramCallException ex)
            {
                // Bound all the same: the page shows it, and its test says whether the chat hears.
                Log.ConfirmFailed(logger, ex.Failure);
            }
        }

        return TimeSpan.Zero; // the long poll paced the turn
    }

    /// <summary>The chat and the code of a private <c>/start &lt;code&gt;</c> from a person; null for anything else.</summary>
    internal static (long ChatId, string Code)? BindingOf(TelegramUpdate update) =>
        update.Message is { Chat: { Type: "private" } chat, From: { IsBot: false }, Text: { } text } && StartCommand().Match(text) is { Success: true } match
            ? (chat.Id, match.Groups[1].Value)
            : null;

    private async Task TestAsync(OpsBotState state, string? token, CancellationToken cancellationToken)
    {
        var asked = state.TestAskedAt!.Value;
        var error = WhyNotDeliverable(state, token);
        if (error is null)
        {
            var body = OpsAlertWords.Test(state.Now, calendar);
            try
            {
                await api.SendPlainAsync(token!, state.ChatId!.Value, body, silent: false, cancellationToken).ConfigureAwait(false);
                await alerts.LogAsync(new OpsSentMessage(OpsMessagePurpose.Test, true, [], body), cancellationToken).ConfigureAwait(false);
            }
            catch (TelegramCallException ex)
            {
                error = KindOf(ex.Failure);
            }
        }

        await bots.RecordTestAsync(asked, error, cancellationToken).ConfigureAwait(false);
    }

    private async Task RoundAsync(OpsBotState state, string? token, CancellationToken cancellationToken)
    {
        var page = await maintenance.ReadAsync(cancellationToken).ConfigureAwait(false);
        var machine = await server.ReadAsync(ServerRange.Hour, cancellationToken).ConfigureAwait(false);
        var context = new OpsWordsContext(page.Host is { } host && !host.Unmeasured.Contains(HostReports.DockerGroup), machine.Latest?.Cores);
        var seen = page.Alerts.Select(a => Seen(OpsAlertPolicy.MaintenanceSource, a, context))
            .Concat(machine.Alerts.Select(a => Seen(OpsAlertPolicy.ServerSource, a, context)))
            .ToList();

        var now = machine.Now; // the database's clock, read after the other page's
        var why = WhyNotDeliverable(state, token);
        var canTell = state.Enabled && why is null;
        var quiet = OpsAlertPolicy.InQuietHours(calendar.LocalTimeOf(now).Hour, state.QuietFrom, state.QuietUntil);
        var plan = OpsAlertPolicy.Plan(now, seen, await alerts.ReadAsync(cancellationToken).ConfigureAwait(false), canTell, quiet);

        OpsSentMessage? sent = null;
        string? sendError = null;
        var tried = false;
        if (plan.Items.Count > 0 && time.GetUtcNow() >= _sendPausedUntil)
        {
            if (await alerts.AlertMessagesWithinAsync(TimeSpan.FromHours(1), cancellationToken).ConfigureAwait(false) >= OpsAlertPolicy.MostMessagesPerHour)
            {
                if (!_capped)
                {
                    Log.Capped(logger, OpsAlertPolicy.MostMessagesPerHour);
                    _capped = true;
                }
            }
            else
            {
                _capped = false;
                tried = true;
                var body = OpsAlertWords.Message(plan.Items, now, calendar);
                try
                {
                    await api.SendPlainAsync(token!, state.ChatId!.Value, body, silent: !plan.Loud, cancellationToken).ConfigureAwait(false);
                    sent = new OpsSentMessage(OpsMessagePurpose.Alerts, plan.Loud, [.. plan.Items.Select(i => i.Alert.Key)], body);
                }
                catch (TelegramCallException ex)
                {
                    sendError = KindOf(ex.Failure);
                    Log.SendFailed(logger, ex.Failure, plan.Items.Count);
                    if (ex.Failure == TelegramFailure.RateLimited && ex.RetryAfter is { } wait)
                    {
                        _sendPausedUntil = time.GetUtcNow() + wait;
                    }
                    else if (ex.Failure == TelegramFailure.Unauthorized)
                    {
                        await bots.RecordCheckAsync(state.Version, null, null, UnauthorizedError, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        await alerts.SaveRoundAsync(sent is not null ? plan.IfTold : plan.IfNotTold, sent, cancellationToken).ConfigureAwait(false);
        if (tried)
        {
            await bots.RecordSendAsync(sendError, cancellationToken).ConfigureAwait(false);
            _sendFailures = sendError is null ? 0 : _sendFailures + 1;
            _lastSendError = sendError;
        }

        await PingAsync(state, seen.Count(a => a.Level == AlertLevel.Urgent), seen.Count, why, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// healthchecks.io, after a round that ran: "alive" with the round's count, or <c>/fail</c> while the switch is on and the alerts
    /// cannot reach the owner (no chat, a token that does not work, sends failing <see cref="SendFailuresBeforeFail"/> rounds in a row).
    /// The switch off is the owner's choice, not a failure.
    /// </summary>
    private async Task PingAsync(OpsBotState state, int urgent, int alerts, string? why, CancellationToken cancellationToken)
    {
        if (state.SealedPing is not { } sealedPing)
        {
            return;
        }

        if (secrets.OpenPing(sealedPing) is not { } opened || OpsPings.Normalize(opened) is not { } url)
        {
            await bots.RecordPingAsync(KeyError, cancellationToken).ConfigureAwait(false);
            return;
        }

        var failure = !state.Enabled ? null
            : why ?? (_sendFailures >= SendFailuresBeforeFail ? $"telegram {_lastSendError}" : null);
        var body = failure is null
            ? $"ok: {urgent} urgent, {alerts - urgent} warning"
            : $"fail: {failure}";
        var error = await heartbeat.PingAsync(url, failure is not null, body, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            Log.PingFailed(logger, error);
        }

        await bots.RecordPingAsync(error, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why a message cannot be sent now (the switch aside); null when it can.</summary>
    internal static string? WhyNotDeliverable(OpsBotState state, string? token) =>
        state.SealedToken is null ? "no-token"
        : token is null ? KeyError
        : !state.IsChecked ? (state.CheckedVersion == state.Version ? state.CheckError ?? Checking : Checking)
        : state.BotId == state.PlayerBotId ? PlayerBotError
        : state.ChatId is null ? NoChat
        : null;

    private static OpsSeenAlert Seen(string source, MaintenanceAlertLine alert, OpsWordsContext context) =>
        new(source, alert.Kind, alert.Subject, alert.Level == "urgent" ? AlertLevel.Urgent : AlertLevel.Warning, OpsAlertWords.Of(source, alert, context));

    /// <summary>A failure as the page reads it.</summary>
    internal static string KindOf(TelegramFailure failure) => failure switch
    {
        TelegramFailure.Unauthorized => UnauthorizedError,
        TelegramFailure.Conflict => "conflict",
        TelegramFailure.Forbidden => "forbidden",
        TelegramFailure.ChatNotFound => "chat-not-found",
        TelegramFailure.RateLimited => "rate-limited",
        TelegramFailure.BadRequest => "bad-request",
        TelegramFailure.Unreachable => "unreachable",
        TelegramFailure.ServerError => "server-error",
        _ => failure.ToString(),
    };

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

    /// <summary>Lets the lock go (the host's stop; a test hands it to another worker).</summary>
    internal async Task ReleaseLockAsync()
    {
        if (_lock is { } connection)
        {
            _lock = null;
            _bindVersion = null;
            await connection.DisposeAsync().ConfigureAwait(false); // no pool: closing ends the session, and the lock with it
        }
    }

    // A deep link's start parameter: Telegram allows A–Z, a–z, 0–9, "_" and "-", at most 64.
    [GeneratedRegex(@"\A/start ([A-Za-z0-9_-]{1,64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex StartCommand();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram bot key unusable ({Problem}): the operations alerts are closed on this host")]
        public static partial void KeyUnusable(ILogger logger, string problem);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The operations bot's token of version {Version} does not open with this host's key: no alert is sent until the admin sets it again")]
        public static partial void KeyCannotOpen(ILogger logger, int version);

        [LoggerMessage(Level = LogLevel.Information, Message = "Operations bot token version {Version} checked: @{Username}")]
        public static partial void Checked(ILogger logger, int version, string username);

        [LoggerMessage(Level = LogLevel.Information, Message = "The operations bot took its lock: this host judges and tells")]
        public static partial void LockTaken(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "The operations bot bound a chat (token version {Version})")]
        public static partial void Bound(ILogger logger, int version);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The operations bot's binding poll failed: {Kind}")]
        public static partial void ListenFailed(ILogger logger, TelegramFailure kind);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The operations bot bound a chat but could not confirm it there: {Kind}")]
        public static partial void ConfirmFailed(ILogger logger, TelegramFailure kind);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The operations alerts could not be sent ({Kind}): {Count} lines wait for the next round")]
        public static partial void SendFailed(ILogger logger, TelegramFailure kind, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The operations alerts reached their cap of {Most} messages an hour: the rest wait")]
        public static partial void Capped(ILogger logger, int most);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The heartbeat to healthchecks.io failed: {Kind}")]
        public static partial void PingFailed(ILogger logger, string kind);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A turn of the operations bot failed: {Kind}")]
        public static partial void TurnFailed(ILogger logger, string kind);
    }
}
