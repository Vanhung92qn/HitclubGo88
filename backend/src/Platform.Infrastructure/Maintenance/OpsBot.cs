using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// The operations bot's token and healthchecks.io's ping URL, sealed under the hosts' TELEGRAM_BOT_KEY (<see cref="SealedSecrets"/>), each
/// with a purpose of its own: neither opens as the other, nor as the players' bot's token. Without the key nothing is sealed or opened —
/// the alerts are then closed (rule 16), never sent some other way.
/// </summary>
public sealed class OpsSecrets(TelegramOptions options)
{
    private static readonly byte[] TokenPurpose = "platform/ops-bot-token/v1"u8.ToArray();
    private static readonly byte[] PingPurpose = "platform/ops-ping-url/v1"u8.ToArray();

    /// <summary>Whether this host holds the key.</summary>
    public bool HasKey => options.BotKey is not null;

    public byte[] SealToken(string token) => SealedSecrets.Seal(KeyOrThrow(), TokenPurpose, token);

    /// <summary>The token, or null when it does not open under this host's key.</summary>
    public string? OpenToken(byte[] sealedToken) => options.BotKey is { } key ? SealedSecrets.Open(key, TokenPurpose, sealedToken) : null;

    public byte[] SealPing(string url) => SealedSecrets.Seal(KeyOrThrow(), PingPurpose, url);

    /// <summary>The ping URL, or null when it does not open under this host's key.</summary>
    public string? OpenPing(byte[] sealedUrl) => options.BotKey is { } key ? SealedSecrets.Open(key, PingPurpose, sealedUrl) : null;

    private byte[] KeyOrThrow() => options.BotKey ?? throw new InvalidOperationException("No Telegram bot key: nothing can be sealed.");
}

/// <summary>
/// healthchecks.io's ping URLs, the only ones taken (a check's URL is a key: whoever pings it says "alive"): https, the host hc-ping.com,
/// and either a check's UUID or a project's ping key and a check's slug. Nothing else is ever pinged — a pasted URL of another host
/// would carry the worker's heartbeat somewhere else.
/// </summary>
public static partial class OpsPings
{
    public const string Origin = "https://hc-ping.com/";

    /// <summary>The URL as pasted, spaces and line breaks around it dropped, when it is one of healthchecks.io's; null otherwise.</summary>
    public static string? Normalize(string? pasted) =>
        pasted?.Trim() is { Length: > 0 } url && (ByUuid().IsMatch(url) || BySlug().IsMatch(url)) ? url : null;

    /// <summary>The part after <see cref="Origin"/> ("&lt;uuid&gt;" or "&lt;ping key&gt;/&lt;slug&gt;"), of a URL <see cref="Normalize"/> took.</summary>
    public static string PathOf(string url)
    {
        if (Normalize(url) != url)
        {
            throw new ArgumentException("Not a healthchecks.io ping URL.", nameof(url));
        }

        return url[Origin.Length..];
    }

    // \z, not $: in .NET "$" also matches before a final "\n".
    [GeneratedRegex(@"\Ahttps://hc-ping\.com/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ByUuid();

    [GeneratedRegex(@"\Ahttps://hc-ping\.com/[A-Za-z0-9_-]{22}/[a-z0-9-]{1,100}\z", RegexOptions.CultureInvariant)]
    private static partial Regex BySlug();
}

/// <summary>
/// report.ops_bot as the worker reads it (V556), with the database's clock and the players' bot's id when that bot is checked. The sealed
/// token and ping URL are opened only by a host holding the key. Never logged: there is no ToString that shows them.
/// </summary>
public sealed class OpsBotState
{
    public required DateTimeOffset Now { get; init; }

    public required bool Enabled { get; init; }

    public int Version { get; init; }

    public byte[]? SealedToken { get; init; }

    public int? CheckedVersion { get; init; }

    public long? BotId { get; init; }

    public string? Username { get; init; }

    public string? CheckError { get; init; }

    public DateTimeOffset? CheckedAt { get; init; }

    /// <summary>The SHA-256 of a binding's code, while it is live (null when there is none, or it expired).</summary>
    public byte[]? LiveBindHash { get; init; }

    public long? ChatId { get; init; }

    public byte[]? SealedPing { get; init; }

    public int QuietFrom { get; init; } = 23;

    public int QuietUntil { get; init; } = 7;

    public DateTimeOffset? TestAskedAt { get; init; }

    public DateTimeOffset? TestDoneAt { get; init; }

    public DateTimeOffset? SendFailingSince { get; init; }

    /// <summary>The players' bot's id, when the worker found its current token good (identity.telegram_bot).</summary>
    public long? PlayerBotId { get; init; }

    /// <summary>Whether getMe answered for the token of the current version.</summary>
    public bool IsChecked => CheckedVersion == Version && Username is not null && CheckError is null;

    /// <summary>A test the page asked for that is not done yet.</summary>
    public bool TestDue => TestAskedAt is { } asked && (TestDoneAt is not { } done || done < asked);

    public override string ToString() => $"OpsBot(v{Version}, enabled {Enabled}, @{Username ?? "-"}, chat {(ChatId is null ? "none" : "bound")})";
}

/// <summary>Reads report.ops_bot and writes what the worker learns and does (V556); the admin's page writes the rest through its own functions.</summary>
public sealed class OpsBotStore(NpgsqlDataSource dataSource)
{
    public async Task<OpsBotState> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT clock_timestamp(), b.enabled, b.version, b.token_sealed, b.checked_version, b.bot_id, b.username, b.check_error, b.checked_at,
                   CASE WHEN b.bind_expires_at > clock_timestamp() THEN b.bind_hash END, b.chat_id, b.ping_sealed, b.quiet_from, b.quiet_until,
                   b.test_asked_at, b.test_done_at, b.send_failing_since,
                   (SELECT t.bot_id FROM identity.telegram_bot AS t
                     WHERE t.only_row AND t.checked_version = t.version AND t.check_error IS NULL)
              FROM report.ops_bot AS b
             WHERE b.only_row
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("report.ops_bot has no row (V556 inserts it).");
        }

        return new OpsBotState
        {
            Now = reader.GetFieldValue<DateTimeOffset>(0),
            Enabled = reader.GetBoolean(1),
            Version = reader.GetInt32(2),
            SealedToken = reader.IsDBNull(3) ? null : reader.GetFieldValue<byte[]>(3),
            CheckedVersion = reader.IsDBNull(4) ? null : reader.GetInt32(4),
            BotId = reader.IsDBNull(5) ? null : reader.GetInt64(5),
            Username = reader.IsDBNull(6) ? null : reader.GetString(6),
            CheckError = reader.IsDBNull(7) ? null : reader.GetString(7),
            CheckedAt = reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
            LiveBindHash = reader.IsDBNull(9) ? null : reader.GetFieldValue<byte[]>(9),
            ChatId = reader.IsDBNull(10) ? null : reader.GetInt64(10),
            SealedPing = reader.IsDBNull(11) ? null : reader.GetFieldValue<byte[]>(11),
            QuietFrom = reader.GetInt16(12),
            QuietUntil = reader.GetInt16(13),
            TestAskedAt = reader.IsDBNull(14) ? null : reader.GetFieldValue<DateTimeOffset>(14),
            TestDoneAt = reader.IsDBNull(15) ? null : reader.GetFieldValue<DateTimeOffset>(15),
            SendFailingSince = reader.IsDBNull(16) ? null : reader.GetFieldValue<DateTimeOffset>(16),
            PlayerBotId = reader.IsDBNull(17) ? null : reader.GetInt64(17),
        };
    }

