using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What became of a change on the page "Cảnh báo vận hành".</summary>
public enum OpsAlertAdminOutcome
{
    Done,

    /// <summary>What was pasted is not a bot token (its value is never repeated back, nor logged).</summary>
    NotAToken,

    /// <summary>The token is the players' bot's: two pollers of one bot would steal each other's updates.</summary>
    PlayerBot,

    /// <summary>This host has no TELEGRAM_BOT_KEY: it cannot seal a token or a ping URL.</summary>
    NoKey,

    /// <summary>There is no token yet.</summary>
    NoToken,

    /// <summary>The worker has not found the token good yet (no bot name to link to).</summary>
    NotChecked,

    /// <summary>No chat is bound: nothing to turn on, nothing to test.</summary>
    NoChat,

    /// <summary>Not one of healthchecks.io's ping URLs (https://hc-ping.com/…).</summary>
    NotAPingUrl,

    /// <summary>Quiet hours out of 0–23.</summary>
    BadHours,
}

/// <summary>
/// The operations bot as the page shows it. <see cref="Status"/> is one word the page words: <c>no-token</c>, <c>checking</c> (a new token
/// the worker has not checked yet), <c>key</c> (the hosts' key does not open it), <c>unauthorized</c>, <c>not-a-bot</c>, <c>player-bot</c>,
/// <c>no-chat</c>, <c>off</c>, <c>ok</c>. <see cref="Username"/> belongs to the current version only. Never the token, the chat's id, the
/// binding's code or the ping URL — only whether there are ones.
/// </summary>
public sealed record OpsBotView(
    [property: JsonPropertyName("now")] DateTimeOffset Now,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("hasToken")] bool HasToken,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("changedAt")] DateTimeOffset? ChangedAt,
    [property: JsonPropertyName("checkedAt")] DateTimeOffset? CheckedAt,
    [property: JsonPropertyName("bindExpiresAt")] DateTimeOffset? BindExpiresAt,
    [property: JsonPropertyName("chatBound")] bool ChatBound,
    [property: JsonPropertyName("chatBoundAt")] DateTimeOffset? ChatBoundAt,
    [property: JsonPropertyName("hasPing")] bool HasPing,
    [property: JsonPropertyName("pingChangedAt")] DateTimeOffset? PingChangedAt,
    [property: JsonPropertyName("lastPingAt")] DateTimeOffset? LastPingAt,
    [property: JsonPropertyName("pingError")] string? PingError,
    [property: JsonPropertyName("quietFrom")] int QuietFrom,
    [property: JsonPropertyName("quietUntil")] int QuietUntil,
    [property: JsonPropertyName("testAskedAt")] DateTimeOffset? TestAskedAt,
    [property: JsonPropertyName("testDoneAt")] DateTimeOffset? TestDoneAt,
    [property: JsonPropertyName("testError")] string? TestError,
    [property: JsonPropertyName("lastSentAt")] DateTimeOffset? LastSentAt,
    [property: JsonPropertyName("sendError")] string? SendError,
    [property: JsonPropertyName("sendFailingSince")] DateTimeOffset? SendFailingSince,
    [property: JsonPropertyName("hostHasKey")] bool HostHasKey);

/// <summary>An alert open now, as the worker last judged it: level "urgent" or "warning"; told at what level and when (null: not yet).</summary>
public sealed record OpsAlertLine(
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("subject")] string? Subject,
    [property: JsonPropertyName("level")] string Level,
    [property: JsonPropertyName("words")] string Words,
    [property: JsonPropertyName("firstSeenAt")] DateTimeOffset FirstSeenAt,
    [property: JsonPropertyName("lastSeenAt")] DateTimeOffset LastSeenAt,
    [property: JsonPropertyName("absent")] int Absent,
    [property: JsonPropertyName("toldLevel")] string? ToldLevel,
    [property: JsonPropertyName("toldAt")] DateTimeOffset? ToldAt);

/// <summary>A message the bot delivered: "alerts", "test" or "bound"; with or without a sound; how many alerts it told; its text.</summary>
public sealed record OpsMessageLine(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("sentAt")] DateTimeOffset SentAt,
    [property: JsonPropertyName("purpose")] string Purpose,
    [property: JsonPropertyName("loud")] bool Loud,
    [property: JsonPropertyName("alerts")] int Alerts,
    [property: JsonPropertyName("body")] string Body);

