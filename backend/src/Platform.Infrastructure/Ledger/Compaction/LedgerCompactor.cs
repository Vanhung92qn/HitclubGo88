using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Reconciliation;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>
/// One compaction run (docs/THIET-KE-P7B.md §8): rolls up every business day that is over into report.player_day — its
/// table-stack rounds in the same transaction (V505, <see cref="StatisticsSupplement"/>) — then
/// compacts — whole rounds, with every ledger transaction that references them — every round that ended before the start
/// of the business day <see cref="DetailDays"/> days back, in batches, each one database transaction. The database decides
/// and refuses (V016: ledger.compact_rounds and report.roll_up_day check every rule again); this class only asks, in order.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>One at a time: a session advisory lock (<see cref="LockKey"/>); a second run is refused, not queued.</item>
/// <item>Never over books that do not reconcile: a reconciliation runs first, and one violation of the books (every check
///   but those <see cref="ReconciliationChecks.IsOperational"/> names) refuses the run before anything is written — a
///   compaction would destroy the evidence. Another runs after, and its verdict is the run's.</item>
/// <item>Every decision about time is taken on the DATABASE's clock, the one that stamped when each round ended; business
///   days come from <see cref="BusinessCalendar"/>, the one place they are computed (CLAUDE.md rule 14).</item>
/// <item>Stopped between two batches (or killed in one), it leaves whole batches only; the next run goes on from there.</item>
/// </list>
/// </remarks>
public sealed partial class LedgerCompactor(
    NpgsqlDataSource dataSource,
    LedgerReconciler reconciler,
    BusinessCalendar calendar,
    IOptions<CompactionOptions> options,
    ILogger<LedgerCompactor> logger)
{
    /// <summary>Days of detail kept (the owner's decision, THIET-KE-P7.md §5). V016 refuses a younger cut-off on its own.</summary>
    public const int DetailDays = 30;

    /// <summary>How long after a business day ends it is rolled up: a money transaction lives seconds (V016 checks it too).</summary>
    public static readonly TimeSpan RollUpGrace = TimeSpan.FromMinutes(15);

    /// <summary>The session advisory lock of a run ("COMPACT1").</summary>
    public const long LockKey = 0x434F_4D50_4143_5431;

    /// <summary>The kinds of round, in the order a run compacts them: Tài Xỉu, Sicbo, card games, Bầu Cua (V022), Xóc Đĩa (V024),
    /// Rồng Hổ (V101), Lô Đề's draws (V131), Baccarat (V151), the mini slots' spins (V171), Roulette (V191), the big slots' X2 (V221), Xèng (V251), Sun Rồng (V231), Kỳ Lân (V291), Xì Dách (V261), the cc30 slot family's sessions (V281), Chắn (V321), Cờ Úp (V331), Bắn Cá's sessions (V341), the live games' rounds (V357, the last of the chain).</summary>
    private static readonly (short Kind, string Game)[] Kinds =
    [
        (LedgerReferenceKind.GameRound, "taixiu"),
        (LedgerReferenceKind.SicboRound, "sicbo"),
        (LedgerReferenceKind.TableRound, "cards"),
        (LedgerReferenceKind.BauCuaRound, "baucua"),
        (LedgerReferenceKind.XocDiaRound, "xocdia"),
        (LedgerReferenceKind.RongHoRound, "rongho"),
        (LedgerReferenceKind.LoDeDraw, "lode"),
        (LedgerReferenceKind.BaccaratRound, "baccarat"),
        (LedgerReferenceKind.SlotSpin, "slots"),
        (LedgerReferenceKind.TrenDuoiSession, "trenduoi"),
        (LedgerReferenceKind.RouletteRound, "roulette"),
        (LedgerReferenceKind.AviatorRound, "aviator"),
        (LedgerReferenceKind.SunRongRound, "sunrong"),
        (LedgerReferenceKind.BlackjackRound, "blackjack"),
        (LedgerReferenceKind.XengRound, "xeng"),
        (LedgerReferenceKind.KenoRound, "keno"),
        (LedgerReferenceKind.SlotGamble, "x2"),
        (LedgerReferenceKind.QilinRound, "qilin"),
        (LedgerReferenceKind.XiDachRound, "xidach"),
        (LedgerReferenceKind.Cc30SlotSession, "cc30slot"),
        (LedgerReferenceKind.ChanRound, "chan"),
        (LedgerReferenceKind.CoUpRound, "coup"),
        (LedgerReferenceKind.BanCaSession, "banca"),
        (LedgerReferenceKind.LiveRound, "live"),
    ];

    /// <summary>What a run heals before its first reconciliation: the rolled-up days without their table-stack rounds (V505).</summary>
    private static readonly ReconciliationCheck[] SupplementedFirst = [ReconciliationCheck.RolledUpDayHasItsTableStacks];

    /// <summary>Candidates a batch is cut from, in the order they ended.</summary>
    private const int Candidates = 2_000;

    /// <summary>A batch deletes tens of thousands of rows: more than the pool's default for one statement.</summary>
    private const int BatchCommandTimeoutSeconds = 120;

    private readonly CompactionOptions _options = Validated(options);

    /// <summary>
    /// Rolls up and compacts what is due, or — <paramref name="dryRun"/> — says what that would be and changes nothing.
    /// </summary>
    /// <param name="by">Who asks (a person's name, or the schedule): written with the run and every day rolled up.</param>
    /// <exception cref="NpgsqlException">The database could not be asked; batches committed before it stay committed.</exception>
    public async Task<CompactionSummary> RunAsync(string by, bool dryRun, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        if (by.Trim().Length > 100)
        {
            throw new ArgumentException("Who asks is at most 100 characters.", nameof(by));
        }

        var clock = Stopwatch.StartNew();
        await using var lockConnection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (!await TryLockAsync(lockConnection, cancellationToken).ConfigureAwait(false))
        {
            return Refused(
                $"another compaction is running (advisory lock {LockKey.ToString(CultureInfo.InvariantCulture)} is held)", null, clock);
        }

        try
        {
            // First, so that the reconciliation below need not report them: the empty escrows a request sent again after
            // its round was compacted opened. Nothing of money: an escrow with a coin or an entry is never swept.
            var swept = dryRun ? 0 : await SweepOrphanEscrowsAsync(cancellationToken).ConfigureAwait(false);
            // Then, before the reconciliation too: the days rolled up without their table-stack rounds — by the release before this
            // one, up to the deploy that replaced it (V505). One left so is a violation of the books, and would refuse the run.
            IReadOnlyList<SupplementedDay> supplemented = dryRun
                ? [.. (await StatisticsSupplement.MissingDaysAsync(dataSource, cancellationToken).ConfigureAwait(false)).Select(day => new SupplementedDay(day, null))]
                : await StatisticsSupplement.RunAsync(dataSource, by, logger, cancellationToken).ConfigureAwait(false);
            // A dry run writes nothing: the days it lists are still without their mark, which a real run would not see.
            var before = await ReconcileAsync(dryRun && supplemented.Count > 0 ? SupplementedFirst : [], cancellationToken).ConfigureAwait(false);
            if (!before.BooksClean)
            {
                return Refused(
                    $"the books do not reconcile ({before.BooksViolations} violations): nothing is compacted over them", before, clock) with
                {
                    OrphanEscrowsSwept = swept,
                    Supplemented = supplemented,
                };
            }

            var now = await DatabaseNowAsync(cancellationToken).ConfigureAwait(false);
            var days = await DaysToRollUpAsync(now, cancellationToken).ConfigureAwait(false);
            var cutoff = calendar.StartOf(calendar.BusinessDayOf(now).AddDays(-DetailDays));
            if (dryRun)
            {
                var planned = await PlanAsync(cutoff, days.Count > 0 ? days[^1].Until : null, cancellationToken).ConfigureAwait(false);
                return new CompactionSummary(CompactionVerdict.Planned, null, days, cutoff, null, null, planned, before, null, clock.Elapsed)
                {
                    Supplemented = supplemented,
                };
            }

            var rolled = new List<RolledUpDay>(days.Count);
            foreach (var day in days)
            {
                var (rows, tableStackRows) = await RollUpAsync(day, by, cancellationToken).ConfigureAwait(false);
                rolled.Add(day with { Rows = rows, TableStackRows = tableStackRows });
                Log.RolledUp(logger, day.Day, rows, tableStackRows);
            }

            long? run = null;
            DateTimeOffset? compactedUntil = null;
            var compacted = new List<CompactedRounds>(Kinds.Length);
            if (await AnyCompactableAsync(cutoff, cancellationToken).ConfigureAwait(false))
            {
                run = await StartAsync(by, cutoff, cancellationToken).ConfigureAwait(false);
                foreach (var (kind, game) in Kinds)
                {
                    compacted.Add(await CompactKindAsync(run.Value, cutoff, kind, game, cancellationToken).ConfigureAwait(false));
                }

                compactedUntil = await FinishAsync(run.Value, cancellationToken).ConfigureAwait(false);
            }

            var after = await ReconcileAsync([], cancellationToken).ConfigureAwait(false);
            var verdict = after.BooksClean ? CompactionVerdict.Done : CompactionVerdict.DoneNotClean;
            return new CompactionSummary(verdict, null, rolled, cutoff, run, compactedUntil, compacted, before, after, clock.Elapsed)
            {
                OrphanEscrowsSwept = swept,
                Supplemented = supplemented,
            };
        }
        finally
        {
            // Returned to the pool, the connection is reset (DISCARD ALL), which also lets go of the lock; this says it first.
            await UnlockAsync(lockConnection).ConfigureAwait(false);
        }
    }

    private static CompactionSummary Refused(string why, CompactionReconciliation? before, Stopwatch clock) =>
        new(CompactionVerdict.Refused, why, [], null, null, null, [], before, null, clock.Elapsed);

    private async Task<int> SweepOrphanEscrowsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT ledger.sweep_orphan_escrows()");
        command.CommandTimeout = BatchCommandTimeoutSeconds;
        return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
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

    /// <summary>
    /// A reconciliation around the run: its violations of the books are every check's but those of the running of the games, and
    /// but <paramref name="setAside"/> — what the run heals before it reconciles, which a dry run, writing nothing, still finds.
    /// </summary>
    private async Task<CompactionReconciliation> ReconcileAsync(IReadOnlyCollection<ReconciliationCheck> setAside, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var report = await reconciler.RunAsync(cancellationToken).ConfigureAwait(false);
        var books = report.Violations.Where(v => !ReconciliationChecks.IsOperational(v.Check) && !setAside.Contains(v.Check)).ToList();
        return new CompactionReconciliation(
            report.Violations.Count,
            books.Count,
            clock.Elapsed,
            [.. books.Take(5).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.Check} (subject {v.Subject}): {v.Detail}"))]);
    }

    private async Task<DateTimeOffset> DatabaseNowAsync(CancellationToken cancellationToken) =>
        await ReadAsync<DateTimeOffset>("SELECT clock_timestamp()", cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The database gave no time.");

    /// <summary>
    /// The one value of a one-row query, as <typeparamref name="T"/> (null for SQL NULL): read typed, never cast from what
    /// the driver chooses (a timestamptz comes as a DateTime, a date as a DateTime, unless asked for otherwise).
    /// </summary>
    private async Task<T?> ReadAsync<T>(string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
        where T : struct
    {
        await using var command = dataSource.CreateCommand(sql);
        command.CommandTimeout = BatchCommandTimeoutSeconds;
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"No row from: {sql}");
        }

        return await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<T>(0);
    }

    /// <summary>
    /// The business days over (and their grace) that are not rolled up yet, in order: from the day after the horizon, or —
    /// before the first roll-up — from the day the first round ended.
    /// </summary>
    private async Task<List<RolledUpDay>> DaysToRollUpAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        DateOnly next;
        if (await ReadAsync<DateOnly>("SELECT h.rolled_up_day FROM report.horizon() AS h", cancellationToken).ConfigureAwait(false) is { } newest)
        {
            next = newest.AddDays(1);
        }
        else
        {
            var first = await ReadAsync<DateTimeOffset>(
                """
                SELECT min(x.ended_at)
                  FROM (SELECT min(coalesce(r.settled_at, r.voided_at)) AS ended_at FROM game.round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.sicbo_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.baucua_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.xocdia_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.rongho_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.lode_draw AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.baccarat_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.roulette_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.xeng_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(coalesce(r.settled_at, r.voided_at)) FROM game.keno_round AS r WHERE r.status IN (3, 4)
                        UNION ALL
                        SELECT min(r.ended_at) FROM game.card_round AS r WHERE r.status IN (2, 3)) AS x
                """,
                cancellationToken).ConfigureAwait(false);
            if (first is not { } ended)
            {
                return [];
            }

            next = calendar.BusinessDayOf(ended);
        }

        var days = new List<RolledUpDay>();
        while (calendar.StartOf(next.AddDays(1)) + RollUpGrace <= now)
        {
            days.Add(new RolledUpDay(next, calendar.StartOf(next), calendar.StartOf(next.AddDays(1)), null));
            next = next.AddDays(1);
        }

        return days;
    }

    /// <summary>
    /// Rolls up a day and adds its table-stack rounds (V505) in ONE transaction: a day this release rolls up is never without them.
    /// The rows each wrote — 0 for what a run that died after it had written already, with these bounds.
    /// </summary>
    private async Task<(int Rows, int TableStackRows)> RollUpAsync(RolledUpDay day, string by, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        int rows;
        await using (var command = new NpgsqlCommand("SELECT report.roll_up_day($1, $2, $3, $4)", connection, transaction))
        {
            command.CommandTimeout = BatchCommandTimeoutSeconds;
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day.Day });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = day.From });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = day.Until });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by.Trim() });
            // NULL: rolled up already, with these bounds (a run that died after it): nothing written now.
            rows = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int written ? written : 0;
        }

        var tableStackRows = await StatisticsSupplement.SupplementAsync(connection, transaction, day.Day, by, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (rows, tableStackRows ?? 0);
    }

    private async Task<bool> AnyCompactableAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM ledger.compactable_rounds(ledger.compaction_limit($1)))");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// A dry run's answer: the rounds a run would compact — up to its cut-off, and up to the horizon as the days it would
    /// roll up first leave it.
    /// </summary>
    private async Task<List<CompactedRounds>> PlanAsync(DateTimeOffset cutoff, DateTimeOffset? rolledUpUntil, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT c.reference_kind, count(*),
                   coalesce(sum((SELECT count(*) FROM ledger.transaction AS t WHERE t.reference_kind = c.reference_kind AND t.reference_id = c.round_id)), 0)
              FROM ledger.compactable_rounds(least($1, coalesce($2, (SELECT h.rolled_up_until FROM report.horizon() AS h), '-infinity'::timestamptz))) AS c
             GROUP BY c.reference_kind
            """);
        command.CommandTimeout = BatchCommandTimeoutSeconds;
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = rolledUpUntil is { } until ? until : DBNull.Value });
        var counts = new Dictionary<short, (long Rounds, long Transactions)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                counts[reader.GetInt16(0)] = (reader.GetInt64(1), Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture));
            }
        }

        return
        [
            .. Kinds.Select(k => counts.TryGetValue(k.Kind, out var c)
                ? new CompactedRounds(k.Kind, k.Game, 0, c.Rounds, c.Transactions, 0, new Dictionary<string, long>(), TimeSpan.Zero)
                : new CompactedRounds(k.Kind, k.Game, 0, 0, 0, 0, new Dictionary<string, long>(), TimeSpan.Zero)),
        ];
    }

    private async Task<long> StartAsync(string by, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT ledger.start_compaction($1, $2)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by.Trim() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private async Task<DateTimeOffset> FinishAsync(long run, CancellationToken cancellationToken) =>
        await ReadAsync<DateTimeOffset>(
            "SELECT ledger.finish_compaction($1)",
            cancellationToken,
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run }).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"Compaction run {run} finished with no limit.");

    private async Task<CompactedRounds> CompactKindAsync(long run, DateTimeOffset cutoff, short kind, string game, CancellationToken cancellationToken)
    {
        var batches = 0;
        long rounds = 0, transactions = 0, entries = 0;
        var slowest = TimeSpan.Zero;
        var rows = new Dictionary<string, long>(StringComparer.Ordinal);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = await NextBatchAsync(cutoff, kind, cancellationToken).ConfigureAwait(false);
            if (batch.Count == 0)
            {
                break;
            }

            var started = Stopwatch.GetTimestamp();
            var done = await CompactBatchAsync(run, kind, batch, cancellationToken).ConfigureAwait(false);
            var took = Stopwatch.GetElapsedTime(started);
            slowest = took > slowest ? took : slowest;
            batches++;
            rounds += done.Rounds;
            transactions += done.Transactions;
            entries += done.Entries;
            foreach (var (table, count) in done.Rows)
            {
                rows[table] = rows.GetValueOrDefault(table) + count;
            }

            Log.Batch(logger, done.Id, game, done.Rounds, done.Transactions, done.Entries);
            if (_options.PauseBetweenBatches > TimeSpan.Zero)
            {
                await Task.Delay(_options.PauseBetweenBatches, cancellationToken).ConfigureAwait(false);
            }
        }

        return new CompactedRounds(kind, game, batches, rounds, transactions, entries, rows, slowest);
    }

    /// <summary>The next rounds to compact, in the order they ended, up to <see cref="CompactionOptions.TransactionsPerBatch"/> transactions.</summary>
    private async Task<List<long>> NextBatchAsync(DateTimeOffset cutoff, short kind, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT c.round_id,
                   (SELECT count(*) FROM ledger.transaction AS t WHERE t.reference_kind = c.reference_kind AND t.reference_id = c.round_id)
              FROM ledger.compactable_rounds(ledger.compaction_limit($1)) AS c
             WHERE c.reference_kind = $2
             ORDER BY c.ended_at, c.round_id
             LIMIT $3
            """);
        command.CommandTimeout = BatchCommandTimeoutSeconds;
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = kind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Candidates });

        var batch = new List<long>();
        long budget = _options.TransactionsPerBatch;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var count = reader.GetInt64(1);
            if (batch.Count > 0 && count > budget)
            {
                break;
            }

            batch.Add(reader.GetInt64(0));
            budget -= count;
        }

        return batch;
    }

    private async Task<(long Id, long Rounds, long Transactions, long Entries, Dictionary<string, long> Rows)> CompactBatchAsync(
        long run, short kind, List<long> rounds, CancellationToken cancellationToken)
    {
        long id;
        await using (var command = dataSource.CreateCommand("SELECT ledger.compact_rounds($1, $2, $3)"))
        {
            command.CommandTimeout = BatchCommandTimeoutSeconds;
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = kind });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.ToArray() });
            id = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await using var read = dataSource.CreateCommand(
            "SELECT b.rounds, b.transactions, b.entries, b.rows_deleted::text FROM ledger.compaction_batch AS b WHERE b.id = $1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Compaction batch {id} was committed and cannot be read back.");
        }

        var rows = JsonSerializer.Deserialize<Dictionary<string, long>>(reader.GetString(3))
                   ?? throw new InvalidOperationException($"Compaction batch {id} has no rows_deleted.");
        return (id, reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), rows);
    }

    private static CompactionOptions Validated(IOptions<CompactionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Compaction: day {Day} rolled up into {Rows} statistics rows and {TableStackRows} of the table stack's")]
        public static partial void RolledUp(ILogger logger, DateOnly day, int rows, int tableStackRows);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Compaction: batch {Batch} removed {Rounds} {Game} rounds, {Transactions} ledger transactions and {Entries} entries")]
        public static partial void Batch(ILogger logger, long batch, string game, long rounds, long transactions, long entries);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Compaction: the advisory lock could not be let go explicitly; the session's end lets go of it")]
        public static partial void UnlockFailed(ILogger logger, Exception exception);
    }
}