    /// <summary>
    /// What getMe said of the token of <paramref name="version"/> (the bot, or why it is not good), written only while that version is
    /// the current one: a check that finishes after the admin set a newer token is dropped. True when written.
    /// </summary>
    public async Task<bool> RecordCheckAsync(int version, long? botId, string? username, string? error, CancellationToken cancellationToken)
    {
        if ((username is null) == (error is null) || (username is not null && botId is null))
        {
            throw new ArgumentException("A check is either a bot (id and username) or an error.");
        }

        await using var command = dataSource.CreateCommand(
            """
            UPDATE report.ops_bot
               SET checked_version = $1, bot_id = $2, username = $3, check_error = $4, checked_at = clock_timestamp()
             WHERE only_row AND version = $1
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = version });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)botId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)username ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)error ?? DBNull.Value });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Binds <paramref name="chatId"/> — only for the token of <paramref name="version"/> and the binding of <paramref name="bindHash"/>, while
    /// it is live: a newer token or binding, or an expired one, binds nothing (rule 18: a conditional UPDATE, one row). True when bound.
    /// </summary>
    public async Task<bool> BindAsync(int version, byte[] bindHash, long chatId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            UPDATE report.ops_bot
               SET chat_id = $3, chat_bound_at = clock_timestamp(), bind_hash = NULL, bind_expires_at = NULL
             WHERE only_row AND version = $1 AND bind_hash = $2 AND bind_expires_at > clock_timestamp()
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = version });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = bindHash });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = chatId });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>A message delivered (null) or not (the kind of failure): the page's "last sent" and "failing since".</summary>
    public async Task RecordSendAsync(string? error, CancellationToken cancellationToken)
    {
        await using var command = error is null
            ? dataSource.CreateCommand(
                "UPDATE report.ops_bot SET last_sent_at = clock_timestamp(), send_error = NULL, send_failing_since = NULL WHERE only_row")
            : dataSource.CreateCommand(
                "UPDATE report.ops_bot SET send_error = $1, send_failing_since = coalesce(send_failing_since, clock_timestamp()) WHERE only_row");
        if (error is not null)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = error });
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The test asked at <paramref name="askedAt"/> is done (delivered, or the kind of failure); a newer ask stays due.</summary>
    public async Task RecordTestAsync(DateTimeOffset askedAt, string? error, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "UPDATE report.ops_bot SET test_done_at = clock_timestamp(), test_error = $2 WHERE only_row AND test_asked_at = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = askedAt });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)error ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>healthchecks.io answered (null) or not (the kind of failure).</summary>
    public async Task RecordPingAsync(string? error, CancellationToken cancellationToken)
    {
        await using var command = error is null
            ? dataSource.CreateCommand("UPDATE report.ops_bot SET last_ping_at = clock_timestamp(), ping_error = NULL WHERE only_row")
            : dataSource.CreateCommand("UPDATE report.ops_bot SET ping_error = $1 WHERE only_row");
        if (error is not null)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = error });
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
