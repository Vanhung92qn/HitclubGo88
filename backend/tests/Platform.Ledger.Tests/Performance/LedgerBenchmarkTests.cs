using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Fuzz;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Performance;

/// <summary>
/// Throughput and latency baseline of the ledger (plan P1, "số đo nền"). NOT a CI check: it takes minutes, and its
/// numbers only mean something on production-like storage — the CI database lives on tmpfs, where fsync is free.
/// <c>deploy/compose.bench.yml</c> runs it against disk-backed PostgreSQL 18 on the VPS.
/// </summary>
/// <remarks>
/// Knobs: <c>LEDGER_BENCH=1</c> enables it, <c>LEDGER_BENCH_SECONDS</c> (default 10) per measured scenario,
/// <c>LEDGER_BENCH_SCENARIOS</c> and <c>LEDGER_BENCH_WORKERS</c> select what runs, <c>LEDGER_BENCH_NOTIFY</c> whether the
/// outbox wake-up loop sends its NOTIFYs ("on", as in a host — the default — "off", or both: risk P4-R2 measures the
/// postings' latency with and without them). On the shared VPS use
/// <c>deploy/scripts/bench-ledger.sh</c>: it measures each scenario alone, in a window where no other test stack runs.
/// Each scenario gets a fresh database with 10,000 funded player accounts (so random postings rarely contend), a
/// CHECKPOINT, a 2 s warm-up, then the measured window. The runtime-role pool holds two connections per worker, so the
/// pool is never what is measured. Every posting is counted in the database afterwards: throughput is committed rows.
/// </remarks>
[Collection(typeof(LoadTestGroup))]
public sealed class LedgerBenchmarkTests(PostgresFixture fixture)
{
    private const int Accounts = 10_000;
    private const int FundingChunk = 500;
    private const long OpeningBalance = 1_000_000_000;
    private const long Stake = 100;
    private const int RakeBasisPoints = 500;

    private static readonly int[] WorkerCounts = [1, 8, 32, 64];
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private enum Scenario
    {
        /// <summary>2 entries: a transfer between two random accounts (fixed postings).</summary>
        Transfer,

        /// <summary>10 entries computed under lock: 5 payers pay 5 payees, all random accounts.</summary>
        Settlement,

        /// <summary>
        /// 10 entries computed under lock: 5 payers, 4 payees and the house_rake singleton that EVERY settlement
        /// credits — the shape of a real round settlement, with one row shared by all of them.
        /// </summary>
        SettlementWithRake,
    }

    [Fact]
    public async Task Transfer_and_settlement_throughput_and_latency()
    {
        if (Environment.GetEnvironmentVariable("LEDGER_BENCH") != "1")
        {
            Assert.Skip(
                "Performance baseline, not a CI check: runs only with LEDGER_BENCH=1 "
                + "(deploy/compose.bench.yml runs it on disk-backed PostgreSQL; the CI database is on tmpfs).");
        }

        var duration = TimeSpan.FromSeconds(EnvironmentSetting.ReadInt("LEDGER_BENCH_SECONDS", 10, minimum: 1));
        var output = TestContext.Current.TestOutputHelper;
        await using (var db = await fixture.CreateDatabaseAsync())
        {
            output?.WriteLine(await DescribeServerAsync(db, duration));
        }

        output?.WriteLine(BenchmarkResult.Header);
        var results = new List<BenchmarkResult>();
        foreach (var scenario in ScenariosToRun())
        {
            foreach (var workers in WorkerCountsToRun())
            {
                foreach (var notify in NotifyModesToRun())
                {
                    var result = await MeasureAsync(scenario, workers, notify, duration);
                    output?.WriteLine(result.ToRow());
                    results.Add(result);
                }
            }
        }

        output?.WriteLine("\n" + BenchmarkResult.Header + "\n" + string.Join("\n", results.Select(r => r.ToRow())));
        Assert.All(results, r => Assert.True(r.Committed > 0 && r.Failures == 0, r.ToRow()));
        // Off means none: a comparison against a run that still notified would prove nothing.
        Assert.All(results, r => Assert.True(r.Notify == "on" ? r.Notifications > 0 : r.Notifications == 0, r.ToRow()));
    }

