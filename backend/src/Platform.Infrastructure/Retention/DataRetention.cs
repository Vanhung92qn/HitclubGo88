using System.Collections.Immutable;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Retention;

/// <summary>A table that holds no money, the function that deletes its rows (V504), and its hold: rows older than it go.</summary>
public sealed record RetentionFamily(string Name, string Function, TimeSpan Hold);

/// <summary>What a pass did with one table: its cutoff, the rows that went (a dry run: would have), in how many batches, and why it stopped.</summary>
public sealed record RetentionResult(string Family, DateTimeOffset Cutoff, long Rows, int Batches, string? Failed);

public enum RetentionVerdict
{
    /// <summary>Every table was done (or, a dry run, counted).</summary>
    Done,

    /// <summary>Another pass holds the lock: nothing was done.</summary>
    Busy,

    /// <summary>
    /// A table (or more) failed: its batches before the failure stay done, whole; the pass went on with the next tables, each done or
    /// failed on its own.
    /// </summary>
    Failed,
}

public sealed record RetentionSummary(RetentionVerdict Verdict, bool DryRun, ImmutableArray<RetentionResult> Families, TimeSpan Elapsed);

/// <summary>
/// One pass of data retention (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1, §12 step 9): each table's rows past its hold go, deleted by the
/// table's own SECURITY DEFINER function (V504) — the oldest first, a batch at a time, each batch one short transaction under its own
/// lock_timeout and statement_timeout, a breath between two. A dry run asks the same functions to count instead: what it says is what
/// a real pass would delete, the data unchanged. The cutoffs are the database's clock less each hold, read once a pass: the functions
/// check the hold against that same clock.
/// <list type="bullet">
/// <item>One pass at a time: a session advisory lock (<see cref="LockKey"/>); a second pass is refused, not queued.</item>
/// <item>A table that fails stops alone: the pass goes on with the next ones, and ends <see cref="RetentionVerdict.Failed"/>. A
///   cancellation stops the pass.</item>
/// <item>Each table's pass is one row of report.retention_run, failed or not.</item>
/// </list>
/// </summary>
public sealed partial class DataRetention(
    NpgsqlDataSource dataSource,
    IOptions<RetentionOptions> options,
    TimeProvider timeProvider,
    ILogger<DataRetention> logger)
{
    /// <summary>The session advisory lock of a pass ("RETAIN01").</summary>
    public const long LockKey = 0x5245_5441_494E_3031;

    /// <summary>How long a batch waits for a lock a game's own write holds, then gives up — and its table with it.</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How long one batch (or one dry run's count) may run.</summary>
    public static readonly TimeSpan StatementTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The tables and their holds (the owner, 2026-11-25; the machine's samples, 2026-11-27 — V515), in the order a pass takes
    /// them.</summary>
    public static readonly ImmutableArray<RetentionFamily> Families =
    [
        new("chat_message", "game.prune_chat_message", TimeSpan.FromDays(7)),
        new("live_round", "game.prune_live_round", TimeSpan.FromDays(30)),
        new("lode_sheet_fetch", "game.prune_lode_sheet_fetch", TimeSpan.FromDays(30)),
        new("host_sample", "report.prune_host_sample", TimeSpan.FromDays(7)),
    ];

    // SET takes no parameter: the numbers are this class's own constants.
    private static readonly string BatchSettingsSql = string.Create(
        CultureInfo.InvariantCulture,
        $"SET LOCAL lock_timeout = {(long)LockTimeout.TotalMilliseconds}; SET LOCAL statement_timeout = {(long)StatementTimeout.TotalMilliseconds}");

    /// <param name="by">Who asks (a person's name, or the schedule): written with each table's row.</param>
    /// <exception cref="NpgsqlException">The database could not be asked to the end: batches committed before it stay, whole.</exception>
    public async Task<RetentionSummary> RunAsync(string by, bool dryRun, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        by = by.Trim();
        if (by.Length > 100)
        {
            throw new ArgumentException("Who asks is at most 100 characters.", nameof(by));
        }

        var settings = options.Value;
        settings.Validate();
        var clock = Stopwatch.StartNew();
        await using var lockConnection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (!await TryLockAsync(lockConnection, cancellationToken).ConfigureAwait(false))
        {
            Log.Busy(logger, LockKey);
            return new RetentionSummary(RetentionVerdict.Busy, dryRun, [], clock.Elapsed);
        }

        try
        {
            var now = await ReadClockAsync(lockConnection, cancellationToken).ConfigureAwait(false);
            var results = ImmutableArray.CreateBuilder<RetentionResult>(Families.Length);
            foreach (var family in Families)
            {
                var cutoff = now - family.Hold;
                var started = await ReadClockAsync(lockConnection, cancellationToken).ConfigureAwait(false);
                long rows = 0;
                var batches = 0;
                string? failed = null;
                try
                {
                    if (dryRun)
                    {
                        rows = await PruneAsync(family, cutoff, settings.BatchSize, countOnly: true, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        while (true)
                        {
                            var deleted = await PruneAsync(family, cutoff, settings.BatchSize, countOnly: false, cancellationToken).ConfigureAwait(false);
                            batches++;
                            rows += deleted;
                            if (deleted < settings.BatchSize)
                            {
                                break;
                            }

                            await Task.Delay(settings.PauseBetweenBatches, timeProvider, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex) when ((ex is NpgsqlException or TimeoutException) && !cancellationToken.IsCancellationRequested)
                {
                    // Its batches committed before stay, whole; the next pass goes on from them.
                    failed = KindOf(ex);
                    Log.TableFailed(logger, family.Name, rows, batches, ex);
                }

                await WriteAsync(lockConnection, family, dryRun, cutoff, rows, batches, started, by, failed, cancellationToken).ConfigureAwait(false);
                results.Add(new RetentionResult(family.Name, cutoff, rows, batches, failed));
                if (failed is null)
                {
                    Log.TableDone(logger, family.Name, dryRun, rows, batches, cutoff);
                }
            }

            // A table that failed did not keep the others back; the pass says it failed all the same.
            var verdict = results.Any(r => r.Failed is not null) ? RetentionVerdict.Failed : RetentionVerdict.Done;
            return new RetentionSummary(verdict, dryRun, results.ToImmutable(), clock.Elapsed);
        }
        finally
        {
            await UnlockAsync(lockConnection).ConfigureAwait(false);
        }
    }

    /// <summary>One call of the table's function: a batch deleted in a transaction of its own, or (countOnly) every row due counted.</summary>
    private async Task<long> PruneAsync(RetentionFamily family, DateTimeOffset cutoff, int batch, bool countOnly, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var limits = new NpgsqlCommand(BatchSettingsSql, connection, transaction))
        {
            await limits.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        long counted;
        // The function's name is one of this class's own constants (Families), never anything read.
        await using (var prune = new NpgsqlCommand($"SELECT {family.Function}($1, $2, $3)", connection, transaction))
        {
            prune.CommandTimeout = checked((int)StatementTimeout.TotalSeconds + 5);
            prune.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff.ToUniversalTime() });
            prune.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = batch });
            prune.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = countOnly });
            counted = (long)(await prune.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return counted;
    }

    private static async Task WriteAsync(
        NpgsqlConnection connection,
        RetentionFamily family,
        bool dryRun,
        DateTimeOffset cutoff,
        long rows,
        int batches,
        DateTimeOffset started,
        string by,
        string? failed,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO report.retention_run (family, dry_run, cutoff, rows, batches, started_at, ran_by, failed)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = family.Name });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = dryRun });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rows });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = batches });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = started.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)failed ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The kind of a failure, never its message (as report.reconcile_run): a SQLSTATE, or the exception's type.</summary>
    private static string KindOf(Exception exception) =>
        exception is PostgresException postgres ? postgres.SqlState : exception.GetType().Name;

    private static async Task<DateTimeOffset> ReadClockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT clock_timestamp()", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : throw new InvalidOperationException("The database's clock read no row.");
    }

    private static async Task<bool> TryLockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock($1)", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = LockKey });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private async Task UnlockAsync(NpgsqlConnection connection)
    {
        try
        {
            await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock($1)", connection);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = LockKey });
            await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            // A broken connection holds no lock: its session is gone.
            Log.UnlockFailed(logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Data retention: another pass is running (advisory lock {LockKey} is held); this one did nothing")]
        public static partial void Busy(ILogger logger, long lockKey);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Data retention: {Family} done (dry run {DryRun}): {Rows} rows in {Batches} batches, older than {Cutoff:o}")]
        public static partial void TableDone(ILogger logger, string family, bool dryRun, long rows, int batches, DateTimeOffset cutoff);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Data retention: {Family} failed after {Rows} rows in {Batches} batches; what went stays gone, and the pass goes on with the next table")]
        public static partial void TableFailed(ILogger logger, string family, long rows, int batches, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Data retention: the advisory lock could not be released on its connection")]
        public static partial void UnlockFailed(ILogger logger, Exception exception);
    }
}
