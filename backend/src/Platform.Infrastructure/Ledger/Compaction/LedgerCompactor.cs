using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>
/// One compaction run (docs/THIET-KE-P7B.md §8): rolls up every business day that is over into report.player_day — its
/// table-stack rounds in the same transaction (V505, <see cref="StatisticsSupplement"/>) — then
/// compacts — whole rounds, with every ledger transaction that references them — every round that ended before the start
/// of the business day <see cref="DetailDays"/> days back, in batches, each one database transaction; last, the card tables
/// closed before it, whole (V506: their rounds, sittings and buy-ins, and the ledger transactions of those). The database
/// decides and refuses (V016: ledger.compact_rounds and report.roll_up_day, V506: ledger.compact_card_tables check every
/// rule again); this class only asks, in order.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>One at a time: a session advisory lock (<see cref="LockKey"/>); a second run is refused, not queued.</item>
/// <item>Never over books that do not reconcile: a reconciliation runs first, and one violation of the books (every check
///   but those <see cref="ReconciliationChecks.IsOperational"/> names) refuses the run before anything is written — a
///   compaction would destroy the evidence. Another runs after, and its verdict is the run's.</item>
/// <item>Every decision about time is taken on the DATABASE's clock, the one that stamped when each round ended; business
///   days come from <see cref="BusinessCalendar"/>, the one place they are computed (CLAUDE.md rule 14).</item>
/// <item>Stopped between two batches (or killed in one), it leaves whole batches only; the next run goes on from there — and marks
///   the run it left open abandoned (V557).</item>
/// <item>A kind of round whose batch fails stops alone (V557): the run goes on with the next kind, and ends partly instead of
///   finishing — so that compaction_run.compacted_until still says "every round before it went". A cancellation stops the run.</item>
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

    /// <summary>
    /// The most closed card tables in one batch (ledger.compact_card_tables takes up to 5,000): a table of the hold model brings no
    /// ledger transaction to count against <see cref="CompactionOptions.TransactionsPerBatch"/>, only its sittings and itself.
    /// </summary>
    public const int TablesPerBatch = 1_000;

    /// <summary>A batch deletes tens of thousands of rows: more than the pool's default for one statement.</summary>
    private const int BatchCommandTimeoutSeconds = 120;

    /// <summary>The attempt's row is one insert: it may not keep a run — or a stopping worker — waiting longer than this.</summary>
    private const int AttemptCommandTimeoutSeconds = 10;

    private readonly CompactionOptions _options = Validated(options);

    /// <summary>
    /// Rolls up and compacts what is due, or — <paramref name="dryRun"/> — says what that would be and changes nothing. Every attempt
    /// ends with one row of report.compaction_attempt (V514), whatever it did — refused, planned, done, done partly, failed — written on the
    /// connection it held its lock on, after everything it committed; one that cannot be written is logged, and changes nothing else.
    /// </summary>
    /// <param name="by">Who asks (a person's name, or the schedule): written with the run, every day rolled up and the attempt's row.</param>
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
        var attempt = new AttemptSoFar();
        Exception? failure = null;
        CompactionSummary summary;
        try
        {
            if (!await TryLockAsync(lockConnection, cancellationToken).ConfigureAwait(false))
            {
                summary = attempt.Ends(Refused(
                    $"another compaction is running (advisory lock {LockKey.ToString(CultureInfo.InvariantCulture)} is held)",
                    CompactionRefusalKind.LockHeld, null, clock));
            }
            else
            {
                attempt.Locked = true;
                summary = attempt.Ends(await RunLockedAsync(lockConnection, by, dryRun, attempt, clock, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (Exception thrown)
        {
            // Remembered for the attempt's row, and thrown on as it came: the caller sees the attempt's own exception (the lead).
            failure = thrown;
            throw;
        }
        finally
        {
            // One row of what the attempt was (V514) — after every batch of it committed, on the connection it held its lock on: never
            // a second connection while this one is held (P1). A row that cannot be written is logged; nothing else changes.
            attempt.Recorded = await RecordAttemptAsync(lockConnection, by, dryRun, attempt, failure, clock).ConfigureAwait(false);
            if (attempt.Locked)
            {
                // Returned to the pool, the connection is reset (DISCARD ALL), which also lets go of the lock; this says it first.
                await UnlockAsync(lockConnection).ConfigureAwait(false);
            }
        }

        return summary with { AttemptRecorded = attempt.Recorded };
    }

    /// <summary>
    /// The attempt once it holds the lock (on <paramref name="lockConnection"/>): what <see cref="RunAsync"/> says, the run it opened noted
    /// in <paramref name="attempt"/>.
    /// </summary>
    private async Task<CompactionSummary> RunLockedAsync(
        NpgsqlConnection lockConnection, string by, bool dryRun, AttemptSoFar attempt, Stopwatch clock, CancellationToken cancellationToken)
    {
        // Before anything: the runs an attempt that died left open (killed, or stopped in a kind) — no run can be going on, this one
        // holds the lock — are marked abandoned (V557), so that the page does not take them for one running. Their batches stay.
        IReadOnlyList<long> abandoned = dryRun ? [] : await AbandonAsync(lockConnection, cancellationToken).ConfigureAwait(false);
        foreach (var open in abandoned)
        {
            Log.Abandoned(logger, open);
        }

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
                $"the books do not reconcile ({before.BooksViolations} violations): nothing is compacted over them",
                CompactionRefusalKind.BooksNotClean, before, clock) with
            {
                OrphanEscrowsSwept = swept,
                Supplemented = supplemented,
                Abandoned = abandoned,
            };
        }

        var now = await DatabaseNowAsync(cancellationToken).ConfigureAwait(false);
        var days = await DaysToRollUpAsync(now, cancellationToken).ConfigureAwait(false);
        var cutoff = calendar.StartOf(calendar.BusinessDayOf(now).AddDays(-DetailDays));
        if (dryRun)
        {
            var horizon = days.Count > 0 ? days[^1].Until : (DateTimeOffset?)null;
            var planned = await PlanAsync(cutoff, horizon, cancellationToken).ConfigureAwait(false);
            var plannedTables = await PlanTablesAsync(cutoff, horizon, cancellationToken).ConfigureAwait(false);
            if (plannedTables.Failed is null)
            {
                plannedTables = plannedTables with { Failed = await TablesNotReadyAsync(cancellationToken).ConfigureAwait(false) };
            }

            return new CompactionSummary(CompactionVerdict.Planned, null, days, cutoff, null, null, planned, before, null, clock.Elapsed)
            {
                Supplemented = supplemented,
                Tables = plannedTables,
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
        CompactedTables? tables = null;
        if (await AnyCompactableAsync(cutoff, cancellationToken).ConfigureAwait(false))
        {
            run = await StartAsync(by, cutoff, cancellationToken).ConfigureAwait(false);
            attempt.Run = run;
            foreach (var (kind, game) in Kinds)
            {
                // A kind whose batch fails stops alone, and says why (V557): the next kinds go on.
                compacted.Add(await CompactKindAsync(run.Value, cutoff, kind, game, cancellationToken).ConfigureAwait(false));
            }

            // Last: a table of the hold model goes once its rounds went above. A batch of them the database refuses stops them
            // alone — the run goes to its end without them. Not at all without the indexes their deletes need.
            tables = await TablesNotReadyAsync(cancellationToken).ConfigureAwait(false) is { } notReady
                ? new CompactedTables(0, 0, 0, 0, 0, new Dictionary<string, long>(), TimeSpan.Zero, notReady)
                : await CompactTablesAsync(run.Value, cutoff, cancellationToken).ConfigureAwait(false);

            // Finished, the run says "every round that ended before compacted_until went" — not so with a kind left behind: the run
            // ends partly instead, naming the kinds (V557), and the mark of the run before it stands.
            string[] failedKinds = [.. compacted.Where(k => k.Failed is not null).Select(k => k.Game)];
            if (failedKinds.Length > 0)
            {
                await EndPartlyAsync(run.Value, failedKinds, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                compactedUntil = await FinishAsync(run.Value, cancellationToken).ConfigureAwait(false);
            }
        }

        var after = await ReconcileAsync([], cancellationToken).ConfigureAwait(false);
        var verdict = !after.BooksClean ? CompactionVerdict.DoneNotClean
            : tables?.Failed is not null || compacted.Any(k => k.Failed is not null) ? CompactionVerdict.DonePartly
            : CompactionVerdict.Done;
        return new CompactionSummary(verdict, null, rolled, cutoff, run, compactedUntil, compacted, before, after, clock.Elapsed)
        {
            OrphanEscrowsSwept = swept,
            Supplemented = supplemented,
            Tables = tables,
            Abandoned = abandoned,
        };
    }

    private static CompactionSummary Refused(string why, CompactionRefusalKind kind, CompactionReconciliation? before, Stopwatch clock) =>
        new(CompactionVerdict.Refused, why, [], null, null, null, [], before, null, clock.Elapsed) { RefusedFor = kind };

    /// <summary>
    /// Writes the attempt's one row of report.compaction_attempt (V514) on <paramref name="connection"/> — the one it held its lock on —
    /// in a statement of its own, after everything it committed. A row that cannot be written is logged and nothing else: the attempt's
    /// verdict, and what it threw, stand (the lead, 2026-11-26) — this runs in a finally, where anything thrown would take their place.
    /// Says whether the row was written.
    /// </summary>
    private async Task<bool> RecordAttemptAsync(NpgsqlConnection connection, string by, bool dryRun, AttemptSoFar attempt, Exception? failure, Stopwatch clock)
    {
        var verdict = "not known";
        try
        {
            var record = CompactionAttempts.Of(attempt.Summary, failure);
            verdict = CompactionAttempts.WordOf(record.Verdict);
            await using var command = new NpgsqlCommand("SELECT report.record_compaction_attempt($1, $2, $3, $4, $5, $6, $7)", connection);
            command.CommandTimeout = AttemptCommandTimeoutSeconds;
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = clock.ElapsedMilliseconds });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by.Trim() });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = dryRun });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = record.Verdict });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = record.Refusal is { } refusal ? refusal : DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = record.Why is { } why ? why : DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Bigint,
                Value = (attempt.Summary?.RunId ?? attempt.Run) is { } run ? run : DBNull.Value,
            });
            await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // The row never changes what the attempt says, nor what it threw: whatever keeps it from being written is logged.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.AttemptNotRecorded(logger, ex, verdict);
            return false;
        }
    }

    /// <summary>What an attempt was so far: whether it took the lock, the run it opened, how it ended, whether its row was written.</summary>
    private sealed class AttemptSoFar
    {
        public bool Locked { get; set; }

        public bool Recorded { get; set; }

        public long? Run { get; set; }

        public CompactionSummary? Summary { get; private set; }

        public CompactionSummary Ends(CompactionSummary summary)
        {
            Summary = summary;
            return summary;
        }
    }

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

    /// <summary>
    /// Whether a run has anything to compact: a round of any kind, else a closed card table. The card tables never hold the rounds
    /// back (the lead, 2026-11-25): their candidates are asked only when no round is, and their failing to answer starts the run
    /// anyway — the tables' own loop asks again and names what failed (DonePartly).
    /// </summary>
    private async Task<bool> AnyCompactableAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        if (await AnyAsync("SELECT EXISTS (SELECT 1 FROM ledger.compactable_rounds(ledger.compaction_limit($1)))", cutoff, cancellationToken)
                .ConfigureAwait(false))
        {
            return true;
        }

        try
        {
            return await AnyAsync("SELECT EXISTS (SELECT 1 FROM ledger.compactable_card_tables(ledger.compaction_limit($1)))", cutoff, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (NpgsqlException) when (!cancellationToken.IsCancellationRequested)
        {
            return true;
        }
    }

    private async Task<bool> AnyAsync(string sql, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.CommandTimeout = BatchCommandTimeoutSeconds;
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

    /// <summary>Ends a run partly (V557): the kinds of round that stopped, by name; its compacted_until stays empty.</summary>
    private async Task EndPartlyAsync(long run, string[] failedKinds, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT ledger.end_compaction($1, $2)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = failedKinds });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Marks abandoned the runs left open — neither finished nor ended — by an attempt that died (V557), on the connection that holds the
    /// lock: the database refuses another. Their ids, in order.
    /// </summary>
    private static async Task<IReadOnlyList<long>> AbandonAsync(NpgsqlConnection lockConnection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT ledger.abandon_compactions()", lockConnection);
        return (long[])(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// One kind of round, batch after batch, to the end of what is due. A batch that fails — the database refused it or could not be
    /// asked, its answer did not come back clean (it may have committed: the next run reads what is there), or its record could not be
    /// read back — stops the kind alone (V557): the batches before it stay whole, the failure is named, and the run goes on with the
    /// next kind. A cancellation is no failure of the kind: it stops the run.
    /// </summary>
    private async Task<CompactedRounds> CompactKindAsync(long run, DateTimeOffset cutoff, short kind, string game, CancellationToken cancellationToken)
    {
        var batches = 0;
        long rounds = 0, transactions = 0, entries = 0;
        var slowest = TimeSpan.Zero;
        var rows = new Dictionary<string, long>(StringComparer.Ordinal);
        string? failed = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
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
            }
            catch (Exception ex) when (IsBatchFailure(ex) && !cancellationToken.IsCancellationRequested)
            {
                failed = DatabaseErrors.Describe(ex);
                Log.KindFailed(logger, ex, game, batches, failed);
                break;
            }

            if (_options.PauseBetweenBatches > TimeSpan.Zero)
            {
                await Task.Delay(_options.PauseBetweenBatches, cancellationToken).ConfigureAwait(false);
            }
        }

        return new CompactedRounds(kind, game, batches, rounds, transactions, entries, rows, slowest) { Failed = failed };
    }

    /// <summary>
    /// What stops one kind of round, not the run: the database's refusal or its absence (an Npgsql failure, a timeout), and a batch that
    /// committed but cannot be read back (<see cref="CompactBatchAsync"/>: an InvalidOperationException, its JSON not read).
    /// </summary>
    private static bool IsBatchFailure(Exception exception) =>
        exception is NpgsqlException or InvalidOperationException or JsonException or TimeoutException;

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

    /// <summary>
    /// The closed card tables (V506), in batches, in the order they closed — after every kind of round. A batch that fails — refused
    /// (LDG08: a table of it may not go, or its money is not what its rows say — the message names the table), not asked, or with no
    /// clean answer to its COMMIT (<see cref="CompactTableBatchAsync"/> says which) — stops the tables alone: what went before it
    /// stays, and the run goes to its end (finished, unless a kind of round stopped). The next run asks again.
    /// </summary>
    private async Task<CompactedTables> CompactTablesAsync(long run, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var batches = 0;
        long tables = 0, rounds = 0, transactions = 0, entries = 0;
        var slowest = TimeSpan.Zero;
        var rows = new Dictionary<string, long>(StringComparer.Ordinal);
        CardTablesFailure? failed = null;
        while (failed is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<long> batch;
            try
            {
                batch = await NextTablesAsync(cutoff, cancellationToken).ConfigureAwait(false);
            }
            catch (NpgsqlException ex) when (!cancellationToken.IsCancellationRequested)
            {
                failed = Failed([], CardTablesFailureKind.Refused, DatabaseErrors.Describe(ex), ex);
                break;
            }

            if (batch.Count == 0)
            {
                break;
            }

            var started = Stopwatch.GetTimestamp();
            var (id, outcome, error) = await CompactTableBatchAsync(run, batch, cancellationToken).ConfigureAwait(false);
            if (outcome is { } kind)
            {
                failed = Failed(batch, kind, DatabaseErrors.Describe(error!), error);
                break;
            }

            var took = Stopwatch.GetElapsedTime(started);
            slowest = took > slowest ? took : slowest;
            batches++;
            try
            {
                var done = await ReadTableBatchAsync(id, cancellationToken).ConfigureAwait(false);
                tables += done.Tables;
                rounds += done.Rounds;
                transactions += done.Transactions;
                entries += done.Entries;
                foreach (var (table, count) in done.Rows)
                {
                    rows[table] = rows.GetValueOrDefault(table) + count;
                }

                Log.TableBatch(logger, id, done.Tables, done.Rounds, done.Transactions, done.Entries);
            }
            catch (NpgsqlException ex) when (!cancellationToken.IsCancellationRequested)
            {
                failed = Failed(batch, CardTablesFailureKind.Unread,
                    string.Create(CultureInfo.InvariantCulture, $"batch {id} was compacted; its record could not be read back: {DatabaseErrors.Describe(ex)}"), ex);
                break;
            }

            if (_options.PauseBetweenBatches > TimeSpan.Zero)
            {
                await Task.Delay(_options.PauseBetweenBatches, cancellationToken).ConfigureAwait(false);
            }
        }

        return new CompactedTables(batches, tables, rounds, transactions, entries, rows, slowest, failed);
    }

    private CardTablesFailure Failed(List<long> batch, CardTablesFailureKind kind, string why, Exception? exception)
    {
        var failure = new CardTablesFailure(batch, why, kind);
        if (kind == CardTablesFailureKind.NotReady)
        {
            Log.TablesNotReady(logger, exception, why);
        }
        else
        {
            Log.TablesFailed(logger, exception, failure.Said, batch.Count, Named(batch), why);
        }

        return failure;
    }

    /// <summary>
    /// The indexes every deleted card table is checked through (V507, V508) — the foreign keys of its sittings and rounds look them up
    /// by table_id — that are missing or not valid and ready, by name: '' when both are. A CONCURRENTLY build that gave way leaves its
    /// index INVALID; without them each deleted table reads game.card_seat and game.card_round whole, a batch runs into the runtime
    /// role's statement timeout and rolls back, run after run.
    /// </summary>
    internal const string TableIndexesSql = """
        SELECT coalesce(string_agg(w.name, ', ' ORDER BY w.name), '')
          FROM (VALUES ('ix_card_seat_table', 'game.card_seat'), ('ix_card_round_table', 'game.card_round')) AS w(name, on_table)
         WHERE NOT EXISTS (SELECT 1
                             FROM pg_catalog.pg_index AS i
                             JOIN pg_catalog.pg_class AS c ON c.oid = i.indexrelid
                             JOIN pg_catalog.pg_attribute AS a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
                            WHERE c.relname = w.name AND c.relnamespace = 'game'::regnamespace
                              AND i.indrelid = w.on_table::regclass AND i.indnatts = 1 AND a.attname = 'table_id'
                              AND i.indisvalid AND i.indisready)
        """;

    /// <summary>
    /// The brake of the card tables (the lead, 2026-11-25): null when their indexes are there, valid and ready; else why no batch is
    /// asked this run — named in the summary and the log. Reading them failing keeps the tables back too: a brake fails closed.
    /// </summary>
    private async Task<CardTablesFailure?> TablesNotReadyAsync(CancellationToken cancellationToken)
    {
        string missing;
        try
        {
            await using var command = dataSource.CreateCommand(TableIndexesSql);
            missing = (string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }
        catch (NpgsqlException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed([], CardTablesFailureKind.NotReady, $"the card tables' indexes could not be read: {DatabaseErrors.Describe(ex)}", ex);
        }

        return missing.Length == 0
            ? null
            : Failed([], CardTablesFailureKind.NotReady,
                $"the card tables' index(es) {missing} (V507, V508) are missing or not valid: every deleted table would read game.card_seat and game.card_round whole",
                null);
    }

    /// <summary>The first tables of a batch as a log names them: up to 50, then how many more.</summary>
    private static string Named(List<long> tables) =>
        tables.Count == 0 ? "none (the candidates could not be read)"
        : tables.Count <= 50 ? string.Join(", ", tables)
        : string.Create(CultureInfo.InvariantCulture, $"{string.Join(", ", tables.Take(50))} and {tables.Count - 50} more");

    /// <summary>
    /// The candidates of a batch of card tables, with how many ledger transactions each takes along: one statement, every table of
    /// the page at once (at production size, 1,000 of 54,000 candidates in 1.7 s on pg-test).
    /// </summary>
    internal const string NextTablesSql = """
        WITH c AS MATERIALIZED (
            SELECT c.table_id, c.closed_at
              FROM ledger.compactable_card_tables(ledger.compaction_limit($1)) AS c
             ORDER BY c.closed_at, c.table_id
             LIMIT $2
        ), moves AS (
            SELECT s.table_id
              FROM game.card_seat AS s
              JOIN c ON c.table_id = s.table_id
              JOIN ledger.transaction AS t ON t.reference_kind = 10 AND t.reference_id = s.id
            UNION ALL
            SELECT r.table_id
              FROM game.card_round AS r
              JOIN c ON c.table_id = r.table_id
              JOIN ledger.transaction AS t ON t.reference_kind = 9 AND t.reference_id = r.id
        ), counted AS (
            SELECT m.table_id, count(*) AS n FROM moves AS m GROUP BY m.table_id
        )
        SELECT c.table_id, coalesce(x.n, 0)
          FROM c
          LEFT JOIN counted AS x ON x.table_id = c.table_id
         ORDER BY c.closed_at, c.table_id
        """;

    /// <summary>
    /// The next closed card tables to compact, in the order they closed: up to <see cref="TablesPerBatch"/>, and while their ledger
    /// transactions stay within <see cref="CompactionOptions.TransactionsPerBatch"/> (one table at least).
    /// </summary>
    private async Task<List<long>> NextTablesAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(NextTablesSql);
        command.CommandTimeout = BatchCommandTimeoutSeconds;
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = TablesPerBatch });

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

    /// <summary>
    /// ledger.compact_card_tables in a transaction of its own, so that what went wrong says what became of the batch (the lead,
    /// 2026-11-25): before its COMMIT — an error, a connection lost, a timeout — nothing committed (refused); at its COMMIT, an ERROR is
    /// a refusal, anything else — the connection lost, a session ended under it (FATAL) — no clean answer (unknown: it may have
    /// committed). The batch's id, or what became of it and why.
    /// </summary>
    private async Task<(long Id, CardTablesFailureKind? Outcome, NpgsqlException? Error)> CompactTableBatchAsync(
        long run, List<long> tables, CancellationToken cancellationToken)
    {
        NpgsqlConnection? connection = null;
        NpgsqlTransaction? transaction = null;
        try
        {
            long id;
            try
            {
                connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using var command = new NpgsqlCommand("SELECT ledger.compact_card_tables($1, $2)", connection, transaction);
                command.CommandTimeout = BatchCommandTimeoutSeconds;
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = tables.ToArray() });
                id = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }
            catch (NpgsqlException ex) when (!cancellationToken.IsCancellationRequested)
            {
                // No COMMIT was sent: the transaction rolls back, with the error or with its session.
                return (0, CardTablesFailureKind.Refused, ex);
            }

            try
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (!cancellationToken.IsCancellationRequested && ex.InvariantSeverity == "ERROR")
            {
                return (0, CardTablesFailureKind.Refused, ex);
            }
            catch (NpgsqlException ex) when (!cancellationToken.IsCancellationRequested)
            {
                return (0, CardTablesFailureKind.Unknown, ex);
            }

            return (id, null, null);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }

            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>A batch of card tables committed, read back: what it counted.</summary>
    private async Task<(long Tables, long Rounds, long Transactions, long Entries, Dictionary<string, long> Rows)> ReadTableBatchAsync(
        long id, CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            "SELECT b.tables, b.rounds, b.transactions, b.entries, b.rows_deleted::text FROM ledger.compaction_batch AS b WHERE b.id = $1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Compaction batch {id} was committed and cannot be read back.");
        }

        var rows = JsonSerializer.Deserialize<Dictionary<string, long>>(reader.GetString(4))
                   ?? throw new InvalidOperationException($"Compaction batch {id} has no rows_deleted.");
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), rows);
    }

    /// <summary>
    /// A dry run's answer for the card tables: those compactable now, up to its cut-off and the horizon as the days it would roll up
    /// first leave it, with their rounds and ledger transactions. Not counted: the tables of the hold model whose last rounds the
    /// run compacts first — a run takes them too. Their candidates failing to answer is said like a run says it, the rounds' plan
    /// shown all the same.
    /// </summary>
    private async Task<CompactedTables> PlanTablesAsync(DateTimeOffset cutoff, DateTimeOffset? rolledUpUntil, CancellationToken cancellationToken)
    {
        try
        {
            return await CountTablesAsync(cutoff, rolledUpUntil, cancellationToken).ConfigureAwait(false);
        }
        catch (NpgsqlException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new CompactedTables(0, 0, 0, 0, 0, new Dictionary<string, long>(), TimeSpan.Zero,
                Failed([], CardTablesFailureKind.Refused, DatabaseErrors.Describe(ex), ex));
        }
    }

    private async Task<CompactedTables> CountTablesAsync(DateTimeOffset cutoff, DateTimeOffset? rolledUpUntil, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            WITH c AS MATERIALIZED (
                SELECT c.table_id
                  FROM ledger.compactable_card_tables(least($1, coalesce($2, (SELECT h.rolled_up_until FROM report.horizon() AS h), '-infinity'::timestamptz))) AS c
            ), seats AS MATERIALIZED (
                SELECT s.id FROM game.card_seat AS s JOIN c ON c.table_id = s.table_id
            ), rounds AS MATERIALIZED (
                SELECT r.id FROM game.card_round AS r JOIN c ON c.table_id = r.table_id
            )
            SELECT (SELECT count(*) FROM c), (SELECT count(*) FROM rounds),
                   (SELECT count(*) FROM seats JOIN ledger.transaction AS t ON t.reference_kind = 10 AND t.reference_id = seats.id)
                 + (SELECT count(*) FROM rounds JOIN ledger.transaction AS t ON t.reference_kind = 9 AND t.reference_id = rounds.id)
            """);
        command.CommandTimeout = BatchCommandTimeoutSeconds;
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = rolledUpUntil is { } until ? until : DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The card tables a run would compact could not be counted.");
        }

        return new CompactedTables(0, reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), 0, new Dictionary<string, long>(), TimeSpan.Zero, null);
    }

    private static CompactionOptions Validated(IOptions<CompactionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Compaction: day {Day:yyyy-MM-dd} rolled up into {Rows} statistics rows and {TableStackRows} of the table stack's")]
        public static partial void RolledUp(ILogger logger, DateOnly day, int rows, int tableStackRows);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Compaction: batch {Batch} removed {Rounds} {Game} rounds, {Transactions} ledger transactions and {Entries} entries")]
        public static partial void Batch(ILogger logger, long batch, string game, long rounds, long transactions, long entries);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Compaction: batch {Batch} removed {Tables} closed card tables, with {Rounds} rounds, {Transactions} ledger transactions and {Entries} entries")]
        public static partial void TableBatch(ILogger logger, long batch, long tables, long rounds, long transactions, long entries);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Compaction: a batch of {Count} closed card tables {Said}, and no more of them this run — tables {Tables}: {Why}. The run goes to its end without them; the next run asks again")]
        public static partial void TablesFailed(ILogger logger, Exception? exception, string said, int count, string tables, string why);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Compaction: no closed card table is compacted this run — {Why}. The run goes to its end without them; the next run looks again")]
        public static partial void TablesNotReady(ILogger logger, Exception? exception, string why);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Compaction: the {Game} rounds stopped after {Batches} batches — {Why}. The batches before it stay; the run goes on with the next kind and ends partly; the next run asks again")]
        public static partial void KindFailed(ILogger logger, Exception exception, string game, int batches, string why);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Compaction: run {Run} was left open by an attempt that died; marked abandoned (its batches stay)")]
        public static partial void Abandoned(ILogger logger, long run);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Compaction: the advisory lock could not be let go explicitly; the session's end lets go of it")]
        public static partial void UnlockFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Compaction: the attempt ({Verdict}) could not be written to report.compaction_attempt; its verdict, and what it threw, stand — the page Bảo trì does not see it")]
        public static partial void AttemptNotRecorded(ILogger logger, Exception exception, string verdict);
    }
}
