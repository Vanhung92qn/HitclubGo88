using System.Data;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// Re-checks the ledger invariants from the stored rows, as the runtime role, and reports every violation — logged
/// at error level with its evidence. The database constraints should make every violation impossible; this job is the
/// independent witness that they did (and the alarm when someone bypassed them, for example by hand as the owner).
/// </summary>
/// <remarks>
/// All ledger checks and counts run in ONE read-only REPEATABLE READ transaction: they see the same snapshot, so a
/// posting that commits while the job runs is either fully visible or not at all. Each check scans its tables in full;
/// that is fine at the current scale and will need checkpoints once the entry table is large.
/// </remarks>
/// <param name="liveRules">The live games' rules the live rounds are settled again by; null: the lanes' catalog.</param>
/// <param name="statementTimeout">
/// The statement_timeout of its runs' transaction (<see cref="StatementLimit"/>); null: <see cref="StatementTimeout"/>, every run's. The
/// operator's catch-up alone gives another (<see cref="CatchUpLimit"/>). Whole milliseconds, at least one second.
/// </param>
/// <param name="checks">The check sets its runs run, in this order (<see cref="IReconciliationCheckSet"/>); null: <see cref="ReconciliationCatalog.CheckSets"/>.</param>
/// <param name="notices">The notice sets its runs read, in this order; null: <see cref="ReconciliationCatalog.NoticeSets"/>.</param>
/// <exception cref="InvalidOperationException">The sets do not hold together (<see cref="ReconciliationSets"/>): a host so built does not start.</exception>
public sealed partial class LedgerReconciler(
    NpgsqlDataSource dataSource,
    OutboxMonitor outboxMonitor,
    IOptions<ReconciliationOptions> options,
    ILogger<LedgerReconciler> logger,
    TimeProvider? timeProvider = null,
    Platform.Infrastructure.Games.Live.Money.ILiveRulesCatalog? liveRules = null,
    TimeSpan? statementTimeout = null,
    IEnumerable<IReconciliationCheckSet>? checks = null,
    IEnumerable<IReconciliationNoticeSet>? notices = null)
{
    /// <summary>Violations listed per check; beyond it one more line counts the rest.</summary>
    public const int MaxListedPerCheck = 100;

    /// <summary>How far behind its schedule a game may be before it is reported as standing still, in milliseconds.</summary>
    internal const int ScheduleGraceMilliseconds = 60_000;

    /// <summary>
    /// How long a game may stay CLOSED BY ITS SWITCH before every run says so (review P5.6 round 4, M4-3): an hour. A
    /// closed game is not a game standing still — the idle check is silent for it, as it must be — and that silence is
    /// what a pause somebody forgot looked like: "clean", for days. Past this, each run writes one Warning a game: who
    /// closed it, when, why, and the command that opens it. A notice, not a violation: nothing is broken. Only for a
    /// game that HAS had a round: a new game gets its switch closed from the migration that brings it, and waits —
    /// days, perhaps — for an operator to open it the first time; that is no pause, and nobody forgot it.
    /// </summary>
    public static readonly TimeSpan ClosedSwitchNotice = TimeSpan.FromHours(1);

    // The reference kinds the ledger's transactions name, each once: the lowest, then the next above it — one probe of
    // ix_transaction_reference (reference_kind, reference_id) WHERE reference_kind IS NOT NULL a kind, some forty a run, however many
    // millions of transactions sit under them. The last step finds none: its NULL is not a kind, and is not reported even when nothing
    // is claimed (NULL <> ALL of an empty array is true). $2: the kinds claimed.
    internal const string ReferenceKindClaimSql = """
        WITH RECURSIVE kinds (kind) AS (
            SELECT min(t.reference_kind) FROM ledger.transaction AS t
            UNION ALL
            SELECT (SELECT min(t.reference_kind) FROM ledger.transaction AS t WHERE t.reference_kind > k.kind)
              FROM kinds AS k
             WHERE k.kind IS NOT NULL)
        SELECT k.kind::bigint,
               format('ledger transactions refer to reference kind %s, and no set of this host claims it: no check of this host reads their money but the ledger''s own', k.kind),
               count(*) OVER ()
          FROM kinds AS k
         WHERE k.kind IS NOT NULL
           AND k.kind <> ALL ($2)
         ORDER BY k.kind
         LIMIT $1
        """;

    // The account kinds with an account that holds money or ever moved (an entry: entry_seq > 0): the kinds (some forty), their accounts
    // read through uq_account_owner (kind, owner_id, asset) up to the first such one — the unclaimed kinds only. An account no money ever
    // reached is no one's money: the migrations open such accounts for blocks a host of a line may not run (V013's rake accounts, V385's
    // tips account, V581's fund of 2100). $2: the kinds claimed.
    private const string AccountKindClaimSql = """
        SELECT k.code::bigint,
               format('accounts of kind %s (%s) hold money or have moved it, and no set of this host claims the kind: no check of this host reads their money but the ledger''s own',
                      k.code, k.name),
               count(*) OVER ()
          FROM ledger.account_kind AS k
         WHERE k.code <> ALL ($2)
           AND EXISTS (SELECT 1 FROM ledger.account AS a WHERE a.kind = k.code AND (a.balance <> 0 OR a.entry_seq > 0))
         ORDER BY k.code
         LIMIT $1
        """;

    private const string CountSql = """
        SELECT (SELECT count(*) FROM ledger.account),
               (SELECT count(*) FROM ledger.transaction),
               (SELECT count(*) FROM ledger.entry),
               EXISTS (SELECT 1 FROM ledger.account AS a WHERE a.kind = $1 AND a.owner_id IS NULL),
               current_setting('statement_timeout'),
               current_setting('work_mem'),
               current_setting('jit'),
               current_setting('max_parallel_workers_per_gather')
        """;

    // Every check returns (subject, detail, total number of violations), at most $1 rows.
    private const string BalancesSumToZeroSql = """
        SELECT a.asset::bigint,
               format('balances of asset %s sum to %s instead of 0', a.asset, sum(a.balance)),
               count(*) OVER ()
          FROM ledger.account AS a
         GROUP BY a.asset
        HAVING sum(a.balance) <> 0
         ORDER BY a.asset
         LIMIT $1
        """;

    // An account's entries that a compaction removed are no longer there; what they came to is in
    // ledger.compaction_account (docs/THIET-KE-P7B.md §5): balance = compacted (credited − debited) + remaining entries.
    private const string BalanceEqualsEntriesSql = """
        SELECT a.id,
               format('account %s (kind %s): balance %s, but its entries sum to %s and its compacted entries to %s',
                      a.id, a.kind, a.balance, coalesce(e.total, 0), coalesce(c.total, 0)),
               count(*) OVER ()
          FROM ledger.account AS a
          LEFT JOIN (SELECT en.account_id, sum(en.amount) AS total
                       FROM ledger.entry AS en
                      GROUP BY en.account_id) AS e ON e.account_id = a.id
          LEFT JOIN (SELECT ca.account_id, sum(ca.credited - ca.debited) AS total
                       FROM ledger.compaction_account AS ca
                      GROUP BY ca.account_id) AS c ON c.account_id = a.id
         WHERE a.balance <> coalesce(e.total, 0) + coalesce(c.total, 0)
         ORDER BY a.id
         LIMIT $1
        """;

    private const string TransactionSumsToZeroSql = """
        SELECT e.transaction_id,
               format('ledger transaction %s: entries on asset %s sum to %s instead of 0', e.transaction_id, a.asset, sum(e.amount)),
               count(*) OVER ()
          FROM ledger.entry AS e
          JOIN ledger.account AS a ON a.id = e.account_id
         GROUP BY e.transaction_id, a.asset
        HAVING sum(e.amount) <> 0
         ORDER BY e.transaction_id, a.asset
         LIMIT $1
        """;

    // The entries are counted by transaction first, then joined to every transaction: a transaction with no entry meets no
    // count, and coalesce makes it 0 — as count(e.id) over its one row of NULLs did. Joined first and grouped by
    // transaction after, every entry was hashed with its transaction's row before grouping: 12.3 s a run on production
    // (2026-12-14; on a copy 10.1 s, 5.0 s this way).
    private const string TransactionEntryCountSql = """
        SELECT t.id,
               format('ledger transaction %s (key %s) has %s entries, at least 2 required', t.id, t.idempotency_key, coalesce(c.entries, 0)),
               count(*) OVER ()
          FROM ledger.transaction AS t
          LEFT JOIN (SELECT e.transaction_id, count(*) AS entries
                       FROM ledger.entry AS e
                      GROUP BY e.transaction_id) AS c ON c.transaction_id = t.id
         WHERE coalesce(c.entries, 0) < 2
         ORDER BY t.id
         LIMIT $1
        """;

    // The kind table decides, not the allow_negative copy on the account row; an unknown kind allows nothing.
    private const string NegativeBalanceSql = """
        SELECT a.id,
               format('account %s of kind %s (%s) has balance %s, but its kind does not allow a negative balance',
                      a.id, a.kind, coalesce(k.name, 'unknown kind'), a.balance),
               count(*) OVER ()
          FROM ledger.account AS a
          LEFT JOIN ledger.account_kind AS k ON k.code = a.kind
         WHERE a.balance < 0
           AND NOT coalesce(k.allow_negative, false)
         ORDER BY a.id
         LIMIT $1
        """;

    private readonly ReconciliationOptions _options = Validated(options);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    private readonly ReconciliationSets _sets = ReconciliationSets.Of(
        checks ?? ReconciliationCatalog.CheckSets(),
        notices ?? ReconciliationCatalog.NoticeSets());

    /// <summary>
    /// The checks the reconciler itself makes, around the sets': that it sees a ledger, the ledger's five — before every set —, the two
    /// of the claims — after every set — and the outbox's lag, after the run's transaction. No set holds one of them.
    /// </summary>
    internal static readonly ReconciliationCheck[] OwnChecks =
    [
        ReconciliationCheck.LedgerVisible,
        ReconciliationCheck.BalancesSumToZeroPerAsset,
        ReconciliationCheck.BalanceEqualsSumOfEntries,
        ReconciliationCheck.TransactionSumsToZeroPerAsset,
        ReconciliationCheck.TransactionHasAtLeastTwoEntries,
        ReconciliationCheck.NegativeBalanceAllowedByKind,
        ReconciliationCheck.ReferenceKindHasItsChecks,
        ReconciliationCheck.AccountKindHasItsChecks,
        ReconciliationCheck.OutboxLagWithinThreshold,
    ];

    /// <summary>
    /// What the reconciler's own checks are about, beside every set's claims: the sign-up grant (<see cref="LedgerReferenceKind.Player"/>),
    /// the players' main accounts every game's money passes through, the bots', and the system's own accounts (V002) — the platform's.
    /// </summary>
    internal static readonly ReconciliationClaims OwnClaims = new(
        [LedgerReferenceKind.Player],
        [
            AccountKind.PlayerMain, AccountKind.BotMain, AccountKind.BotTreasury, AccountKind.HouseRake, AccountKind.HouseCapital,
            AccountKind.JackpotPromo, AccountKind.PromoBudget, AccountKind.CoinIssuance,
        ]);

    /// <summary>
    /// Every check a run of this reconciler makes, each once: the reconciler's own (<see cref="OwnChecks"/>, before and after the sets'),
    /// then the sets', in the order they first run.
    /// </summary>
    public IReadOnlyList<ReconciliationCheck> Checks => _sets.Checks;

    /// <summary>The statement_timeout its runs set on their transaction: <see cref="StatementTimeout"/>, or the catch-up's <see cref="CatchUpLimit"/>.</summary>
    public TimeSpan StatementLimit { get; } = WholeSecondOrMore(statementTimeout ?? StatementTimeout);

    private string TransactionSettingsSql => TransactionSettingsSqlFor(StatementLimit);

    /// <summary>
    /// Runs every check once, logs the outcome (violations at error level) and how long each check took, and returns the report.
    /// </summary>
    /// <exception cref="NpgsqlException">The checks could not run; that is never a clean result.</exception>
    public async Task<ReconciliationReport> RunAsync(CancellationToken cancellationToken)
    {
        var clock = new CheckClock(_time);
        try
        {
            return await CheckAsync(clock, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Whoever runs it reports a run that could not run, as before; these lines only say where it stopped.
            LogStopped(clock);
            throw;
        }
    }

    private async Task<ReconciliationReport> CheckAsync(CheckClock clock, CancellationToken cancellationToken)
    {
        var violations = new List<ReconciliationViolation>();
        var notices = new List<ReconciliationNotice>();
        long accounts, transactions, entries;

        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection
                         .BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                         .ConfigureAwait(false))
        {
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
            {
                await readOnly.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            // On the server too, its statements may run StatementTimeout, sort and hash in WorkMem, are not JIT-compiled and run in one
            // process: in this transaction alone (the role's thirty seconds and the server's own settings hold elsewhere).
            await using (var settings = new NpgsqlCommand(TransactionSettingsSql, connection, transaction))
            {
                await settings.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            bool ledgerVisible;
            ServerSettings server;
            (accounts, transactions, entries, ledgerVisible, server) =
                await CountAsync(connection, transaction, clock, cancellationToken).ConfigureAwait(false);
            clock.Allowed(connection.CommandTimeout, server);
            if (!ledgerVisible)
            {
                violations.Add(new ReconciliationViolation(
                    ReconciliationCheck.LedgerVisible,
                    null,
                    $"the coin_issuance system account is not among the {accounts} accounts examined: this is not a migrated "
                    + "ledger, and checks that saw nothing prove nothing"));
            }

            await CollectAsync(connection, transaction, ReconciliationCheck.BalancesSumToZeroPerAsset, BalancesSumToZeroSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.BalanceEqualsSumOfEntries, BalanceEqualsEntriesSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TransactionSumsToZeroPerAsset, TransactionSumsToZeroSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.TransactionHasAtLeastTwoEntries, TransactionEntryCountSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.NegativeBalanceAllowedByKind, NegativeBalanceSql, violations, clock, cancellationToken)
                .ConfigureAwait(false);

            // Then every set the host registered, in its order (ReconciliationCatalog for now), each set's checks in theirs; then the
            // notices the same way. Every step reads the same snapshot.
            var run = new ReconciliationRun(connection, transaction, liveRules ?? DefaultLiveRules, violations, notices);
            foreach (var set in _sets.CheckSets)
            {
                foreach (var step in set.Checks)
                {
                    await RunStepAsync(run, step, clock, cancellationToken).ConfigureAwait(false);
                }
            }

            // Then what the sets claim against what the ledger holds: a kind nobody claims is money no check of the host reads.
            await CollectAsync(connection, transaction, ReconciliationCheck.ReferenceKindHasItsChecks, ReferenceKindClaimSql, violations, clock, cancellationToken, _sets.ClaimedReferenceKinds)
                .ConfigureAwait(false);
            await CollectAsync(connection, transaction, ReconciliationCheck.AccountKindHasItsChecks, AccountKindClaimSql, violations, clock, cancellationToken, _sets.ClaimedAccountKinds)
                .ConfigureAwait(false);

            foreach (var set in _sets.NoticeSets)
            {
                foreach (var step in set.Notices)
                {
                    await RunNoticeAsync(run, step, clock, cancellationToken).ConfigureAwait(false);
                }
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        var outboxStarted = clock.Start(nameof(ReconciliationCheck.OutboxLagWithinThreshold));
        var outbox = await outboxMonitor.ReadBacklogAsync(cancellationToken).ConfigureAwait(false);
        clock.Stop(outboxStarted, 1);
        if (outbox.OldestPendingAge > _options.OutboxLagThreshold)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.OutboxLagWithinThreshold,
                null,
                $"the oldest pending outbox message is {outbox.OldestPendingAge} old (threshold {_options.OutboxLagThreshold}); "
                + $"{outbox.PendingCount} pending, {outbox.FailingCount} of them failing"));
        }

        var report = new ReconciliationReport(accounts, transactions, entries, outbox, violations) { Notices = notices };
        LogTimings(clock);
        LogReport(report);
        return report;
    }

    private void LogReport(ReconciliationReport report)
    {
        foreach (var notice in report.Notices)
        {
            Log.Notice(logger, notice.Subject, notice.Detail);
        }

        if (report.IsClean)
        {
            Log.Clean(
                logger,
                report.AccountsExamined,
                report.TransactionsExamined,
                report.EntriesExamined,
                report.Outbox.PendingCount,
                report.Outbox.OldestPendingAge);
            return;
        }

        foreach (var violation in report.Violations)
        {
            Log.Violation(logger, violation.Check, violation.Subject, violation.Detail);
        }

        Log.NotClean(
            logger,
            report.Violations.Count,
            report.AccountsExamined,
            report.TransactionsExamined,
            report.EntriesExamined,
            report.Outbox.PendingCount,
            report.Outbox.OldestPendingAge);
    }

    private static async Task<(long Accounts, long Transactions, long Entries, bool LedgerVisible, ServerSettings Server)> CountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CheckClock clock,
        CancellationToken cancellationToken)
    {
        var started = clock.Start(CountsLabel);
        await using var command = new NpgsqlCommand(CountSql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Smallint,
            Value = (short)AccountKind.CoinIssuance,
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The reconciliation count query returned no row.");
        }

        var counted = (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetBoolean(3),
                       new ServerSettings(reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7)));
        clock.Stop(started, 1);
        return counted;
    }

    private static async Task CollectAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ReconciliationCheck check,
        string sql,
        ICollection<ReconciliationViolation> violations,
        CheckClock clock,
        CancellationToken cancellationToken,
        short[]? claimed = null)
    {
        var started = clock.Start(check.ToString());
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MaxListedPerCheck });
        if (claimed is not null)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = claimed });
        }

        long total = 0;
        var listed = 0;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                violations.Add(new ReconciliationViolation(check, await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(0), reader.GetString(1)));
                total = reader.GetInt64(2);
                listed++;
            }
        }

        if (total > listed)
        {
            violations.Add(new ReconciliationViolation(check, null, $"{total - listed} more violations of {check} are not listed"));
        }

        clock.Stop(started, listed);
    }

    private static async Task CollectNoticesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string label,
        string sql,
        ICollection<ReconciliationNotice> notices,
        CheckClock clock,
        CancellationToken cancellationToken)
    {
        var started = clock.Start(label);
        var read = 0;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MaxListedPerCheck });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                notices.Add(new ReconciliationNotice(reader.GetInt64(0), reader.GetString(1)));
                read++;
            }
        }

        clock.Stop(started, read);
    }

    // A set's step: a statement, or code that collects for itself (timed as one check, its rows what it read again).
    private static Task RunStepAsync(ReconciliationRun run, ReconciliationStep step, CheckClock clock, CancellationToken cancellationToken) => step switch
    {
        SqlCheck sql => CollectAsync(run.Connection, run.Transaction, sql.Check, sql.Sql, run.Violations, clock, cancellationToken),
        CollectedCheck collected => clock.TimeAsync(collected.Check, () => collected.CollectAsync(run, cancellationToken)),
        _ => throw new UnreachableException($"a step of {step.Check} is neither a statement nor code"),
    };

    private static async Task RunNoticeAsync(ReconciliationRun run, ReconciliationNoticeStep step, CheckClock clock, CancellationToken cancellationToken)
    {
        switch (step)
        {
            case SqlNotice sql:
                await CollectNoticesAsync(run.Connection, run.Transaction, sql.Label, sql.Sql, run.Notices, clock, cancellationToken).ConfigureAwait(false);
                break;
            case CollectedNotice collected:
                var started = clock.Start(collected.Label);
                clock.Stop(started, await collected.CollectAsync(run, cancellationToken).ConfigureAwait(false));
                break;
            default:
                throw new UnreachableException($"notice {step.Label} is neither a statement nor code");
        }
    }

    private static ReconciliationOptions Validated(IOptions<ReconciliationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Reconciliation clean: examined {Accounts} accounts, {Transactions} transactions, {Entries} entries; outbox {OutboxPending} pending, oldest {OutboxLag}")]
        public static partial void Clean(ILogger logger, long accounts, long transactions, long entries, long outboxPending, TimeSpan outboxLag);

        [LoggerMessage(Level = LogLevel.Error, Message = "Reconciliation violation of {Check} (subject {Subject}): {Detail}")]
        public static partial void Violation(ILogger logger, ReconciliationCheck check, long? subject, string detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciliation notice (subject {Subject}): {Detail}")]
        public static partial void Notice(ILogger logger, long? subject, string detail);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Reconciliation NOT clean: {Count} violations after examining {Accounts} accounts, {Transactions} transactions, {Entries} entries; outbox {OutboxPending} pending, oldest {OutboxLag}")]
        public static partial void NotClean(ILogger logger, int count, long accounts, long transactions, long entries, long outboxPending, TimeSpan outboxLag);
    }
}
