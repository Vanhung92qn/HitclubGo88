using System.Data;
using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// An order of the page as the page reads it (report.background_order, V560): its task, action and status as words
/// (<see cref="BackgroundTasks"/>), who ordered it and why, the order it was merged into, when it was claimed and ended, what its run came to
/// (<see cref="Outcome"/>: the task's own summary, as <see cref="BackgroundOutcomes"/> wrote it) or the kind of its error.
/// </summary>
public sealed record BackgroundOrderLine(
    long Id,
    string Task,
    string Action,
    string Status,
    string? Note,
    string OrderedBy,
    DateTimeOffset OrderedAt,
    long? MergedInto,
    DateTimeOffset? ClaimedAt,
    DateTimeOffset? FinishedAt,
    JsonElement? Outcome,
    string? Error);

/// <summary>
/// A task as the page reads it: its schedule as the worker last said it (<see cref="ScheduleOn"/> null: no worker said it yet), the admin's
/// pause of it, and whether a session holds its lock now — a run under way, the schedule's, an order's or a command's.
/// </summary>
public sealed record BackgroundTaskLine(
    string Task,
    bool? ScheduleOn,
    string? ScheduleAt,
    DateTimeOffset? NextRunAt,
    DateTimeOffset? SaidAt,
    DateTimeOffset? PausedAt,
    string? PausedBy,
    string? PauseNote,
    bool LockHeld);

/// <summary>The numbers the page words its orders with — the server's own (<see cref="BackgroundTasks"/>).</summary>
public sealed record BackgroundTaskLimits(double WaitLimitMinutes, double LostAfterMinutes, double KeptDays);

/// <summary>
/// Hệ thống › Tác vụ nền as the page reads it (docs/THIET-KE-VONG-DOI-DU-LIEU.md §20): the database's clock, the two tasks, the compaction's
/// newest attempts and the retention's newest pass of each table (what the schedule and the commands did too), and the orders of the last
/// <see cref="BackgroundTasks.Kept"/>, newest first.
/// </summary>
public sealed record BackgroundTasksView(
    DateTimeOffset Now,
    IReadOnlyList<BackgroundTaskLine> Tasks,
    IReadOnlyList<CompactionAttemptLine> Attempts,
    IReadOnlyList<RetentionRunGlance> Passes,
    IReadOnlyList<BackgroundOrderLine> Orders,
    BackgroundTaskLimits Limits);

/// <summary>What became of an order the page sent.</summary>
public enum BackgroundOrderOutcome
{
    /// <summary>Written (waiting, merged, applied or unchanged) and audited.</summary>
    Ordered,

    /// <summary>Sent again under its request id: the first answer, not audited twice.</summary>
    Replayed,

    /// <summary>Another order was sent under this request id (BGT01): nothing written.</summary>
    Conflict,

    /// <summary>A note longer than <see cref="BackgroundTaskAdmin.MostNote"/>: nothing written.</summary>
    BadNote,
}

public sealed record BackgroundOrderResult(BackgroundOrderOutcome Outcome, BackgroundOrderLine? Order);