    /// <summary><c>LEDGER_BENCH_SCENARIOS</c>: comma-separated scenario names (default: all).</summary>
    private static Scenario[] ScenariosToRun() =>
        Environment.GetEnvironmentVariable("LEDGER_BENCH_SCENARIOS") is { Length: > 0 } names
            ? names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Enum.Parse<Scenario>)
                .ToArray()
            : Enum.GetValues<Scenario>();

    /// <summary><c>LEDGER_BENCH_WORKERS</c>: comma-separated worker counts (default: 1, 8, 32, 64).</summary>
    private static int[] WorkerCountsToRun() =>
        Environment.GetEnvironmentVariable("LEDGER_BENCH_WORKERS") is { Length: > 0 } counts
            ? counts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(count => int.Parse(count, NumberStyles.None, CultureInfo.InvariantCulture) is > 0 and var workers
                    ? workers
                    : throw new InvalidOperationException($"LEDGER_BENCH_WORKERS: '{count}' is not a positive integer."))
                .ToArray()
            : WorkerCounts;

    /// <summary><c>LEDGER_BENCH_NOTIFY</c>: "on", "off" or both, comma-separated (default: on).</summary>
    private static bool[] NotifyModesToRun() =>
        (Environment.GetEnvironmentVariable("LEDGER_BENCH_NOTIFY") is { Length: > 0 } modes ? modes : "on")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(mode => mode switch
            {
                "on" => true,
                "off" => false,
                _ => throw new InvalidOperationException($"LEDGER_BENCH_NOTIFY: '{mode}' is not on or off."),
            })
            .ToArray();

    private async Task<BenchmarkResult> MeasureAsync(Scenario scenario, int workers, bool notify, TimeSpan duration)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeRolePool.Create(db, RuntimeRolePool.SizeFor(workers));
        // Listening the whole time, as the relay of a host does: its notifications are read either way.
        await using var listener = await NotificationCounter.ListenAsync(db, OutboxRelay.Channel, Ct);
        await using var host = await LoadTestLedger.StartAsync(pool, LogLevel.Warning, Ct, notify);
        var ledger = host.Ledger;
        var accounts = await CreateFundedAccountsAsync(ledger);
        var rake = await ledger.EnsureAccountAsync(AccountKind.HouseRake, null, Ct);

        await ExecuteAsync(db.Admin, "CHECKPOINT");
        var warmUp = await RunPhaseAsync(ledger, scenario, accounts, rake, workers, "warm", WarmUp);

        using var stopSampling = new CancellationTokenSource();
        var sampler = WaitEventSampler.SampleUntilAsync(db, stopSampling.Token);
        var notifiedBefore = listener.Count;
        var measured = await RunPhaseAsync(ledger, scenario, accounts, rake, workers, "run", duration);
        var notifications = listener.Count - notifiedBefore;
        await stopSampling.CancelAsync();
        var waits = await sampler;

        // The number reported is what the database holds, not what the client believes it sent.
        var committed = await ScalarAsync(db.Admin, "SELECT count(*) FROM ledger.transaction");
        var expected = (Accounts / FundingChunk) + warmUp.Succeeded + measured.Succeeded;
        Assert.True(committed == expected, $"{scenario}/{workers}: {committed} ledger transactions in the database, {expected} applied by the client");

        return BenchmarkResult.From(
            scenario.ToString(),
            notify ? "on" : "off",
            notifications,
            workers,
            measured.LatencyTicks,
            measured.Failed,
            host.LedgerLog.Count + host.WakeUpLog.Count,
            measured.Wall,
            WaitEventSampler.Top(waits, 4));
    }

    private static async Task<AccountId[]> CreateFundedAccountsAsync(PostgresLedger ledger)
    {
        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var accounts = new AccountId[Accounts];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, Accounts),
            new ParallelOptions { MaxDegreeOfParallelism = 32, CancellationToken = Ct },
            async (i, token) => accounts[i] = await ledger.EnsureAccountAsync(AccountKind.PlayerMain, i + 1, token));

        for (var chunk = 0; chunk < Accounts / FundingChunk; chunk++)
        {
            var credited = accounts.Skip(chunk * FundingChunk).Take(FundingChunk).ToArray();
            var postings = credited.Select(account => new Posting(account, OpeningBalance))
                .Append(new Posting(issuance, -OpeningBalance * credited.Length));
            await ledger.PostAsync(
                LedgerCommand.Create(IdempotencyKey.From($"bench:fund:{chunk}"), TransactionKind.CoinIssue, postings),
                Ct);
        }

        return accounts;
    }

    private static async Task<PhaseResult> RunPhaseAsync(
        PostgresLedger ledger,
        Scenario scenario,
        AccountId[] accounts,
        AccountId rake,
        int workers,
        string phase,
        TimeSpan length)
    {
        var started = Stopwatch.GetTimestamp();
        var stopAt = started + (long)(length.TotalSeconds * Stopwatch.Frequency);
        var perWorker = await Task.WhenAll(Enumerable.Range(0, workers).Select(worker => Task.Run(
            async () =>
            {
                var random = new Random(FuzzRun.DeriveSeed(workers, worker));
                var latencies = new List<long>(capacity: 16_384);
                var failed = 0L;
                for (var sequence = 0; Stopwatch.GetTimestamp() < stopAt; sequence++)
                {
                    var key = IdempotencyKey.From($"bench:{phase}:{worker}:{sequence}");
                    long begin;
                    PostingResult result;
                    if (scenario == Scenario.Transfer)
                    {
                        var command = Transfer(key, accounts, random);
                        begin = Stopwatch.GetTimestamp();
                        result = await ledger.PostAsync(command, Ct);
                    }
                    else
                    {
                        var (plan, toLock) = SettlementOf(accounts, scenario == Scenario.SettlementWithRake ? rake : null, random);
                        var intent = plan.Describe();
                        begin = Stopwatch.GetTimestamp();
                        result = await ledger.PostComputedAsync(key, TransactionKind.Settle, null, intent, toLock, plan.Compute, Ct);
                    }

                    latencies.Add(Stopwatch.GetTimestamp() - begin);
                    if (result.Status != PostingStatus.Applied)
                    {
                        failed++;
                    }
                }

                return (Latencies: latencies, Failed: failed);
            },
            Ct)));
        var wall = Stopwatch.GetElapsedTime(started);

        var latencyTicks = perWorker.SelectMany(w => w.Latencies).ToArray();
        var failures = perWorker.Sum(w => w.Failed);
        return new PhaseResult(latencyTicks, latencyTicks.Length - failures, failures, wall);
    }

    private static LedgerCommand Transfer(IdempotencyKey key, AccountId[] accounts, Random random)
    {
        var from = accounts[random.Next(accounts.Length)];
        AccountId to;
        do
        {
            to = accounts[random.Next(accounts.Length)];
        }
        while (to == from);

        var amount = random.NextInt64(1, 101);
        return LedgerCommand.Create(key, TransactionKind.Transfer, [new Posting(from, -amount), new Posting(to, amount)]);
    }

    /// <summary>Ten entries: 5 payers and 5 payees, or 5 payers, 4 payees and the rake. Accounts in random order.</summary>
    private static (Settlement Plan, AccountId[] ToLock) SettlementOf(AccountId[] accounts, AccountId? rake, Random random)
    {
        var players = rake is null ? 10 : 9;
        var picked = new HashSet<AccountId>();
        while (picked.Count < players)
        {
            picked.Add(accounts[random.Next(accounts.Length)]);
        }

        var participants = picked.ToArray();
        random.Shuffle(participants);
        var plan = new Settlement(
            participants[..5],
            participants[5..],
            rake,
            rake is null ? 0 : RakeBasisPoints,
            Stake,
            OverdrawFirstPayer: false);
        var toLock = rake is { } r ? [.. participants, r] : participants;
        random.Shuffle(toLock);
        return (plan, toLock);
    }

    private static async Task<string> DescribeServerAsync(TestDatabase db, TimeSpan duration)
    {
        string[] settings =
        [
            "server_version", "synchronous_commit", "fsync", "full_page_writes", "wal_sync_method", "wal_level",
            "shared_buffers", "max_connections", "data_checksums", "commit_delay", "max_wal_size", "checkpoint_timeout",
            "wal_compression", "work_mem",
        ];
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"ledger benchmark: {duration.TotalSeconds:0} s per scenario after a {WarmUp.TotalSeconds:0} s warm-up, {Accounts} funded accounts, client {Environment.ProcessorCount} CPUs, {Environment.OSVersion}");
        foreach (var setting in settings)
        {
            await using var command = db.Admin.CreateCommand($"SELECT current_setting('{setting}')");
            text.AppendLine(CultureInfo.InvariantCulture, $"  {setting} = {await command.ExecuteScalarAsync(Ct)}");
        }

        return text.ToString();
    }

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> ScalarAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private sealed record PhaseResult(long[] LatencyTicks, long Succeeded, long Failed, TimeSpan Wall);
}
