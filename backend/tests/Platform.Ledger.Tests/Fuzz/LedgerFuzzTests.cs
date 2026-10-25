using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Fuzz;

/// <summary>
/// Random concurrent money movements with crashes, against real PostgreSQL through the runtime role. The in-memory
/// model is built ONLY from Applied results; at the end the database must agree with it and with every
/// reconciliation invariant. Replay a failure with the printed seed (interleavings still vary between runs).
/// </summary>
[Collection(typeof(LoadTestGroup))]
public sealed class LedgerFuzzTests(PostgresFixture fixture)
{
    /// <summary>
    /// Minimum events per second of fuzzing. A fuzz that "passes" because it barely did anything proves nothing; a
    /// broken generator or injector shows up as roughly zero. Floors sit near 5% of a quiet run on the VPS CI database
    /// with 32 workers (schema v2, 2026-10-05: 506 applied, 118 overdrafts, 147 replays, 84 conflicts, 21 crashes per
    /// second): the machine is shared, and a run slowed tenfold by other test stacks must still pass. At the default
    /// 30 s that still demands about a thousand applied postings and hundreds of every other outcome.
    /// </summary>
    private static readonly (string Counter, double PerSecond)[] Floors =
    [
        (FuzzCounter.Applied, 30),
        (FuzzCounter.Overdrafts, 6),
        (FuzzCounter.Replays, 10),
        (FuzzCounter.Conflicts, 5),
        (FuzzCounter.Crashes, 1.5),
        (FuzzCounter.CrashRetriesApplied, 1),
        ("applied settlement", 10),
        ("overdraft settlement", 0.6),
        ("overdraft split", 0.6),
        ("conflict: same postings, other reference", 0.6),
        ("conflict: other amounts", 0.6),
        ("conflict: fixed key sent as computed", 0.6),
        ("conflict: other computed intent", 0.6),
        ("conflict: computed key sent as fixed", 0.6),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_random_postings_with_crashes_keep_every_ledger_invariant()
    {
        var settings = FuzzSettings.FromEnvironment();
        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine($"ledger fuzz: {settings}");

        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeRolePool.Create(db, RuntimeRolePool.SizeFor(settings.Workers));
        await using var host = await LoadTestLedger.StartAsync(pool, LogLevel.Warning, Ct);
        var ledger = host.Ledger;
        var crashes = new CrashInjector(db.Admin);
        ledger.FaultInjector = crashes.OnFaultPointAsync;

        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var rake = await ledger.EnsureAccountAsync(AccountKind.HouseRake, null, Ct);
        var players = new List<AccountId>(settings.Accounts);
        for (var owner = 1; owner <= settings.Accounts; owner++)
        {
            players.Add(await ledger.EnsureAccountAsync(AccountKind.PlayerMain, owner, Ct));
        }

        var model = new LedgerModel();
        await FundAsync(ledger, settings, model, issuance, players);
        var deadlocksBefore = await DeadlockCounter.ReadSettledAsync(db, pool, Ct);

        var run = new FuzzRun(settings, ledger, crashes, model, issuance, rake, players);
        var clock = Stopwatch.StartNew();
        await run.RunAsync(Ct);
        var fuzzSeconds = clock.Elapsed.TotalSeconds;
        ledger.FaultInjector = null;

        // The ledger retries a deadlock by itself; only the database counter shows that one happened.
        var deadlocks = await DeadlockCounter.ReadSettledAsync(db, pool, Ct) - deadlocksBefore;
        if (deadlocks != 0)
        {
            run.Violate($"{deadlocks} deadlock(s) during the fuzz (pg_stat_database.deadlocks)");
        }

        // A retried deadlock logs an error, a NOTIFY that failed a warning: neither belongs in a healthy run.
        if (host.LedgerLog.Count + host.WakeUpLog.Count > 0)
        {
            run.Violate(
                $"the ledger and its wake-up loop logged {host.LedgerLog.Count + host.WakeUpLog.Count} warning(s) or error(s): "
                + string.Join(" | ", host.LedgerLog.FirstMessages.Concat(host.WakeUpLog.FirstMessages)));
        }

        var reconciliation = await LedgerInvariants.CheckAsync(db, Ct);
        foreach (var violation in reconciliation.Violations)
        {
            run.Violate($"reconciliation: {violation}");
        }

        await CompareBalancesWithModelAsync(db, model, run);
        var compared = await CompareTransactionsWithModelAsync(db, model, run);
        CheckFloors(run, settings);

        var report = Report(settings, run, reconciliation, compared, deadlocks, fuzzSeconds);
        output?.WriteLine(report);
        Assert.True(run.ViolationCount == 0, report);
    }

    /// <summary>Opening balances through coin issuance, the only source of coins.</summary>
    private static async Task FundAsync(
        PostgresLedger ledger,
        FuzzSettings settings,
        LedgerModel model,
        AccountId issuance,
        List<AccountId> players)
    {
        var random = new Random(FuzzRun.DeriveSeed(settings.Seed, -1));
        for (var i = 0; i < players.Count; i++)
        {
            var amount = random.NextInt64(10_000, 1_000_001);
            var command = LedgerCommand.Create(
                IdempotencyKey.From($"fz:{settings.Seed}:fund:{i}"),
                TransactionKind.CoinIssue,
                [new Posting(issuance, -amount), new Posting(players[i], amount)]);
            var result = await ledger.PostAsync(command, Ct);
            Assert.Equal(PostingStatus.Applied, result.Status);
            Assert.True(model.TryRecordApplied(new FixedOperation(command, "fund"), result));
        }
    }

    /// <summary>Every account in the database holds exactly what the applied results say — no more, no less.</summary>
    private static async Task CompareBalancesWithModelAsync(TestDatabase db, LedgerModel model, FuzzRun run)
    {
        var expected = model.SnapshotBalances();
        var seen = 0;
        await using var command = db.Admin.CreateCommand("SELECT id, balance FROM ledger.account ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            var account = new AccountId(reader.GetInt64(0));
            var actual = reader.GetInt64(1);
            seen++;
            if (actual != expected.GetValueOrDefault(account))
            {
                run.Violate($"account {account}: database balance {actual}, model {expected.GetValueOrDefault(account)}");
            }

            expected.Remove(account);
        }

        foreach (var (account, balance) in expected)
        {
            run.Violate($"account {account} is in the model ({balance}) but not in the database");
        }

        if (seen < model.SnapshotBalances().Count)
        {
            run.Violate($"compared only {seen} accounts");
        }
    }

    /// <summary>
    /// One ledger transaction per applied key and nothing else: same keys, same transaction ids, same entries
    /// (including balance_after) as the Applied results reported.
    /// </summary>
    private static async Task<int> CompareTransactionsWithModelAsync(TestDatabase db, LedgerModel model, FuzzRun run)
    {
        var applied = model.SnapshotApplied();
        var inDatabase = new Dictionary<string, (long Id, List<AppliedEntry> Entries)>(StringComparer.Ordinal);
        await using (var command = db.Admin.CreateCommand(
            """
            SELECT t.idempotency_key, t.id, e.account_id, e.amount, e.balance_after
              FROM ledger.transaction AS t
              LEFT JOIN ledger.entry AS e ON e.transaction_id = t.id
             ORDER BY t.id, e.account_id
            """))
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                var key = reader.GetString(0);
                if (!inDatabase.TryGetValue(key, out var transaction))
                {
                    transaction = (reader.GetInt64(1), []);
                    inDatabase.Add(key, transaction);
                }

                if (!reader.IsDBNull(2))
                {
                    transaction.Entries.Add(new AppliedEntry(new AccountId(reader.GetInt64(2)), reader.GetInt64(3), reader.GetInt64(4)));
                }
            }
        }

