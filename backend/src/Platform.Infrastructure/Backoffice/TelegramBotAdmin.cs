using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What became of a change on the "Bot Telegram" page.</summary>
public enum TelegramBotAdminOutcome
{
    Done,

    /// <summary>What was pasted is not a bot token (its value is never repeated back, nor logged).</summary>
    NotAToken,

    /// <summary>This host has no TELEGRAM_BOT_KEY: it cannot seal a token.</summary>
    NoKey,

    /// <summary>The bot cannot be turned on before a token is set (ck_telegram_bot_enabled).</summary>
    NoToken,
}

/// <summary>
/// The players' Telegram bot as the "Bot Telegram" page shows it (docs/THIET-KE-XAC-MINH-SDT.md §9; owner 2026-11-24). <see cref="Status"/>
/// is one word the page turns into words: <c>off</c>, <c>no-token</c>, <c>checking</c> (a new token the worker has not checked yet — the old
/// bot's name is NOT shown), <c>key</c> (the hosts' key does not open the token: set it again), <c>unauthorized</c>, <c>not-a-bot</c>,
/// <c>ok</c>. <see cref="Username"/> and <see cref="BotId"/> belong to the current version only. The token never appears here.
/// </summary>
public sealed record TelegramBotView(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("hasToken")] bool HasToken,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("botId")] long? BotId,
    [property: JsonPropertyName("changedAt")] DateTimeOffset? ChangedAt,
    [property: JsonPropertyName("checkedAt")] DateTimeOffset? CheckedAt,
    [property: JsonPropertyName("lastPollAt")] DateTimeOffset? LastPollAt,
    [property: JsonPropertyName("pollError")] string? PollError,
    [property: JsonPropertyName("hostHasKey")] bool HostHasKey);

/// <summary>
/// The admin's side of the players' bot. The admin host connects as backoffice_app and touches identity.telegram_bot only through the
/// SECURITY DEFINER functions of telegram_bot_admin (V490). A token is checked for its shape and SEALED HERE, before any SQL: the function
/// takes the sealed bytes, so the token is never a SQL parameter (nor in a database error). Each change writes audit.event in the same
/// transaction — "token, version N" or "on/off", never the token nor its sealed bytes. Nothing here logs.
/// </summary>
public sealed class TelegramBotAdmin(NpgsqlDataSource dataSource, TelegramTokenSealer sealer)
{
    public async Task<TelegramBotView> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT enabled, has_token, version, changed_at, checked_version, bot_id, username, check_error, checked_at, last_poll_at, poll_error
              FROM identity.admin_telegram_bot()
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("identity.telegram_bot has no row (V490 inserts it).");
        }

        var enabled = reader.GetBoolean(0);
        var hasToken = reader.GetBoolean(1);
        var version = reader.GetInt32(2);
        var changedAt = reader.IsDBNull(3) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(3);
        var current = !reader.IsDBNull(4) && reader.GetInt32(4) == version;
        var botId = current && !reader.IsDBNull(5) ? reader.GetInt64(5) : (long?)null;
        var username = current && !reader.IsDBNull(6) ? reader.GetString(6) : null;
        var error = current && !reader.IsDBNull(7) ? reader.GetString(7) : null;
        var checkedAt = current && !reader.IsDBNull(8) ? reader.GetFieldValue<DateTimeOffset>(8) : (DateTimeOffset?)null;
        var lastPoll = reader.IsDBNull(9) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(9);
        var pollError = reader.IsDBNull(10) ? null : reader.GetString(10);

        var status = !hasToken ? "no-token"
            : !current ? "checking"
            : error is { } reason ? reason
            : !enabled ? "off"
            : "ok";
        return new TelegramBotView(status, enabled, hasToken, version, username, botId, changedAt, checkedAt, lastPoll, pollError, sealer.HasKey);
    }

    /// <summary>A new token (pasted, so spaces and line breaks around it are dropped): checked, sealed, set as a new version, audited.</summary>
    public async Task<TelegramBotAdminOutcome> SetTokenAsync(string? pasted, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        var token = pasted?.Trim();
        if (!TelegramTokens.IsWellFormed(token))
        {
            return TelegramBotAdminOutcome.NotAToken;
        }

        if (!sealer.HasKey)
        {
            return TelegramBotAdminOutcome.NoKey;
        }

        var sealedToken = sealer.Seal(token!);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        int version;
        await using (var command = new NpgsqlCommand("SELECT identity.admin_set_telegram_bot_token($1, $2)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = sealedToken });
            version = (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "telegram.bot.token", "telegram_bot", JsonSerializer.Serialize(new { version }), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return TelegramBotAdminOutcome.Done;
    }

    /// <summary>The switch, audited. On without a token is refused (the table's CHECK decides).</summary>
    public async Task<TelegramBotAdminOutcome> SetEnabledAsync(bool enabled, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = new NpgsqlCommand("SELECT identity.admin_set_telegram_bot_enabled($1, $2)", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = actorUserId });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
            try
            {
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation && ex.ConstraintName == "ck_telegram_bot_enabled")
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                return TelegramBotAdminOutcome.NoToken;
            }
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "telegram.bot.switch", "telegram_bot", JsonSerializer.Serialize(new { enabled }), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return TelegramBotAdminOutcome.Done;
    }
}
