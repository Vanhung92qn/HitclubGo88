using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Fuzz;

/// <summary>
/// CLAUDE.md rule 11: rows are locked in ascending account id, so concurrent postings can wait on each other but never
/// in a cycle. Many workers hammer a few shared accounts with fixed and computed postings, every caller passing its
/// accounts in random order, and the database's own deadlock counter must not move.
/// </summary>
/// <remarks>
/// Exceptions cannot prove this: <c>PostgresLedger</c> retries a deadlock by itself, so a deadlocking ledger still
/// returns success to most callers. Only <c>pg_stat_database.deadlocks</c> sees every one — and the test first proves
/// that this counter sees a deliberate deadlock, otherwise "no increase" would prove nothing.
/// Knobs: <c>LEDGER_DEADLOCK_SECONDS</c> (default 10), <c>LEDGER_DEADLOCK_WORKERS</c> (default 32).
/// </remarks>
[Collection(typeof(LoadTestGroup))]
public sealed class DeadlockFreedomTests(PostgresFixture fixture)
{
    private const int SharedAccounts = 10;
    private const long OpeningBalance = 1_000_000_000_000;

    /// <summary>
    /// Minimum postings per second of each shape: a hammer that barely hit anything proves nothing. A quiet run does
    /// about 190 of each per second; the floor survives a run slowed tenfold by other test stacks on the shared VPS.
    /// </summary>
    private const double FloorPerSecond = 5;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Overlapping_postings_with_accounts_in_random_order_never_deadlock()
    {
        var duration = TimeSpan.FromSeconds(EnvironmentSetting.ReadInt("LEDGER_DEADLOCK_SECONDS", 10, minimum: 1));
        var workers = EnvironmentSetting.ReadInt("LEDGER_DEADLOCK_WORKERS", 32, minimum: 2);
        var seed = RandomNumberGenerator.GetInt32(int.MaxValue);
        var output = TestContext.Current.TestOutputHelper;

        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeRolePool.Create(db, RuntimeRolePool.SizeFor(workers));
        await using var host = await LoadTestLedger.StartAsync(pool, LogLevel.Error, Ct);
        var ledger = host.Ledger;
        var retries = host.LedgerLog;
        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var accounts = new AccountId[SharedAccounts];
        for (var i = 0; i < accounts.Length; i++)
        {
            accounts[i] = await ledger.EnsureAccountAsync(AccountKind.PlayerMain, i + 1, Ct);
            await ledger.PostAsync(
                LedgerCommand.Create(
                    IdempotencyKey.From($"deadlock:fund:{i}"),
                    TransactionKind.CoinIssue,
                    [new Posting(issuance, -OpeningBalance), new Posting(accounts[i], OpeningBalance)]),
                Ct);
        }

        // Positive control: the counter must see a deadlock caused on purpose.
        var beforeControl = await DeadlockCounter.ReadSettledAsync(db, pool, Ct);
        await DeadlockCounter.ProvokeOneAsync(db, Ct);
        var baseline = await DeadlockCounter.ReadSettledAsync(db, pool, Ct);
        Assert.True(
            baseline == beforeControl + 1,
            $"pg_stat_database.deadlocks went {beforeControl} -> {baseline} for one deliberate deadlock: the counter cannot be trusted");

        var fixedApplied = 0L;
        var computedApplied = 0L;
        var failures = new ConcurrentQueue<string>();
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, workers).Select(worker => Task.Run(
            async () =>
            {
                var random = new Random(FuzzRun.DeriveSeed(seed, worker));
                var sequence = 0;
                while (clock.Elapsed < duration)
                {
                    var key = IdempotencyKey.From($"deadlock:{worker}:{sequence++}");
                    var fixedShape = random.Next(2) == 0;
                    try
                    {
                        var result = fixedShape
                            ? await ledger.PostAsync(FixedPosting(key, accounts, random), Ct)
                            : await ComputedPostingAsync(ledger, key, accounts, random);
                        if (result.Status != PostingStatus.Applied)
                        {
                            failures.Enqueue($"{key}: {result.Status}");
                        }
                        else if (fixedShape)
                        {
                            Interlocked.Increment(ref fixedApplied);
                        }
                        else
                        {
                            Interlocked.Increment(ref computedApplied);
                        }
                    }
                    catch (Exception ex) when (!Ct.IsCancellationRequested)
                    {
                        failures.Enqueue($"{key}: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            },
            Ct)));
        var hammered = clock.Elapsed;

        var after = await DeadlockCounter.ReadSettledAsync(db, pool, Ct);
        var reconciliation = await LedgerInvariants.CheckAsync(db, Ct);

        var report =
            $"deadlock hammer: seed={seed}, {workers} workers on {SharedAccounts} shared accounts for {hammered.TotalSeconds:0.0} s; "
            + $"applied {fixedApplied} fixed + {computedApplied} computed postings; "
            + $"pg_stat_database.deadlocks {beforeControl} -> {baseline} (one deliberate) -> {after}; "
            + $"ledger retries (errors logged) {retries.Count}; failures {failures.Count}; {reconciliation}\n"
            + string.Join("\n", retries.FirstMessages.Concat(failures.Take(10)).Concat(reconciliation.Violations));
        output?.WriteLine(report);

        var floor = (long)(FloorPerSecond * duration.TotalSeconds);
        Assert.True(after == baseline, report);
        Assert.True(retries.Count == 0, report);
        Assert.True(failures.IsEmpty, report);
        Assert.True(reconciliation.Violations.Count == 0, report);
        Assert.True(fixedApplied >= floor && computedApplied >= floor, $"too few postings (floor {floor} each): {report}");
    }

    /// <summary>One account pays 1-5 others; the caller lists the postings in random order.</summary>
    private static LedgerCommand FixedPosting(IdempotencyKey key, AccountId[] accounts, Random random)
    {
        var picked = Pick(accounts, random, random.Next(2, 7));
        var postings = new List<Posting>();
        long total = 0;
        foreach (var payee in picked.Skip(1))
        {
            var amount = random.NextInt64(1, 1_001);
            total += amount;
            postings.Add(new Posting(payee, amount));
        }

        postings.Add(new Posting(picked[0], -total));
        var shuffled = postings.ToArray();
        random.Shuffle(shuffled);
        return LedgerCommand.Create(key, TransactionKind.Transfer, shuffled);
    }

    /// <summary>
    /// The first account (in the caller's random order) pays every other one an amount derived from the payee's
    /// locked balance. Accounts are passed in random order, sometimes with a duplicate.
    /// </summary>
    private static Task<PostingResult> ComputedPostingAsync(PostgresLedger ledger, IdempotencyKey key, AccountId[] accounts, Random random)
    {
        var picked = Pick(accounts, random, random.Next(2, 9));
        var toLock = new List<AccountId>(picked);
        if (random.Next(4) == 0)
        {
            toLock.Insert(random.Next(toLock.Count + 1), picked[random.Next(picked.Length)]);
        }

        return ledger.PostComputedAsync(
            key,
            TransactionKind.Settle,
            null,
            $"pay-from:{picked[0]}:to:{string.Join(',', picked.Skip(1))}",
            toLock,
            balances =>
            {
                var postings = picked.Skip(1).Select(payee => new Posting(payee, 1 + (balances[payee] % 97))).ToList();
                postings.Add(new Posting(picked[0], -postings.Sum(p => p.Amount)));
                return postings;
            },
            Ct);
    }

    private static AccountId[] Pick(AccountId[] accounts, Random random, int count)
    {
        var shuffled = accounts.ToArray();
        random.Shuffle(shuffled);
        return shuffled[..count];
    }
}