        if (inDatabase.Count != applied.Count)
        {
            run.Violate($"{inDatabase.Count} ledger transactions in the database, {applied.Count} distinct applied keys in the model");
        }

        var compared = 0;
        foreach (var (key, transaction) in inDatabase)
        {
            if (!applied.TryGetValue(key, out var posting))
            {
                run.Violate($"transaction {transaction.Id} with key {key} exists, but no call ever reported it Applied");
                continue;
            }

            compared++;
            if (posting.Result.TransactionId != transaction.Id || !posting.Result.Entries.SequenceEqual(transaction.Entries))
            {
                run.Violate($"key {key}: Applied reported transaction {posting.Result.TransactionId}, the database holds {transaction.Id} with other entries");
            }
        }

        foreach (var key in applied.Keys.Where(k => !inDatabase.ContainsKey(k)))
        {
            run.Violate($"key {key} was reported Applied but has no ledger transaction");
        }

        return compared;
    }

    private static void CheckFloors(FuzzRun run, FuzzSettings settings)
    {
        foreach (var (counter, perSecond) in Floors)
        {
            var minimum = (long)Math.Ceiling(perSecond * settings.Duration.TotalSeconds);
            if (run.CountOf(counter) < minimum)
            {
                run.Violate($"the fuzz did too little: '{counter}' = {run.CountOf(counter)}, expected at least {minimum}");
            }
        }

        foreach (var mode in Enum.GetValues<CrashMode>())
        {
            foreach (var point in Enum.GetValues<Platform.Infrastructure.Ledger.LedgerFaultPoint>())
            {
                var counter = $"crash {new CrashPlan(point, mode)}";
                if (run.CountOf(counter) == 0)
                {
                    run.Violate($"no crash was ever injected as {mode} at {point}");
                }
            }
        }
    }

    private static string Report(
        FuzzSettings settings,
        FuzzRun run,
        InvariantReport reconciliation,
        int comparedTransactions,
        long deadlocks,
        double fuzzSeconds)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"ledger fuzz: {settings}; fuzzed for {fuzzSeconds:0.0} s");
        foreach (var (counter, value) in run.Counts)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {counter}: {value}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"  reconciliation: {reconciliation}; transactions compared with the model: {comparedTransactions}");
        text.AppendLine(CultureInfo.InvariantCulture, $"  deadlocks (pg_stat_database): {deadlocks}");
        text.AppendLine(CultureInfo.InvariantCulture, $"  violations: {run.ViolationCount}");
        foreach (var violation in run.Violations)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"    - {violation}");
        }

        return text.ToString();
    }
}
