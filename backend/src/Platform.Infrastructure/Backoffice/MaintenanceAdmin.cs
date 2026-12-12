using System.Data;
using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Maintenance;
using Platform.Infrastructure.Retention;

namespace Platform.Infrastructure.Backoffice;

/// <summary>One night's host report as the page reads it (report.host_check, V512): a group not measured is null, never 0.</summary>
public sealed record HostCheckLine(
    long Id,
    DateTimeOffset CheckedAt,
    bool DryRun,
    long? DiskBytes,
    long? DiskUsedBytes,
    long? DiskFreeBytes,
    long? ImagesBytes,
    long? ContainersBytes,
    long? VolumesBytes,
    long? BuildCacheBytes,
    long? BuildCacheReclaimableBytes,
    long DbBytes,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Unmeasured,
    string? Revision,
    double? DiskPercent);

/// <summary>
/// The ledger compaction's newest run (ledger.compaction_run, V016): not finished while <see cref="FinishedAt"/> is null; over all the same
/// when <see cref="EndedAt"/> is not (V557) — <see cref="EndedAs"/> "partly" (the kinds of round that stopped: <see cref="FailedKinds"/>)
/// or "abandoned" (left open by an attempt that died, found by the next).
/// </summary>
public sealed record CompactionRunGlance(
    long Id,
    DateTimeOffset StartedAt,
    string StartedBy,
    DateTimeOffset Cutoff,
    DateTimeOffset? FinishedAt,
    DateTimeOffset? CompactedUntil,
    DateTimeOffset? EndedAt,
    string? EndedAs,
    IReadOnlyList<string> FailedKinds);

/// <summary>
/// One attempt of the compaction (report.compaction_attempt, V514): when it ended, how long it took, who asked, whether it was a dry run,
/// its verdict (done, done_not_clean, refused, done_partly, planned, failed), why it was refused (lock_held, books_not_clean), what it
/// said, and its run (null when it compacted nothing).
/// </summary>
public sealed record CompactionAttemptLine(
    long Id,
    DateTimeOffset EndedAt,
    long TookMs,
    string AskedBy,
    bool DryRun,
    string Verdict,
    string? Refusal,
    string? Why,
    long? RunId);

/// <summary>The reconciliation's newest run (report.reconcile_run, V212): how many violations and notices it said.</summary>
public sealed record ReconcileRunGlance(long Id, DateTimeOffset RanAt, bool Clean, int Violations, int Notices, string? Failed);

/// <summary>The data retention's newest pass of one table (report.retention_run, V504).</summary>
public sealed record RetentionRunGlance(string Family, bool DryRun, long Rows, DateTimeOffset StartedAt, DateTimeOffset FinishedAt, string RanBy, string? Failed);

/// <summary>An alert as the page shows it: <see cref="Level"/> "warning" or "urgent", and what <see cref="MaintenanceAlert"/> says.</summary>
public sealed record MaintenanceAlertLine(string Level, string Kind, string? Subject, double? Percent, double? Amount, string Words);

/// <summary>
/// Hệ thống › Bảo trì as the page reads it (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15): the database's clock and size, the newest
/// night's report (a dry run is not a night: <see cref="Host"/> is the newest one that is not) and the newest reports of any kind, the
/// newest compaction run, the newest attempts of any kind (<see cref="Attempts"/>, V514) and the newest one the page judges
/// (<see cref="LastJudged"/>: real, not refused for the lock), whether a session holds the compaction's lock (<see cref="CompactionLockHeld"/>),
/// the newest reconciliation, the newest real pass of each retention table
/// (<see cref="RetentionFamilies"/>: the tables it keeps), the thresholds, and what <see cref="MaintenanceVerdict.OfPage"/> warns of.
/// </summary>
public sealed record MaintenanceView(
    DateTimeOffset Now,
    HostCheckLine? Host,
    IReadOnlyList<HostCheckLine> Hosts,
    long DbBytes,
    long? DbGrowthPerDay,
    CompactionRunGlance? Compaction,
    IReadOnlyList<CompactionAttemptLine> Attempts,
    CompactionAttemptLine? LastJudged,
    bool CompactionLockHeld,
    ReconcileRunGlance? Reconcile,
    IReadOnlyList<RetentionRunGlance> Retention,
    IReadOnlyList<string> RetentionFamilies,
    MaintenanceThresholds Thresholds,
    IReadOnlyList<MaintenanceAlertLine> Alerts);