/// <summary>
/// The admin's page "Tác vụ nền" (V560, docs/THIET-KE-VONG-DOI-DU-LIEU.md §20): read as backoffice_app in one snapshot — whether a session
/// holds each task's lock is read from pg_locks before it, as the page "Bảo trì" does —; an order written through
/// report.admin_order_background (the function's NOLOGIN owner, background_task_admin) and audited in the same transaction, with the admin the
/// session says (never a name typed by hand: 2.4 of the review). The order's request id is its idempotency key: sent again, the first
/// answer; another order under it, refused loudly.
/// </summary>
public sealed class BackgroundTaskAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The longest note an order carries (V560's CHECK).</summary>
    public const int MostNote = 200;

    /// <summary>The orders the page shows at the most: a month of an admin's clicks.</summary>
    public const int OrdersShown = 200;

    /// <summary>The compaction's attempts the page shows: of any kind — the schedule's, the orders', the commands'.</summary>
    public const int AttemptsShown = 10;

    private const string OrderColumns = """
        o.id, o.task, o.action, o.status, o.note, o.ordered_by_name, o.ordered_at, o.merged_into, o.claimed_at, o.finished_at,
        o.outcome::text, o.error
        """;

    public async Task<BackgroundTasksView> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // Before the snapshot, as the page "Bảo trì" reads the compaction's: a run lets go of its lock after its last write committed.
        var held = new Dictionary<BackgroundTask, bool>();
        foreach (var task in BackgroundTasks.All)
        {
            await using var locks = new NpgsqlCommand(MaintenanceAdmin.CompactionLockHeldSql, connection);
            locks.Parameters.Add(new NpgsqlParameter<long> { TypedValue = BackgroundTasks.LockKeyOf(task) });
            held[task] = (bool)(await locks.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        DateTimeOffset now;
        await using (var clock = new NpgsqlCommand("SELECT clock_timestamp()", connection, transaction))
        await using (var reader = await clock.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            now = reader.GetFieldValue<DateTimeOffset>(0);
        }

        var tasks = await ReadAsync(
            connection, transaction,
            """
            SELECT t.task, t.schedule_on, to_char(t.schedule_at, 'HH24:MI'), t.next_run_at, t.said_at, t.paused_at, a.username, t.pause_note
              FROM report.background_task AS t
              LEFT JOIN backoffice.admin_user AS a ON a.id = t.paused_by
             ORDER BY t.task
            """,
            null,
            reader =>
            {
                var task = (BackgroundTask)reader.GetInt16(0);
                return new BackgroundTaskLine(
                    BackgroundTasks.NameOf(task), reader.IsDBNull(1) ? null : reader.GetBoolean(1), reader.IsDBNull(2) ? null : reader.GetString(2),
                    NullableAt(reader, 3), NullableAt(reader, 4), NullableAt(reader, 5),
                    reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7),
                    held.GetValueOrDefault(task));
            },
            cancellationToken).ConfigureAwait(false);

        var attempts = await ReadAsync(
            connection, transaction,
            """
            SELECT a.id, a.ended_at, a.took_ms, a.asked_by, a.dry_run, a.verdict, a.refusal, a.why, a.run_id
              FROM report.compaction_attempt AS a
             ORDER BY a.id DESC
             LIMIT $1
            """,
            command => command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = AttemptsShown }),
            reader => new CompactionAttemptLine(
                reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2), reader.GetString(3), reader.GetBoolean(4),
                CompactionAttempts.WordOf(reader.GetInt16(5)), CompactionAttempts.RefusalWordOf(reader.IsDBNull(6) ? null : reader.GetInt16(6)),
                reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetInt64(8)),
            cancellationToken).ConfigureAwait(false);

        // The newest pass of each table, a dry run too: what the last click said is what the page shows beside the order.
        var passes = await ReadAsync(
            connection, transaction,
            """
            SELECT DISTINCT ON (r.family) r.family, r.dry_run, r.rows, r.started_at, r.finished_at, r.ran_by, r.failed
              FROM report.retention_run AS r
             ORDER BY r.family, r.id DESC
            """,
            null,
            reader => new RetentionRunGlance(
                reader.GetString(0), reader.GetBoolean(1), reader.GetInt64(2), reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6)),
            cancellationToken).ConfigureAwait(false);

        var orders = await ReadAsync(
            connection, transaction,
            $"""
            SELECT {OrderColumns}
              FROM report.background_order AS o
             WHERE o.ordered_at >= clock_timestamp() - $1
             ORDER BY o.id DESC
             LIMIT $2
            """,
            command =>
            {
                command.Parameters.Add(new NpgsqlParameter<TimeSpan> { TypedValue = BackgroundTasks.Kept });
                command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = OrdersShown });
            },
            OrderOf,
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BackgroundTasksView(
            now, tasks, attempts, passes, orders,
            new BackgroundTaskLimits(BackgroundTasks.WaitLimit.TotalMinutes, BackgroundTasks.LostAfter.TotalMinutes, BackgroundTasks.Kept.TotalDays));
    }

    /// <summary>
    /// An order of <paramref name="admin"/>: written by report.admin_order_background and audited ("background.order", the task, the order's
    /// id, action, status and request id) in one transaction. Sent again under <paramref name="requestId"/>: the first answer, not audited
    /// again. The note is trimmed; empty is none.
    /// </summary>
    public async Task<BackgroundOrderResult> OrderAsync(
        BackgroundTask task, BackgroundAction action, Guid requestId, string? note, AdminPrincipal admin, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > MostNote })
        {
            return new BackgroundOrderResult(BackgroundOrderOutcome.BadNote, null);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        long orderId;
        short status;
        bool replayed;
        try
        {
            await using var command = new NpgsqlCommand(
                "SELECT order_id, order_status, merged_order, replayed FROM report.admin_order_background($1, $2, $3, $4, $5, $6)", connection, transaction);
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = admin.UserId });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = admin.Username });
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = requestId });
            command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)task });
            command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)action });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            orderId = reader.GetInt64(0);
            status = reader.GetInt16(1);
            replayed = reader.GetBoolean(3);
        }
        catch (PostgresException ex) when (ex.SqlState == "BGT01")
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return new BackgroundOrderResult(BackgroundOrderOutcome.Conflict, null);
        }

        if (!replayed)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, admin.UserId, "background.order", "background_task:" + BackgroundTasks.NameOf(task),
                JsonSerializer.Serialize(new
                {
                    order = orderId,
                    action = BackgroundTasks.NameOf(action),
                    status = BackgroundTasks.NameOf((BackgroundOrderStatus)status),
                    request = requestId,
                    note,
                }),
                ip, cancellationToken).ConfigureAwait(false);
        }

        BackgroundOrderLine order;
        await using (var read = new NpgsqlCommand($"SELECT {OrderColumns} FROM report.background_order AS o WHERE o.id = $1", connection, transaction))
        {
            read.Parameters.Add(new NpgsqlParameter<long> { TypedValue = orderId });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            order = OrderOf(reader);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BackgroundOrderResult(replayed ? BackgroundOrderOutcome.Replayed : BackgroundOrderOutcome.Ordered, order);
    }

    private static BackgroundOrderLine OrderOf(NpgsqlDataReader reader)
    {
        JsonElement? outcome = null;
        if (!reader.IsDBNull(10))
        {
            using var document = JsonDocument.Parse(reader.GetString(10));
            outcome = document.RootElement.Clone();
        }

        return new BackgroundOrderLine(
            reader.GetInt64(0),
            BackgroundTasks.NameOf((BackgroundTask)reader.GetInt16(1)),
            BackgroundTasks.NameOf((BackgroundAction)reader.GetInt16(2)),
            BackgroundTasks.NameOf((BackgroundOrderStatus)reader.GetInt16(3)),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetString(5),
            reader.GetFieldValue<DateTimeOffset>(6),
            reader.IsDBNull(7) ? null : reader.GetInt64(7),
            NullableAt(reader, 8),
            NullableAt(reader, 9),
            outcome,
            reader.IsDBNull(11) ? null : reader.GetString(11));
    }

    private static DateTimeOffset? NullableAt(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static async Task<List<T>> ReadAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        Action<NpgsqlCommand>? parameters,
        Func<NpgsqlDataReader, T> row,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        parameters?.Invoke(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(row(reader));
        }

        return rows;
    }
}
