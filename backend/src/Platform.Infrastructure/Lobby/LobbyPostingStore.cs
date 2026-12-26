using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;

namespace Platform.Infrastructure.Lobby;

/// <summary>One posting order as the worker read it (<c>game.lobby_post_order</c>, V480).</summary>
public sealed record LobbyPostOrder(
    long Id, short Kind, string? Title, string? Content, string? Url, long? TargetNewsId, short? Audience, string[]? Usernames, string CreatedBy,
    long? TargetOrderId = null);

/// <summary>One active news schedule as the worker read it (<c>game.lobby_news_schedule</c>, V480).</summary>
public sealed record LobbyNewsSchedule(
    long Id, string Title, string Content, string? Url, short Cadence, DateTimeOffset? RunAt, short? MinuteOfDay, short? DayOfWeek,
    int GraceMinutes, long? LastNewsId, string CreatedBy);

/// <summary>What carrying one unit of a posting order came to.</summary>
public enum LobbyPostResult
{
    /// <summary>The order is answered (status done): a news published/retracted, or a mail send with no recipients left.</summary>
    Finished,

    /// <summary>A mail send delivered a batch and more recipients remain: the order stays to carry out, continued next pass.</summary>
    MoreToDo,

    /// <summary>The order was not waiting any more when its answer was written (another pass finished it): nothing done here.</summary>
    NotWaiting,
}

/// <summary>
/// Carries out the admin's news/mail posting orders and fires its news schedules (V480; docs/HOP-DONG-TAI-KHOAN-SANH.md §3) in the
/// worker — the process that holds V035's lobby grants; the admin host only writes orders. No money, no ledger. Each unit of work is
/// ONE transaction that writes the lobby (through <see cref="LobbyNews"/>/<see cref="LobbyMailbox"/>'s connection overloads, so the
/// publish/send and the order's answer commit together — a crash never leaves one without the other), and:
/// <list type="bullet">
/// <item>a publish/retract order answers itself by a conditional update of a row still to carry out (CLAUDE.md rule 18);</item>
/// <item>a mail send writes one delivery marker per (order, player) — the UNIQUE (order_id, player_id) is the exactly-once guarantee
///   (rule 3), re-derived across restarts by the recipient's absence, never the cursor;</item>
/// <item>a recall (V832) hides the mails of a named send and marks each delivery <c>recalled_at</c> in the same transaction — the same
///   guarantee, re-derived by the marker's absence; each player's lobbies are told inside it, so a bell lit by the mail falls;</item>
/// <item>a scheduled publish writes one fire marker per (schedule, fire slot) — the UNIQUE (schedule_id, fire_slot) is its exactly-once
///   guarantee — and retracts the schedule's previous copy in the same transaction (a repeating schedule keeps ONE shown copy, so it
///   cannot fill the 20-slot window over time).</item>
/// </list>
/// A missed fire is published only when it is the most recent and within the schedule's grace; older, it is recorded skipped, never
/// backfilled. Business instants come from <see cref="BusinessCalendar"/> (Asia/Ho_Chi_Minh, CLAUDE.md rule 14).
/// </summary>
public sealed partial class LobbyPostingStore(NpgsqlDataSource dataSource, BusinessCalendar calendar, ILogger<LobbyPostingStore> logger)
{
    public const short KindPublishNews = 1;
    public const short KindRetractNews = 2;
    public const short KindSendMail = 3;
    public const short KindRecallMail = 4;
    public const short AudienceList = 1;
    public const short AudienceAll = 2;
    private const short CadenceOnce = 1;
    private const short CadenceDaily = 2;
    private const short CadenceWeekly = 3;

    /// <summary>Recipients a mail send delivers in one transaction: a small prod sends to all of them in one pass.</summary>
    public const int MailBatch = 500;

    /// <summary>Failed attempts after which an order is refused (V481, 2e): a deterministic error must not retry forever at the queue head.</summary>
    public const int MostAttempts = 10;