/// <summary>
/// The admin's page "Bảo trì" (step 15): read as backoffice_app — report.host_check (V512), report.reconcile_run (V212),
/// report.retention_run, ledger.compaction_run (V513), report.compaction_attempt (V514), report.background_order and
/// report.background_task (V560) — in one snapshot, every age told from the
/// database's own clock, as every row of these tables was stamped by it. A dry run — of the maintenance, of a retention pass, of the
/// compaction — is shown, never judged: it neither restarts a clock nor hides a failure (the review of step 15). Whether a session holds
/// the compaction's advisory lock is read from pg_locks BEFORE the snapshot: a run releases it only after its finish has committed, so a
/// run the snapshot shows not finished while the lock was free before it had stopped mid-way (§14).
/// </summary>
public sealed class MaintenanceAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The host reports the page shows: two weeks of nights.</summary>
    public const int ReportsShown = 14;

    /// <summary>The compaction's attempts the page shows, of any kind: two weeks of nights, and the dry and manual ones among them.</summary>
    public const int AttemptsShown = 14;

    /// <summary>
    /// Whether a session holds the compaction's session advisory lock (<see cref="LedgerCompactor.LockKey"/>): a bigint key is kept in
    /// pg_locks as its high half (classid), its low half (objid) and objsubid 1, in its database.
    /// </summary>
    internal const string CompactionLockHeldSql = """
        SELECT EXISTS (
            SELECT 1
              FROM pg_catalog.pg_locks AS l
             WHERE l.locktype = 'advisory'
               AND l.database = (SELECT d.oid FROM pg_catalog.pg_database AS d WHERE d.datname = current_database())
               AND l.classid::bigint = ($1 >> 32)
               AND l.objid::bigint = ($1 & 4294967295)
               AND l.objsubid = 1
               AND l.granted)
        """;

    public async Task<MaintenanceView> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // Before the snapshot (§14): a run that has finished released the lock after its finish committed, so the snapshot taken after
        // this sees that finish — a run it shows not finished, with the lock free here, had stopped.
        bool lockHeld;
        await using (var locks = new NpgsqlCommand(CompactionLockHeldSql, connection))
        {
            locks.Parameters.Add(new NpgsqlParameter<long> { TypedValue = LedgerCompactor.LockKey });
            lockHeld = (bool)(await locks.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        DateTimeOffset now;
        long dbBytes;
        await using (var clock = new NpgsqlCommand("SELECT clock_timestamp(), pg_database_size(current_database())", connection, transaction))
        await using (var reader = await clock.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            now = reader.GetFieldValue<DateTimeOffset>(0);
            dbBytes = reader.GetInt64(1);
        }

        var hosts = await ReadAsync(
            connection, transaction,
            """
            SELECT h.id, h.checked_at, h.dry_run, h.disk_bytes, h.disk_used_bytes, h.disk_free_bytes, h.images_bytes, h.containers_bytes,
                   h.volumes_bytes, h.build_cache_bytes, h.build_cache_reclaimable_bytes, h.db_bytes, h.removed, h.unmeasured, h.revision
              FROM report.host_check AS h
             ORDER BY h.id DESC
             LIMIT $1
            """,
            command => command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = ReportsShown }),
            HostOf,
            cancellationToken).ConfigureAwait(false);

        // The newest night that was not a dry run: what the staleness and the numbers are judged on.
        var night = hosts.FirstOrDefault(h => !h.DryRun) ?? (await ReadAsync(
            connection, transaction,
            """
            SELECT h.id, h.checked_at, h.dry_run, h.disk_bytes, h.disk_used_bytes, h.disk_free_bytes, h.images_bytes, h.containers_bytes,
                   h.volumes_bytes, h.build_cache_bytes, h.build_cache_reclaimable_bytes, h.db_bytes, h.removed, h.unmeasured, h.revision
              FROM report.host_check AS h
             WHERE NOT h.dry_run
             ORDER BY h.id DESC
             LIMIT 1
            """,
            null,
            HostOf,
            cancellationToken).ConfigureAwait(false)).FirstOrDefault();

        var compaction = (await ReadAsync(
            connection, transaction,
            """
            SELECT c.id, c.started_at, c.started_by, c.cutoff, c.finished_at, c.compacted_until, c.ended_at,
                   CASE c.ended_as WHEN 1 THEN 'partly' WHEN 2 THEN 'abandoned' END, coalesce(c.failed_kinds, '{}')
              FROM ledger.compaction_run AS c
             ORDER BY c.id DESC
             LIMIT 1
            """,
            null,
            reader => new CompactionRunGlance(
                reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
                NullableAt(reader, 4), NullableAt(reader, 5), NullableAt(reader, 6), reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetFieldValue<string[]>(8)),
            cancellationToken).ConfigureAwait(false)).FirstOrDefault();

        var attempts = await ReadAsync(
            connection, transaction,
            """
            SELECT a.id, a.ended_at, a.took_ms, a.asked_by, a.dry_run, a.verdict, a.refusal, a.why, a.run_id
              FROM report.compaction_attempt AS a
             ORDER BY a.id DESC
             LIMIT $1
            """,
            command => command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = AttemptsShown }),
            AttemptOf,
            cancellationToken).ConfigureAwait(false);

        // What the compaction last did: the two newest real attempts not refused for the lock — a dry run, or a run that met another,
        // says nothing of it (§14) — and whether a kind of round stopped in each: its run ended partly (V557).
        var telling = await ReadAsync(
            connection, transaction,
            """
            SELECT a.id, a.ended_at, a.took_ms, a.asked_by, a.dry_run, a.verdict, a.refusal, a.why, a.run_id,
                   EXISTS (SELECT 1 FROM ledger.compaction_run AS r WHERE r.id = a.run_id AND r.ended_as = 1)
              FROM report.compaction_attempt AS a
             WHERE NOT a.dry_run
               AND a.refusal IS DISTINCT FROM $1
             ORDER BY a.id DESC
             LIMIT 2
            """,
            command => command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = CompactionAttempts.LockHeld }),
            reader => (Line: AttemptOf(reader), Judged: new MaintenanceAttempt(
                reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt16(5), reader.IsDBNull(6) ? null : reader.GetInt16(6),
                reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetBoolean(9))),
            cancellationToken).ConfigureAwait(false);

        var reconcile = (await ReadAsync(
            connection, transaction,
            """
            SELECT r.id, r.ran_at, r.clean, jsonb_array_length(r.violations), jsonb_array_length(r.notices), r.failed
              FROM report.reconcile_run AS r
             ORDER BY r.id DESC
             LIMIT 1
            """,
            null,
            reader => new ReconcileRunGlance(
                reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetBoolean(2), reader.GetInt32(3), reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetString(5)),
            cancellationToken).ConfigureAwait(false)).FirstOrDefault();

        // The newest real pass of each table — a dry run counts, it does not delete: a handful of rows a day.
        var retention = await ReadAsync(
            connection, transaction,
            """
            SELECT DISTINCT ON (r.family) r.family, r.dry_run, r.rows, r.started_at, r.finished_at, r.ran_by, r.failed
              FROM report.retention_run AS r
             WHERE NOT r.dry_run
             ORDER BY r.family, r.id DESC
            """,
            null,
            reader => new RetentionRunGlance(
                reader.GetString(0), reader.GetBoolean(1), reader.GetInt64(2), reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6)),
            cancellationToken).ConfigureAwait(false);

        // The page "Tác vụ nền" (V560, §20): the orders waiting, those found lost within a day, the tasks paused.
        var orders = await ReadAsync(
            connection, transaction,
            """
            SELECT o.task, o.status, CASE WHEN o.status = 0 THEN o.ordered_at ELSE o.finished_at END
              FROM report.background_order AS o
             WHERE o.status = 0
                OR (o.status = 5 AND o.finished_at > clock_timestamp() - $1)
            UNION ALL
            SELECT t.task, -1, t.paused_at
              FROM report.background_task AS t
             WHERE t.paused_at IS NOT NULL
            """,
            command => command.Parameters.Add(new NpgsqlParameter<TimeSpan> { TypedValue = MaintenanceVerdict.OrderLostShown }),
            reader => (Status: reader.GetInt16(1), At: new MaintenanceOrderAt(BackgroundTasks.NameOf((BackgroundTask)reader.GetInt16(0)), reader.GetFieldValue<DateTimeOffset>(2))),
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);

        var host = night;
        var growth = MaintenanceVerdict.GrowthPerDay([.. hosts.Select(h => (h.CheckedAt, h.DbBytes))]);
        var alerts = MaintenanceVerdict.OfPage(new MaintenanceFacts(
            now,
            host is null ? null : new MaintenanceHost(host.CheckedAt, DiskOf(host), DockerOf(host), !host.Unmeasured.Contains(HostReports.ContainersGroup)),
            compaction is null ? null : new MaintenanceCompaction(compaction.StartedAt, compaction.FinishedAt, compaction.EndedAt),
            reconcile is null ? null : new MaintenanceReconcile(reconcile.RanAt, reconcile.Clean, reconcile.Violations, reconcile.Failed),
            [.. retention.Select(r => new MaintenanceRetention(r.Family, r.StartedAt, r.Failed))],
            growth,
            [.. telling.Select(t => t.Judged)],
            lockHeld,
            new MaintenanceOrders(
                [.. orders.Where(o => o.Status == 0).Select(o => o.At)],
                [.. orders.Where(o => o.Status == 5).Select(o => o.At)],
                [.. orders.Where(o => o.Status == -1).Select(o => o.At)])));
        // Two decimals: 85.04 % is past 85, and reads so (the review of step 15).
        return new MaintenanceView(
            now, host, hosts, dbBytes, growth, compaction, attempts, telling.Count > 0 ? telling[0].Line : null, lockHeld, reconcile, retention,
            [.. DataRetention.Families.Select(f => f.Name)],
            MaintenanceVerdict.Thresholds,
            [.. alerts.Select(a => new MaintenanceAlertLine(a.Level == AlertLevel.Urgent ? "urgent" : "warning", a.Kind, a.Subject,
                a.Percent is { } p ? Math.Round(p, 2) : null, a.Amount is { } amount ? Math.Round(amount, 2) : null, a.Words))]);
    }

    private static HostCheckLine HostOf(NpgsqlDataReader reader)
    {
        long? Bytes(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
        var line = new HostCheckLine(
            reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetBoolean(2), Bytes(3), Bytes(4), Bytes(5), Bytes(6), Bytes(7),
            Bytes(8), Bytes(9), Bytes(10), reader.GetInt64(11), reader.GetFieldValue<string[]>(12), reader.GetFieldValue<string[]>(13),
            reader.IsDBNull(14) ? null : reader.GetString(14), null);
        return line with { DiskPercent = MaintenanceVerdict.DiskPercent(DiskOf(line), DockerOf(line)) is { } percent ? Math.Round(percent, 2) : null };
    }

    private static CompactionAttemptLine AttemptOf(NpgsqlDataReader reader) => new(
        reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2), reader.GetString(3), reader.GetBoolean(4),
        CompactionAttempts.WordOf(reader.GetInt16(5)), CompactionAttempts.RefusalWordOf(reader.IsDBNull(6) ? null : reader.GetInt16(6)),
        reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetInt64(8));

    private static HostDisk? DiskOf(HostCheckLine line) =>
        line is { DiskBytes: { } total, DiskUsedBytes: { } used, DiskFreeBytes: { } free } ? new HostDisk(total, used, free) : null;

    private static HostDocker? DockerOf(HostCheckLine line) =>
        line is { ImagesBytes: { } images, ContainersBytes: { } containers, VolumesBytes: { } volumes, BuildCacheBytes: { } cache, BuildCacheReclaimableBytes: { } reclaimable }
            ? new HostDocker(images, containers, volumes, cache, reclaimable)
            : null;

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
