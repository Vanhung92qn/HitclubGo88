using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Time;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A player's link as the page shows it: the number in full (a superadmin) or masked (<c>*****45678</c>).
/// <see cref="TelegramUserId"/> is null when the number was activated through the player's inbox, not through the bot (V824).
/// </summary>
public sealed record PhoneLinkView(string Phone, long? TelegramUserId, DateTimeOffset LinkedAt);

/// <summary>
/// One link or unlink of a player. <see cref="Kind"/>: 1 linked · 2 unlinked by the player · 3 unlinked by an admin (who, why, and the
/// bot's notice to the number's owner: 0 to send · 1 sent · 2 could not be sent · 3 too old to send).
/// </summary>
/// <remarks><see cref="TelegramUserId"/> is null for a link or unlink that did not go through the bot (V824).</remarks>
public sealed record PhoneEventView(
    long Id, short Kind, string Phone, long? TelegramUserId, DateTimeOffset At, long? AdminId, string? Reason, short? Notice, DateTimeOffset? NoticeAt);

/// <summary>A player's phone on the admin's page: whether the numbers are in full, the link (none: no number) and its events, newest first.</summary>
public sealed record PlayerPhoneView(bool Full, PhoneLinkView? Link, IReadOnlyList<PhoneEventView> Events);

public enum PhoneUnlinkOutcome
{
    /// <summary>The link removed, its event written and audited.</summary>
    Unlinked,

    /// <summary>The player has no link (removed already, or never made): nothing written.</summary>
    NotLinked,

    /// <summary>No reason, or more than <see cref="PhoneAdmin.MostReason"/> characters: nothing written.</summary>
    BadReason,
}

public sealed record PhoneUnlinkResult(PhoneUnlinkOutcome Outcome, long? EventId = null, string? Phone = null);

/// <summary>What the bot and the players did in one business day (V491 identity.admin_phone_stats).</summary>
public sealed record PhoneDayStats(
    DateOnly Day, long LinkCodes, long LinkCodesUsed, long UnlinkCodes, long UnlinkCodesUsed, long CodesDead, long CodesUndelivered,
    long Links, long PlayerUnlinks, long AdminUnlinks);

/// <summary>
/// The admin's view of the players' phones (docs/THIET-KE-XAC-MINH-SDT.md §9, Phase 2), connected as backoffice_app and only through
/// V491's definer functions (phone_admin): a player's link and events, the admin's unlink (with a reason, audited in the same
/// transaction; the worker tells the number's owner), and the bot's business day. A number is in full only for a superadmin (the owner's
/// choice, 2026-11-25); the caller says which.
/// </summary>
public sealed class PhoneAdmin(NpgsqlDataSource dataSource, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>The longest reason, once trimmed (V491 ck_phone_event_reason).</summary>
    public const int MostReason = 500;

    public async Task<PlayerPhoneView> ReadAsync(long playerId, bool full, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        PhoneLinkView? link = null;
        await using (var read = new NpgsqlCommand("SELECT phone, telegram_user_id, linked_at FROM identity.admin_phone_links($1)", connection))
        {
            read.Parameters.Add(new NpgsqlParameter { Value = playerId, NpgsqlDbType = NpgsqlDbType.Bigint });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                link = new PhoneLinkView(
                    Shown(reader.GetString(0), full),
                    reader.IsDBNull(1) ? null : reader.GetInt64(1),
                    reader.GetFieldValue<DateTimeOffset>(2));
            }
        }

        var events = new List<PhoneEventView>();
        await using (var read = new NpgsqlCommand(
            "SELECT id, kind, phone, telegram_user_id, at, admin_id, reason, notice, notice_at FROM identity.admin_phone_events($1)", connection))
        {
            read.Parameters.Add(new NpgsqlParameter { Value = playerId, NpgsqlDbType = NpgsqlDbType.Bigint });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                events.Add(new PhoneEventView(
                    reader.GetInt64(0),
                    reader.GetInt16(1),
                    Shown(reader.GetString(2), full),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.GetFieldValue<DateTimeOffset>(4),
                    reader.IsDBNull(5) ? null : reader.GetInt64(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetInt16(7),
                    reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8)));
            }
        }

        return new PlayerPhoneView(full, link, events);
    }

    /// <summary>
    /// Removes the player's link: the event (kind 3, the bot's notice to send) and the audit row in one transaction. The audit holds the
    /// player, the event, the number masked and the reason's length — never the full number nor the reason.
    /// </summary>
    public async Task<PhoneUnlinkResult> UnlinkAsync(long playerId, string? reason, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MostReason)
        {
            return new PhoneUnlinkResult(PhoneUnlinkOutcome.BadReason);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        long eventId;
        string phone;
        await using (var unlink = new NpgsqlCommand("SELECT event_id, phone FROM identity.admin_unlink_phone($1, $2, $3, $4)", connection, transaction))
        {
            unlink.Parameters.Add(new NpgsqlParameter { Value = actorUserId, NpgsqlDbType = NpgsqlDbType.Bigint });
            unlink.Parameters.Add(new NpgsqlParameter { Value = playerId, NpgsqlDbType = NpgsqlDbType.Bigint });
            unlink.Parameters.Add(new NpgsqlParameter { Value = trimmed, NpgsqlDbType = NpgsqlDbType.Text });
            unlink.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow(), NpgsqlDbType = NpgsqlDbType.TimestampTz });
            await using var reader = await unlink.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                await reader.DisposeAsync().ConfigureAwait(false);
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new PhoneUnlinkResult(PhoneUnlinkOutcome.NotLinked);
            }

            eventId = reader.GetInt64(0);
            phone = reader.GetString(1);
        }

        // The number masked and the reason's length only: the full number and the reason are in the event already (the lead, 2026-11-25).
        var masked = PhoneNumbers.Masked(phone);
        var detail = JsonSerializer.Serialize(new AuditDetail(playerId, eventId, masked, trimmed.Length));
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "player.phone.unlink", "player:" + playerId.ToString(CultureInfo.InvariantCulture),
            detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new PhoneUnlinkResult(PhoneUnlinkOutcome.Unlinked, eventId, masked);
    }

    /// <summary>The business day of now (BusinessCalendar, CLAUDE.md rule 14) from its start to the next day's.</summary>
    public async Task<PhoneDayStats> TodayAsync(CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(time.GetUtcNow());
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT link_codes, link_codes_used, unlink_codes, unlink_codes_used, codes_dead, codes_undelivered, links, player_unlinks, admin_unlinks
              FROM identity.admin_phone_stats($1, $2)
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { Value = calendar.StartOf(day), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        command.Parameters.Add(new NpgsqlParameter { Value = calendar.StartOf(day.AddDays(1)), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("identity.admin_phone_stats returned no row.");
        }

        return new PhoneDayStats(
            day, reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5),
            reader.GetInt64(6), reader.GetInt64(7), reader.GetInt64(8));
    }

    /// <summary>The number as the page shows it: <c>0912345678</c> in full, else <c>*****45678</c>.</summary>
    private static string Shown(string stored, bool full) => full ? PhoneNumbers.Local(stored) : PhoneNumbers.Masked(stored);

    private sealed record AuditDetail(
        [property: JsonPropertyName("player")] long Player,
        [property: JsonPropertyName("event")] long Event,
        [property: JsonPropertyName("phone")] string Phone,
        [property: JsonPropertyName("reasonLength")] int ReasonLength);
}