/// <summary>The policy the page explains, from the code that applies it.</summary>
public sealed record OpsAlertRules(
    [property: JsonPropertyName("warningSightings")] int WarningSightings,
    [property: JsonPropertyName("resolveAfter")] int ResolveAfter,
    [property: JsonPropertyName("mostMessagesPerHour")] int MostMessagesPerHour,
    [property: JsonPropertyName("urgentRemindHours")] double UrgentRemindHours,
    [property: JsonPropertyName("warningRemindHours")] double WarningRemindHours,
    [property: JsonPropertyName("roundSeconds")] double RoundSeconds);

/// <summary>The page "Cảnh báo vận hành": the bot, the alerts open now, the newest messages, the policy.</summary>
public sealed record OpsAlertsView(
    [property: JsonPropertyName("bot")] OpsBotView Bot,
    [property: JsonPropertyName("alerts")] IReadOnlyList<OpsAlertLine> Alerts,
    [property: JsonPropertyName("messages")] IReadOnlyList<OpsMessageLine> Messages,
    [property: JsonPropertyName("rules")] OpsAlertRules Rules);

/// <summary>A binding started: the link the admin opens on the phone that will get the alerts, live until <see cref="ExpiresAt"/>.</summary>
public sealed record OpsBindStarted(
    [property: JsonPropertyName("link")] string Link,
    [property: JsonPropertyName("expiresAt")] DateTimeOffset ExpiresAt)
{
    /// <summary>Never shows the link: its code binds a chat.</summary>
    public override string ToString() => "OpsBindStarted";
}

/// <summary>
/// The admin's side of the operations alerts (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, V556). The admin host connects as backoffice_app and
/// touches report.ops_bot only through the SECURITY DEFINER functions of ops_alert_admin. A token or a ping URL is checked for its shape
/// and SEALED HERE, before any SQL — the functions take sealed bytes, so neither is ever a SQL parameter (nor in a database error); a
/// binding's code is stored as its SHA-256 only. Each change writes audit.event in the same transaction, never the token, the URL or the
/// code. Nothing here logs.
/// </summary>
public sealed class OpsAlertAdmin(NpgsqlDataSource dataSource, OpsSecrets secrets)
{
    /// <summary>The newest messages the page lists.</summary>
    public const int MessagesShown = 30;

    public async Task<OpsAlertsView> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var bot = await ReadBotAsync(connection, null, cancellationToken).ConfigureAwait(false);