    /// <summary>
    /// Counts one failed attempt of an order; at <see cref="MostAttempts"/> it refuses the order (status 3) with a note, so a
    /// deterministic programming error does not retry every pass forever and block the oldest-first head of the queue. True when this
    /// call refused it. On an order no longer waiting, nothing changes.
    /// </summary>
    public async Task<bool> RecordFailureAsync(long orderId, string note, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.lobby_post_order
               SET attempts = attempts + 1,
                   status = CASE WHEN attempts + 1 >= {MostAttempts} THEN 3 ELSE status END,
                   note = CASE WHEN attempts + 1 >= {MostAttempts} THEN $2 ELSE note END,
                   done_at = CASE WHEN attempts + 1 >= {MostAttempts} THEN clock_timestamp() ELSE done_at END
             WHERE id = $1 AND status = 1
            RETURNING status = 3
            """);
        command.Parameters.Add(Bigint(orderId));
        command.Parameters.Add(Text(note));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------
    // The posting orders
    // ---------------------------------------------------------------------------------------------------

    /// <summary>The orders to carry out, oldest first, <paramref name="limit"/> at the most.</summary>
    public async Task<IReadOnlyList<LobbyPostOrder>> ReadToCarryOutAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, kind, title, content, url, target_news_id, audience, usernames, created_by, target_order_id"
            + " FROM game.lobby_post_order WHERE status = 1 ORDER BY id LIMIT $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var orders = new List<LobbyPostOrder>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            orders.Add(new LobbyPostOrder(
                reader.GetInt64(0),
                reader.GetInt16(1),
                await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3),
                await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4),
                await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(5),
                await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(6),
                await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<string[]>(7),
                reader.GetString(8),
                await reader.IsDBNullAsync(9, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(9)));
        }

        return orders;
    }

    /// <summary>Carries one unit of an order (a publish/retract fully, or one batch of a mail send). See the class.</summary>
    public Task<LobbyPostResult> CarryOutAsync(LobbyPostOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.Kind switch
        {
            KindPublishNews => PublishOneAsync(order, cancellationToken),
            KindRetractNews => RetractOneAsync(order, cancellationToken),
            KindSendMail => DeliverMailAsync(order, cancellationToken),
            KindRecallMail => RecallMailAsync(order, cancellationToken),
            _ => throw new InvalidOperationException($"Unknown lobby post order kind {order.Kind}."),
        };
    }

    private async Task<LobbyPostResult> PublishOneAsync(LobbyPostOrder order, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var newsId = await LobbyNews.PublishAsync(connection, transaction, order.Title!, order.Content!, order.Url, order.CreatedBy, cancellationToken).ConfigureAwait(false);
        await using (var answer = new NpgsqlCommand(
            "UPDATE game.lobby_post_order SET status = 2, news_id = $2, done_at = clock_timestamp() WHERE id = $1 AND status = 1", connection, transaction))
        {
            answer.Parameters.Add(Bigint(order.Id));
            answer.Parameters.Add(Bigint(newsId));
            if (await answer.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                // Another pass finished it: no commit, the dispose rolls the published news and its notify back.
                return LobbyPostResult.NotWaiting;
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        Log.Published(logger, order.Id, newsId);
        return LobbyPostResult.Finished;
    }

    private async Task<LobbyPostResult> RetractOneAsync(LobbyPostOrder order, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var retracted = await LobbyNews.RetractAsync(connection, transaction, order.TargetNewsId!.Value, order.CreatedBy, cancellationToken).ConfigureAwait(false);
        var note = retracted ? null : "Tin không còn hiển thị (đã thu hồi hoặc không tồn tại).";
        await using (var answer = new NpgsqlCommand(
            "UPDATE game.lobby_post_order SET status = 2, note = $2, done_at = clock_timestamp() WHERE id = $1 AND status = 1", connection, transaction))
        {
            answer.Parameters.Add(Bigint(order.Id));
            answer.Parameters.Add(NullableText(note));
            if (await answer.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return LobbyPostResult.NotWaiting;
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        Log.Retracted(logger, order.Id, order.TargetNewsId!.Value, retracted);
        return LobbyPostResult.Finished;
    }

    // A mail send: deliver one batch of undelivered recipients (one transaction), or — when none remain — finalize the order. The
    // delivery marker (order, player) is the guarantee: a recipient already delivered is excluded by the SELECT, so a restart never
    // re-sends; the marker is claimed before the mail, so a crash leaves neither.
    private async Task<LobbyPostResult> DeliverMailAsync(LobbyPostOrder order, CancellationToken cancellationToken)
    {
        int delivered;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            var recipients = await ReadBatchAsync(connection, transaction, order, cancellationToken).ConfigureAwait(false);
            foreach (var playerId in recipients)
            {
                if (!await ClaimDeliveryAsync(connection, transaction, order.Id, playerId, cancellationToken).ConfigureAwait(false))
                {
                    continue; // already delivered (never happens for a single worker; the marker keeps it exactly once regardless).
                }

                var mailId = await LobbyMailbox.SendToPlayerAsync(connection, transaction, playerId, order.Title!, order.Content!, order.CreatedBy, cancellationToken).ConfigureAwait(false);
                await SetDeliveryMailAsync(connection, transaction, order.Id, playerId, mailId, cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            delivered = recipients.Count;
        }

        if (delivered == MailBatch)
        {
            return LobbyPostResult.MoreToDo; // a full batch: more may remain, continued next pass.
        }

        // No more undelivered recipients: finalize, reporting any listed usernames no player has.
        var notFound = order.Audience == AudienceList ? await NotFoundAsync(order, cancellationToken).ConfigureAwait(false) : [];
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        await using (var answer = new NpgsqlCommand(
            "UPDATE game.lobby_post_order SET status = 2, not_found = $2, done_at = clock_timestamp() WHERE id = $1 AND status = 1", connection, transaction))
        {
            answer.Parameters.Add(Bigint(order.Id));
            answer.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = notFound.Length == 0 ? DBNull.Value : notFound });
            if (await answer.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return LobbyPostResult.NotWaiting;
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        Log.MailDone(logger, order.Id, order.Audience ?? 0, notFound.Length);
        return LobbyPostResult.Finished;
    }

    // A recall: hide one batch of the named send's mails (one transaction), or — when none remain — finalize the order. recalled_at on
    // the delivery marker is the guarantee, as the marker itself is for the send: a mail already hidden is excluded by the SELECT, so a
    // restart never hides one twice, and the marker and the hiding are one transaction, so a crash leaves neither.
    private async Task<LobbyPostResult> RecallMailAsync(LobbyPostOrder order, CancellationToken cancellationToken)
    {
        int recalled;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            var mails = await ReadToRecallAsync(connection, transaction, order.TargetOrderId!.Value, cancellationToken).ConfigureAwait(false);
            foreach (var (playerId, mailId) in mails)
            {
                await HideMailAsync(connection, transaction, order.TargetOrderId!.Value, playerId, mailId, cancellationToken).ConfigureAwait(false);

                // The player's lobbies are told inside this transaction: a bell lit by the mail falls at the commit, nothing at a rollback.
                await LobbyBadges.TellAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            recalled = mails.Count;
        }

        if (recalled == MailBatch)
        {
            return LobbyPostResult.MoreToDo; // a full batch: more may remain, continued next pass.
        }

        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        await using (var answer = new NpgsqlCommand(
            "UPDATE game.lobby_post_order SET status = 2, note = $2, done_at = clock_timestamp() WHERE id = $1 AND status = 1", connection, transaction))
        {
            var hidden = await CountRecalledAsync(connection, transaction, order.TargetOrderId!.Value, cancellationToken).ConfigureAwait(false);
            answer.Parameters.Add(Bigint(order.Id));
            answer.Parameters.Add(NullableText(hidden == 0 ? "Không có thư nào để thu hồi (lệnh gửi chưa gửi được thư nào, hoặc đã thu hồi rồi)." : null));
            if (await answer.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return LobbyPostResult.NotWaiting;
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            Log.MailRecalled(logger, order.Id, order.TargetOrderId!.Value, hidden);
        }

        return LobbyPostResult.Finished;
    }

    // The next mails of a send to hide: its deliveries with no recalled_at, oldest first. A delivery whose mail_id is null is one the
    // send is still writing (it is set in the same transaction as the mail): it is left for a later pass, never marked recalled.
    private static async Task<IReadOnlyList<(long PlayerId, long MailId)>> ReadToRecallAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long sendOrderId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT d.player_id, d.mail_id FROM game.lobby_mail_delivery AS d
             WHERE d.order_id = $1 AND d.recalled_at IS NULL AND d.mail_id IS NOT NULL
             ORDER BY d.player_id LIMIT $2
            """,
            connection,
            transaction);
        command.Parameters.Add(Bigint(sendOrderId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MailBatch });
        var mails = new List<(long, long)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            mails.Add((reader.GetInt64(0), reader.GetInt64(1)));
        }

        return mails;
    }

    // Hides one mail from its player and marks its delivery recalled, in the caller's transaction. The mail is hidden the way the
    // player's own delete hides it (lobby.mail.deleted_at): one a player already deleted keeps the instant it had.
    private static async Task HideMailAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long sendOrderId, long playerId, long mailId, CancellationToken cancellationToken)
    {
        await using (var hide = new NpgsqlCommand(
            "UPDATE lobby.mail SET deleted_at = coalesce(deleted_at, clock_timestamp()) WHERE id = $1 AND player_id = $2", connection, transaction))
        {
            hide.Parameters.Add(Bigint(mailId));
            hide.Parameters.Add(Bigint(playerId));
            await hide.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var mark = new NpgsqlCommand(
            "UPDATE game.lobby_mail_delivery SET recalled_at = clock_timestamp() WHERE order_id = $1 AND player_id = $2 AND recalled_at IS NULL",
            connection,
            transaction);
        mark.Parameters.Add(Bigint(sendOrderId));
        mark.Parameters.Add(Bigint(playerId));
        await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> CountRecalledAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long sendOrderId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT count(*)::integer FROM game.lobby_mail_delivery WHERE order_id = $1 AND recalled_at IS NOT NULL", connection, transaction);
        command.Parameters.Add(Bigint(sendOrderId));
        return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    // The next players to mail: those not yet delivered (by the marker). audience 2 is every person (kind 1); audience 1 is the
    // listed usernames, each resolved to its player (a bot or a crowd name named here is mailed too — the admin chose it; "all" is
    // never a bot or a crowd name). Both exclude who already has a delivery marker.
    private static async Task<IReadOnlyList<long>> ReadBatchAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, LobbyPostOrder order, CancellationToken cancellationToken)
    {
        var sql = order.Audience == AudienceAll
            ? """
              SELECT p.id FROM identity.player AS p
               WHERE p.kind = 1
                 AND NOT EXISTS (SELECT 1 FROM game.lobby_mail_delivery AS d WHERE d.order_id = $1 AND d.player_id = p.id)
               ORDER BY p.id LIMIT $2
              """
            : """
              SELECT p.id FROM identity.player AS p
               WHERE p.username = ANY($3)
                 AND NOT EXISTS (SELECT 1 FROM game.lobby_mail_delivery AS d WHERE d.order_id = $1 AND d.player_id = p.id)
               ORDER BY p.id LIMIT $2
              """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(Bigint(order.Id));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MailBatch });
        if (order.Audience == AudienceList)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = order.Usernames ?? [] });
        }

        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    private static async Task<bool> ClaimDeliveryAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long orderId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO game.lobby_mail_delivery (order_id, player_id) VALUES ($1, $2) ON CONFLICT (order_id, player_id) DO NOTHING", connection, transaction);
        command.Parameters.Add(Bigint(orderId));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private static async Task SetDeliveryMailAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long orderId, long playerId, long mailId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.lobby_mail_delivery SET mail_id = $3 WHERE order_id = $1 AND player_id = $2", connection, transaction);
        command.Parameters.Add(Bigint(orderId));
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Bigint(mailId));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string[]> NotFoundAsync(LobbyPostOrder order, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT u FROM unnest($1::text[]) AS u WHERE NOT EXISTS (SELECT 1 FROM identity.player AS p WHERE p.username = u)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = order.Usernames ?? [] });
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(reader.GetString(0));
        }

        return [.. names];
    }

    // ---------------------------------------------------------------------------------------------------
    // The news schedules
    // ---------------------------------------------------------------------------------------------------

    /// <summary>The active schedules, oldest first.</summary>
    public async Task<IReadOnlyList<LobbyNewsSchedule>> ReadActiveSchedulesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, title, content, url, cadence, run_at, minute_of_day, day_of_week, grace_minutes, last_news_id, created_by FROM game.lobby_news_schedule WHERE active ORDER BY id");
        var schedules = new List<LobbyNewsSchedule>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            schedules.Add(new LobbyNewsSchedule(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3),
                reader.GetInt16(4),
                await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(6),
                await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(7),
                reader.GetInt32(8),
                await reader.IsDBNullAsync(9, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(9),
                reader.GetString(10)));
        }

        return schedules;
    }

    /// <summary>Fires every active schedule whose most recent due slot has not been handled. Returns how many it published or skipped.</summary>
    public async Task<int> FireDueSchedulesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var fired = 0;
        foreach (var schedule in await ReadActiveSchedulesAsync(cancellationToken).ConfigureAwait(false))
        {
            if (DueSlotOf(schedule, now) is not { } slot)
            {
                continue; // not due yet.
            }

            if (await FireExistsAsync(schedule.Id, slot, cancellationToken).ConfigureAwait(false))
            {
                continue; // this slot is already published or skipped.
            }

            if (now - slot <= TimeSpan.FromMinutes(schedule.GraceMinutes))
            {
                if (await PublishScheduledAsync(schedule, slot, cancellationToken).ConfigureAwait(false))
                {
                    fired++;
                }
            }
            else if (await SkipScheduledAsync(schedule, slot, cancellationToken).ConfigureAwait(false))
            {
                fired++;
            }
        }

        return fired;
    }

    /// <summary>
    /// The most recent instant at or before <paramref name="now"/> at which <paramref name="schedule"/> should have published, or null
    /// when it is not due yet. Vietnam keeps a fixed +07:00 (no DST), so a local time of day is the business day's start plus its minutes.
    /// </summary>
    public DateTimeOffset? DueSlotOf(LobbyNewsSchedule schedule, DateTimeOffset now)
    {
        switch (schedule.Cadence)
        {
            case CadenceOnce:
                return schedule.RunAt is { } runAt && runAt <= now ? runAt : null;
            case CadenceDaily:
            {
                var today = calendar.BusinessDayOf(now);
                var todaySlot = calendar.StartOf(today).AddMinutes(schedule.MinuteOfDay!.Value);
                return todaySlot <= now ? todaySlot : calendar.StartOf(today.AddDays(-1)).AddMinutes(schedule.MinuteOfDay.Value);
            }

            case CadenceWeekly:
            {
                var today = calendar.BusinessDayOf(now);
                var back = ((int)today.DayOfWeek - schedule.DayOfWeek!.Value + 7) % 7;
                var target = today.AddDays(-back);
                var slot = calendar.StartOf(target).AddMinutes(schedule.MinuteOfDay!.Value);
                return slot <= now ? slot : calendar.StartOf(target.AddDays(-7)).AddMinutes(schedule.MinuteOfDay.Value);
            }

            default:
                return null;
        }
    }

    private async Task<bool> FireExistsAsync(long scheduleId, DateTimeOffset slot, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT EXISTS (SELECT 1 FROM game.lobby_news_schedule_fire WHERE schedule_id = $1 AND fire_slot = $2)");
        command.Parameters.Add(Bigint(scheduleId));
        command.Parameters.Add(TimestampTz(slot));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    // Publish the schedule's item for this slot, retract its previous copy, record the fire and the new copy — one transaction. The
    // fire marker is claimed in it (ON CONFLICT DO NOTHING): a conflict means another pass fired this slot, and the publish rolls back.
    private async Task<bool> PublishScheduledAsync(LobbyNewsSchedule schedule, DateTimeOffset slot, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var newsId = await LobbyNews.PublishAsync(connection, transaction, schedule.Title, schedule.Content, schedule.Url, schedule.CreatedBy, cancellationToken).ConfigureAwait(false);
        await using (var fire = new NpgsqlCommand(
            "INSERT INTO game.lobby_news_schedule_fire (schedule_id, fire_slot, outcome, news_id) VALUES ($1, $2, 1, $3) ON CONFLICT DO NOTHING", connection, transaction))
        {
            fire.Parameters.Add(Bigint(schedule.Id));
            fire.Parameters.Add(TimestampTz(slot));
            fire.Parameters.Add(Bigint(newsId));
            if (await fire.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false; // already fired: the dispose rolls the published news back.
            }
        }

        if (schedule.LastNewsId is { } previous)
        {
            await LobbyNews.RetractAsync(connection, transaction, previous, schedule.CreatedBy, cancellationToken).ConfigureAwait(false);
        }

        await using (var update = new NpgsqlCommand(
            "UPDATE game.lobby_news_schedule SET last_news_id = $2, active = (cadence <> 1) WHERE id = $1", connection, transaction))
        {
            update.Parameters.Add(Bigint(schedule.Id));
            update.Parameters.Add(Bigint(newsId));
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        Log.ScheduledPublished(logger, schedule.Id, newsId, slot);
        return true;
    }

    private async Task<bool> SkipScheduledAsync(LobbyNewsSchedule schedule, DateTimeOffset slot, CancellationToken cancellationToken)
    {
        var reason = $"Lỡ giờ đăng (quá hạn ân hạn {schedule.GraceMinutes} phút): không đăng dồn.";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var fire = new NpgsqlCommand(
            "INSERT INTO game.lobby_news_schedule_fire (schedule_id, fire_slot, outcome, reason) VALUES ($1, $2, 2, $3) ON CONFLICT DO NOTHING", connection, transaction))
        {
            fire.Parameters.Add(Bigint(schedule.Id));
            fire.Parameters.Add(TimestampTz(slot));
            fire.Parameters.Add(Text(reason));
            if (await fire.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        if (schedule.Cadence == CadenceOnce)
        {
            await using var update = new NpgsqlCommand("UPDATE game.lobby_news_schedule SET active = false WHERE id = $1", connection, transaction);
            update.Parameters.Add(Bigint(schedule.Id));
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        Log.ScheduledSkipped(logger, schedule.Id, slot);
        return true;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter NullableText(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter TimestampTz(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Lobby post order {OrderId}: news {NewsId} published")]
        public static partial void Published(ILogger logger, long orderId, long newsId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lobby post order {OrderId}: news {NewsId} retracted (was in view: {WasInView})")]
        public static partial void Retracted(ILogger logger, long orderId, long newsId, bool wasInView);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lobby post order {OrderId}: mail send done (audience {Audience}, {NotFound} name(s) not found)")]
        public static partial void MailDone(ILogger logger, long orderId, short audience, int notFound);

        [LoggerMessage(Level = LogLevel.Information, Message = "Lobby post order {OrderId}: mail send {SendOrderId} recalled ({Hidden} mail(s) hidden)")]
        public static partial void MailRecalled(ILogger logger, long orderId, long sendOrderId, int hidden);

        [LoggerMessage(Level = LogLevel.Information, Message = "News schedule {ScheduleId}: news {NewsId} published for slot {Slot}")]
        public static partial void ScheduledPublished(ILogger logger, long scheduleId, long newsId, DateTimeOffset slot);

        [LoggerMessage(Level = LogLevel.Warning, Message = "News schedule {ScheduleId}: slot {Slot} missed past its grace; recorded skipped, not backfilled")]
        public static partial void ScheduledSkipped(ILogger logger, long scheduleId, DateTimeOffset slot);
    }
}
