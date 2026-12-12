using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Maintenance;

/// <summary>An order a worker claimed (V560): what to run and who it is written as.</summary>
public sealed record BackgroundOrderToRun(long Id, BackgroundTask Task, BackgroundAction Action, string OrderedByName, DateTimeOffset OrderedAt)
{
    /// <summary>Who the run is written as: the admin who ordered it.</summary>
    public string By => BackgroundTasks.ByOf(OrderedByName);

    public bool DryRun => Action == BackgroundAction.DryRun;
}

/// <summary>
/// The worker's side of the page "Tác vụ nền" (V560, docs/THIET-KE-VONG-DOI-DU-LIEU.md §20), as the runtime role: the schedule each task
/// says, whether the admin paused it, and the orders — expired, found lost, claimed with FOR UPDATE SKIP LOCKED, ended, deleted after
/// <see cref="BackgroundTasks.Kept"/>. Never an order's content, never the pause: those are the admin's, through
/// report.admin_order_background. Every statement is one short transaction of its own: a claim is committed before its run starts.
/// </summary>
public sealed class BackgroundTaskStore(NpgsqlDataSource dataSource)
{
    /// <summary>The orders one deletion takes at the most (an admin's clicks are few: a handful a day).</summary>
    public const int PrunedPerPass = 500;

    // A task's lock as pg_locks keeps a bigint key (MaintenanceAdmin.CompactionLockHeldSql): its high half, its low half, objsubid 1.
    private const string LostSql = """
        UPDATE report.background_order AS o
           SET status = 5, finished_at = now()
         WHERE o.status = 1
           AND o.claimed_at < now() - $1
           AND NOT (o.id = ANY ($2))
           AND NOT EXISTS (
               SELECT 1
                 FROM pg_catalog.pg_locks AS l
                WHERE l.locktype = 'advisory'
                  AND l.database = (SELECT d.oid FROM pg_catalog.pg_database AS d WHERE d.datname = current_database())
                  AND l.classid::bigint = ((CASE o.task WHEN 1 THEN $3 WHEN 2 THEN $4 END) >> 32)
                  AND l.objid::bigint = ((CASE o.task WHEN 1 THEN $3 WHEN 2 THEN $4 END) & 4294967295)
                  AND l.objsubid = 1
                  AND l.granted)
        RETURNING o.id
        """;

    /// <summary>
    /// Says a task's schedule as this worker runs it (at its start and after each turn): on or off by its configuration, at what hour of
    /// the business time zone, its next start (null while off).
    /// </summary>
    public async Task SayScheduleAsync(BackgroundTask task, bool on, TimeOnly at, DateTimeOffset? next, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE report.background_task
               SET schedule_on = $2, schedule_at = $3, next_run_at = $4, said_at = now()
             WHERE task = $1
            """);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)task });
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = on });
        command.Parameters.Add(new NpgsqlParameter<TimeOnly> { TypedValue = at });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = on && next is { } start ? start : DBNull.Value });
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"report.background_task has no row for task {(short)task}.");
        }
    }

    /// <summary>Whether the admin paused a task's schedule. Throws when it cannot tell: the caller skips the turn (closed, rule 16).</summary>
    public async Task<bool> IsPausedAsync(BackgroundTask task, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT t.paused_at IS NOT NULL FROM report.background_task AS t WHERE t.task = $1");
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)task });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is bool paused
            ? paused
            : throw new InvalidOperationException($"report.background_task has no row for task {(short)task}.");
    }

    /// <summary>The orders waiting longer than <see cref="BackgroundTasks.WaitLimit"/> expired: how many.</summary>
    public async Task<int> ExpireAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE report.background_order
               SET status = 4, finished_at = now()
             WHERE status = 0
               AND ordered_at < now() - $1
            """);
        command.Parameters.Add(new NpgsqlParameter<TimeSpan> { TypedValue = BackgroundTasks.WaitLimit });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The running orders whose worker went away marked lost: claimed longer ago than <see cref="BackgroundTasks.LostAfter"/>, not among
    /// <paramref name="runningHere"/> (what this worker runs now), and no session holds their task's lock. The ids marked.
    /// </summary>
    public async Task<IReadOnlyList<long>> MarkLostAsync(IReadOnlyCollection<long> runningHere, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runningHere);
        await using var command = dataSource.CreateCommand(LostSql);
        command.Parameters.Add(new NpgsqlParameter<TimeSpan> { TypedValue = BackgroundTasks.LostAfter });
        command.Parameters.Add(new NpgsqlParameter<long[]> { TypedValue = [.. runningHere] });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = BackgroundTasks.LockKeyOf(BackgroundTask.Compaction) });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = BackgroundTasks.LockKeyOf(BackgroundTask.Retention) });
        var lost = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lost.Add(reader.GetInt64(0));
        }

        return lost;
    }

    /// <summary>
    /// Claims a task's oldest waiting order for <paramref name="worker"/> — FOR UPDATE SKIP LOCKED: two workers never take one order, and
    /// neither waits on the other. Committed when it returns. Null: none waiting.
    /// </summary>
    public async Task<BackgroundOrderToRun?> ClaimAsync(BackgroundTask task, string worker, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worker);
        await using var command = dataSource.CreateCommand("""
            UPDATE report.background_order AS o
               SET status = 1, claimed_at = now(), worker = $2
             WHERE o.id = (SELECT w.id
                             FROM report.background_order AS w
                            WHERE w.status = 0
                              AND w.task = $1
                            ORDER BY w.id
                            LIMIT 1
                              FOR UPDATE SKIP LOCKED)
               AND o.status = 0
            RETURNING o.id, o.action, o.ordered_by_name, o.ordered_at
            """);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)task });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = worker });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new BackgroundOrderToRun(
            reader.GetInt64(0), task, (BackgroundAction)reader.GetInt16(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3));
    }

    /// <summary>
    /// Ends a claimed order: done with what its run came to (<paramref name="outcome"/>), or failed with the kind of its error. It may have
    /// been found lost meanwhile (its task's lock let go a moment before this): that is overwritten. False: it was not running or lost — ended
    /// already (a first attempt of this that committed, unanswered).
    /// </summary>
    public async Task<bool> FinishAsync(long id, JsonObject? outcome, string? error, CancellationToken cancellationToken)
    {
        if ((outcome is null) == (error is null))
        {
            throw new ArgumentException("An order ends with an outcome or an error, never both, never neither.");
        }

        await using var command = dataSource.CreateCommand("""
            UPDATE report.background_order
               SET status = $2, finished_at = now(), outcome = $3, error = $4
             WHERE id = $1
               AND status IN (1, 5)
            """);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)(outcome is null ? BackgroundOrderStatus.Failed : BackgroundOrderStatus.Done) });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = outcome is null ? DBNull.Value : outcome.ToJsonString() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)error ?? DBNull.Value });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>The ended orders older than <see cref="BackgroundTasks.Kept"/> deleted, at most <see cref="PrunedPerPass"/>: how many.</summary>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            DELETE FROM report.background_order
             WHERE id IN (SELECT o.id
                            FROM report.background_order AS o
                           WHERE o.ordered_at < now() - $1
                             AND o.status NOT IN (0, 1)
                           ORDER BY o.id
                           LIMIT $2)
            """);
        command.Parameters.Add(new NpgsqlParameter<TimeSpan> { TypedValue = BackgroundTasks.Kept });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = PrunedPerPass });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