        var alerts = new List<OpsAlertLine>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT a.source, a.kind, a.subject, a.level, a.words, a.first_seen_at, a.last_seen_at, a.absent_streak, a.announced_level, a.announced_at
              FROM report.ops_alert AS a
             ORDER BY a.level DESC, a.first_seen_at, a.key
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                alerts.Add(new OpsAlertLine(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    LevelWord(reader.GetInt16(3)),
                    reader.GetString(4),
                    reader.GetFieldValue<DateTimeOffset>(5),
                    reader.GetFieldValue<DateTimeOffset>(6),
                    reader.GetInt32(7),
                    reader.IsDBNull(8) ? null : LevelWord(reader.GetInt16(8)),
                    reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9)));
            }
        }

        var messages = new List<OpsMessageLine>();
        await using (var command = new NpgsqlCommand(
            "SELECT m.id, m.sent_at, m.purpose, m.loud, cardinality(m.keys), m.body FROM report.ops_alert_message AS m ORDER BY m.id DESC LIMIT $1",
            connection))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MessagesShown });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                messages.Add(new OpsMessageLine(
                    reader.GetInt64(0),
                    reader.GetFieldValue<DateTimeOffset>(1),
                    reader.GetInt16(2) switch { 1 => "alerts", 2 => "test", _ => "bound" },
                    reader.GetBoolean(3),
                    reader.GetInt32(4),
                    reader.GetString(5)));
            }
        }

        return new OpsAlertsView(bot, alerts, messages, new OpsAlertRules(
            OpsAlertPolicy.WarningSightings,
            OpsAlertPolicy.ResolveAfter,
            OpsAlertPolicy.MostMessagesPerHour,
            OpsAlertPolicy.UrgentRemindEvery.TotalHours,
            OpsAlertPolicy.WarningRemindEvery.TotalHours,
            OpsAlertTimings.Production.RoundEvery.TotalSeconds));
    }

    /// <summary>
    /// A new token (pasted: spaces and line breaks around it dropped): checked, refused when it is the players' bot's (its id is the token's
    /// digits before the colon), sealed, set as a new version — which forgets the chat and turns the switch off — and audited.
    /// </summary>
    public async Task<OpsAlertAdminOutcome> SetTokenAsync(string? pasted, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        var token = pasted?.Trim();
        if (!TelegramTokens.IsWellFormed(token))
        {
            return OpsAlertAdminOutcome.NotAToken;
        }

        if (!secrets.HasKey)
        {
            return OpsAlertAdminOutcome.NoKey;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var players = new NpgsqlCommand("SELECT bot_id FROM identity.admin_telegram_bot()", connection, transaction))
        {
            if (await players.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long playerBot && playerBot == TelegramTokens.BotIdOf(token!))
            {
                return OpsAlertAdminOutcome.PlayerBot;
            }
        }

        int version;
        await using (var command = new NpgsqlCommand("SELECT report.admin_set_ops_bot_token($1, $2)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = secrets.SealToken(token!) });
            version = (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await AuditAsync(connection, transaction, actorUserId, "ops.bot.token", new { version }, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return OpsAlertAdminOutcome.Done;
    }

    /// <summary>The switch, audited. On needs a token and a chat bound.</summary>
    public async Task<OpsAlertAdminOutcome> SetEnabledAsync(bool enabled, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await CallAsync(connection, transaction, "SELECT report.admin_set_ops_bot_enabled($1, $2)", actorUserId, enabled, cancellationToken).ConfigureAwait(false))
        {
            var bot = await ReadBotAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return bot.HasToken ? OpsAlertAdminOutcome.NoChat : OpsAlertAdminOutcome.NoToken;
        }

        await AuditAsync(connection, transaction, actorUserId, "ops.bot.switch", new { enabled }, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return OpsAlertAdminOutcome.Done;
    }

    /// <summary>
    /// A binding: a one-time code (24 random bytes, base64url) whose SHA-256 the database keeps for 15 minutes, and the link
    /// <c>https://t.me/&lt;bot&gt;?start=&lt;code&gt;</c> the admin opens on the phone that will get the alerts; the worker binds the chat
    /// the code comes from. Needs a token the worker found good (the bot's name).
    /// </summary>
    public async Task<(OpsAlertAdminOutcome Outcome, OpsBindStarted? Started)> StartBindAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var bot = await ReadBotAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (!bot.HasToken)
        {
            return (OpsAlertAdminOutcome.NoToken, null);
        }

        if (bot.Username is not { } username || bot.Status is "checking" or "key" or "unauthorized" or "not-a-bot" or "player-bot")
        {
            return (OpsAlertAdminOutcome.NotChecked, null);
        }

        var code = Base64Url(RandomNumberGenerator.GetBytes(24));
        DateTimeOffset? until;
        await using (var command = new NpgsqlCommand("SELECT report.admin_start_ops_bot_bind($1, $2)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = SHA256.HashData(Encoding.UTF8.GetBytes(code)) });
            until = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is DateTime at
                ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))
                : null;
        }

        if (until is not { } expiresAt)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return (OpsAlertAdminOutcome.NoToken, null);
        }

        await AuditAsync(connection, transaction, actorUserId, "ops.bot.bind", new { expiresAt }, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return (OpsAlertAdminOutcome.Done, new OpsBindStarted($"https://t.me/{username}?start={code}", expiresAt));
    }

    /// <summary>The chat forgotten (and the switch off), audited.</summary>
    public async Task<OpsAlertAdminOutcome> UnbindAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = new NpgsqlCommand("SELECT report.admin_unbind_ops_bot($1)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, "ops.bot.unbind", new { }, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return OpsAlertAdminOutcome.Done;
    }

    /// <summary>healthchecks.io's ping URL (pasted), sealed; empty takes it away. Audited as set or taken away, never the URL.</summary>
    public async Task<OpsAlertAdminOutcome> SetPingAsync(string? pasted, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        byte[]? sealedUrl = null;
        if (!string.IsNullOrWhiteSpace(pasted))
        {
            if (OpsPings.Normalize(pasted) is not { } url)
            {
                return OpsAlertAdminOutcome.NotAPingUrl;
            }

            if (!secrets.HasKey)
            {
                return OpsAlertAdminOutcome.NoKey;
            }

            sealedUrl = secrets.SealPing(url);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = new NpgsqlCommand("SELECT report.admin_set_ops_ping($1, $2)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)sealedUrl ?? DBNull.Value });
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, "ops.ping.set", new { set = sealedUrl is not null }, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return OpsAlertAdminOutcome.Done;
    }

    /// <summary>The quiet hours (Vietnam's, 0–23; equal: none), audited.</summary>
    public async Task<OpsAlertAdminOutcome> SetQuietHoursAsync(int from, int until, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (from is < 0 or > 23 || until is < 0 or > 23)
        {
            return OpsAlertAdminOutcome.BadHours;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = new NpgsqlCommand("SELECT report.admin_set_ops_quiet_hours($1, $2, $3)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)from });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)until });
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(connection, transaction, actorUserId, "ops.quiet", new { from, until }, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return OpsAlertAdminOutcome.Done;
    }

    /// <summary>A test message, sent by the worker within seconds (even while the switch is off), audited. Needs a token and a chat.</summary>
    public async Task<OpsAlertAdminOutcome> AskTestAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        bool asked;
        await using (var command = new NpgsqlCommand("SELECT report.admin_ask_ops_test($1)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            asked = (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        if (!asked)
        {
            var bot = await ReadBotAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return bot.HasToken ? OpsAlertAdminOutcome.NoChat : OpsAlertAdminOutcome.NoToken;
        }

        await AuditAsync(connection, transaction, actorUserId, "ops.test", new { }, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return OpsAlertAdminOutcome.Done;
    }

    private async Task<OpsBotView> ReadBotAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT db_now, enabled, has_token, version, changed_at, checked_version, username, check_error, checked_at, bind_expires_at,
                   chat_bound, chat_bound_at, has_ping, ping_changed_at, last_ping_at, ping_error, quiet_from, quiet_until, test_asked_at,
                   test_done_at, test_error, last_sent_at, send_error, send_failing_since
              FROM report.admin_ops_bot()
            """, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("report.ops_bot has no row (V556 inserts it).");
        }

        DateTimeOffset? At(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);
        string? Text(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

        var now = reader.GetFieldValue<DateTimeOffset>(0);
        var enabled = reader.GetBoolean(1);
        var hasToken = reader.GetBoolean(2);
        var version = reader.GetInt32(3);
        var current = !reader.IsDBNull(5) && reader.GetInt32(5) == version;
        var username = current ? Text(6) : null;
        var error = current ? Text(7) : null;
        var bindExpires = At(9);
        var chatBound = reader.GetBoolean(10);
        var status = !hasToken ? "no-token"
            : !current ? "checking"
            : error is { } reason ? reason
            : !chatBound ? "no-chat"
            : !enabled ? "off"
            : "ok";
        return new OpsBotView(
            now, status, enabled, hasToken, version, username, At(4), current ? At(8) : null,
            bindExpires is { } expires && expires > now ? expires : null,
            chatBound, At(11), reader.GetBoolean(12), At(13), At(14), Text(15),
            reader.GetInt16(16), reader.GetInt16(17), At(18), At(19), Text(20), At(21), Text(22), At(23), secrets.HasKey);
    }

    private static async Task<bool> CallAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, long actorUserId, bool value, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static Task AuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long actorUserId, string action, object detail, IPAddress? ip, CancellationToken cancellationToken) =>
        BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, "ops_bot", JsonSerializer.Serialize(detail), ip, cancellationToken);

    private static string LevelWord(short level) => level == (short)AlertLevel.Urgent ? "urgent" : "warning";

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
