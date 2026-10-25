using System.Collections.Concurrent;
using System.Diagnostics;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Ledger.Tests.Fuzz;

/// <summary>
/// Concurrent random workload against one ledger. Every outcome is checked against what the contract allows the
/// moment it arrives; balances and keys are only learned from <see cref="PostingStatus.Applied"/> results.
/// </summary>
internal sealed class FuzzRun
{
    /// <summary>Half of all account picks come from these few players, so postings overlap and contend.</summary>
    private const int HotPlayers = 16;

    private const int CrashPercent = 4;
    private const int KeptViolations = 50;

    private static readonly LedgerFaultPoint[] FaultPoints = Enum.GetValues<LedgerFaultPoint>();
    private static readonly CrashMode[] CrashModes = Enum.GetValues<CrashMode>();

    private readonly FuzzSettings _settings;
    private readonly PostgresLedger _ledger;
    private readonly CrashInjector _crashes;
    private readonly LedgerModel _model;
    private readonly AccountId _issuance;
    private readonly AccountId _rake;
    private readonly IReadOnlyList<AccountId> _players;
    private readonly ConcurrentDictionary<string, long> _counts = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _violations = new();
    private long _violationCount;
    private long _nextRound;

    public FuzzRun(
        FuzzSettings settings,
        PostgresLedger ledger,
        CrashInjector crashes,
        LedgerModel model,
        AccountId issuance,
        AccountId rake,
        IReadOnlyList<AccountId> players)
    {
        _settings = settings;
        _ledger = ledger;
        _crashes = crashes;
        _model = model;
        _issuance = issuance;
        _rake = rake;
        _players = players;
    }

    public long ViolationCount => Interlocked.Read(ref _violationCount);

    public IReadOnlyCollection<string> Violations => _violations.ToArray();

    public long CountOf(string counter) => _counts.GetValueOrDefault(counter);

    public IEnumerable<KeyValuePair<string, long>> Counts => _counts.OrderBy(c => c.Key, StringComparer.Ordinal);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var workers = Enumerable.Range(0, _settings.Workers)
            .Select(worker => Task.Run(() => WorkAsync(worker, clock, cancellationToken), cancellationToken))
            .ToArray();
        await Task.WhenAll(workers);
    }

    /// <summary>Records a violation found outside the workers (final checks), in the same report.</summary>
    public void Violate(string message)
    {
        Interlocked.Increment(ref _violationCount);
        if (_violations.Count < KeptViolations)
        {
            _violations.Enqueue(message);
        }
    }

    /// <summary>Deterministic, well-spread seed per worker (HashCode.Combine is randomized per process).</summary>
    public static int DeriveSeed(int seed, int stream)
    {
        var z = (((ulong)(uint)seed << 32) | (uint)stream) + 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (int)((z ^ (z >> 31)) & int.MaxValue);
    }

    private async Task WorkAsync(int worker, Stopwatch clock, CancellationToken cancellationToken)
    {
        var random = new Random(DeriveSeed(_settings.Seed, worker));
        var sequence = 0;
        while (clock.Elapsed < _settings.Duration)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var roll = random.Next(100);
            if (roll < 17)
            {
                await ReplayAsync(random, cancellationToken);
                continue;
            }

            if (roll < 27)
            {
                await ReuseWithDifferentIntentAsync(random, cancellationToken);
                continue;
            }

            var key = IdempotencyKey.From($"fz:{_settings.Seed}:{worker}:{sequence++}");
            FuzzOperation operation = roll switch
            {
                < 67 => NewTransfer(key, random),
                < 75 => NewSplitTransfer(key, random),
                < 80 => NewCoinIssue(key, random),
                _ => NewSettlement(key, random),
            };
            var crash = random.Next(100) < CrashPercent
                ? new CrashPlan(FaultPoints[random.Next(FaultPoints.Length)], CrashModes[random.Next(CrashModes.Length)])
                : null;
            await PostNewAsync(operation, crash, cancellationToken);
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Operations
    // ------------------------------------------------------------------------------------------------------------

    private FixedOperation NewTransfer(IdempotencyKey key, Random random)
    {
        var pair = PickDistinctPlayers(random, 2);
        var amount = PickAmount(random, pair[0]);
        Posting[] postings = [new(pair[0], -amount), new(pair[1], amount)];
        random.Shuffle(postings);
        return new FixedOperation(LedgerCommand.Create(key, TransactionKind.Transfer, postings), "transfer");
    }

    /// <summary>Amounts that usually fit, sometimes sit exactly on the balance edge, sometimes can never fit.</summary>
    private long PickAmount(Random random, AccountId payer) => random.Next(100) switch
    {
        < 55 => random.NextInt64(1, 5_001),
        < 80 => random.NextInt64(1, 250_001),
        < 92 => Math.Max(1, _model.BalanceOf(payer) + random.Next(-1, 2)),
        _ => random.NextInt64(1_000_000_000_000, 2_000_000_000_000),
    };

    /// <summary>One payer pays several payees, or several payers pay one payee (several debits in one transaction).</summary>
    private FixedOperation NewSplitTransfer(IdempotencyKey key, Random random)
    {
        var accounts = PickDistinctPlayers(random, random.Next(3, 5));
        var onePays = random.Next(2) == 0;
        var postings = new List<Posting>();
        long total = 0;
        foreach (var account in accounts.Skip(1))
        {
            var amount = random.NextInt64(1, 20_001);
            total += amount;
            postings.Add(new Posting(account, onePays ? amount : -amount));
        }

        postings.Add(new Posting(accounts[0], onePays ? -total : total));
        var shuffled = postings.ToArray();
        random.Shuffle(shuffled);
        return new FixedOperation(LedgerCommand.Create(key, TransactionKind.Transfer, shuffled), "split");
    }

    private FixedOperation NewCoinIssue(IdempotencyKey key, Random random)
    {
        var amount = random.NextInt64(1, 100_001);
        Posting[] postings = [new(_issuance, -amount), new(PickPlayer(random), amount)];
        random.Shuffle(postings);
        return new FixedOperation(LedgerCommand.Create(key, TransactionKind.CoinIssue, postings), "issue");
    }

    /// <summary>A settlement over a random, overlapping set of accounts, passed in random order.</summary>
    private SettlementOperation NewSettlement(IdempotencyKey key, Random random)
    {
        var participants = PickDistinctPlayers(random, random.Next(3, 11));
        var payerCount = random.Next(1, participants.Count);
        var withRake = random.Next(2) == 0;
        var plan = new Settlement(
            participants.Take(payerCount).ToArray(),
            participants.Skip(payerCount).ToArray(),
            withRake ? _rake : null,
            withRake ? random.Next(1, 1_001) : 0,
            random.NextInt64(1, 50_001),
            OverdrawFirstPayer: random.Next(100) < 8);

        var toLock = new List<AccountId>(participants);
        if (withRake)
        {
            toLock.Add(_rake);
        }

        var order = toLock.ToArray();
        random.Shuffle(order);
        toLock = [.. order];
        if (random.Next(5) == 0)
        {
            toLock.Insert(random.Next(toLock.Count + 1), toLock[random.Next(toLock.Count)]);
        }

        var round = new LedgerReference(1, Interlocked.Increment(ref _nextRound));
        return new SettlementOperation(key, round, plan.Describe(), toLock, plan);
    }

    private static FuzzOperation DifferentIntent(FuzzOperation original, Random random)
    {
        switch (original)
        {
            case FixedOperation f when random.Next(3) == 0:
                return new FixedOperation(
                    LedgerCommand.Create(f.Key, f.Command.Kind, f.Command.Postings, new LedgerReference(77, 1)),
                    "conflict: same postings, other reference");

            case FixedOperation f when random.Next(2) == 0:
                var step = Math.Sign(f.Command.Postings[0].Amount);
                var changed = f.Command.Postings.Select((posting, index) => index switch
                {
                    0 => posting with { Amount = posting.Amount + step },
                    1 => posting with { Amount = posting.Amount - step },
                    _ => posting,
                });
                return new FixedOperation(
                    LedgerCommand.Create(f.Key, f.Command.Kind, changed, f.Command.Reference),
                    "conflict: other amounts");

            case FixedOperation f:
                var first = f.Command.Postings[0].Account;
                var second = f.Command.Postings[1].Account;
                var plan = new Settlement([first], [second], null, 0, 1, OverdrawFirstPayer: false);
                return new SettlementOperation(f.Key, new LedgerReference(77, 2), plan.Describe(), [second, first], plan)
                {
                    Shape = "conflict: fixed key sent as computed",
                };

            case SettlementOperation s when random.Next(2) == 0:
                return s with { Intent = s.Intent + "|other", Shape = "conflict: other computed intent" };

            case SettlementOperation s:
                return new FixedOperation(
                    LedgerCommand.Create(
                        s.Key,
                        TransactionKind.Settle,
                        [new Posting(s.Plan.Payers[0], -1), new Posting(s.Plan.Payees[0], 1)],
                        s.Reference),
                    "conflict: computed key sent as fixed");

            default:
                throw new InvalidOperationException($"Unknown operation {original.GetType().Name}.");
        }
    }

    private AccountId PickPlayer(Random random) =>
        random.Next(2) == 0
            ? _players[random.Next(Math.Min(HotPlayers, _players.Count))]
            : _players[random.Next(_players.Count)];

    private List<AccountId> PickDistinctPlayers(Random random, int count)
    {
        var picked = new List<AccountId>(count);
        while (picked.Count < count)
        {
            var account = PickPlayer(random);
            if (!picked.Contains(account))
            {
                picked.Add(account);
            }
        }

        return picked;
    }

    // ------------------------------------------------------------------------------------------------------------
    // Sending and judging
    // ------------------------------------------------------------------------------------------------------------

    private async Task PostNewAsync(FuzzOperation operation, CrashPlan? crash, CancellationToken cancellationToken)
    {
        var probe = new ComputeProbe();
        var outcome = await AttemptAsync(operation, probe, crash, cancellationToken);
        if (crash is not { Fired: true })
        {
            JudgeNewKey(operation, outcome, probe);
            return;
        }

        Count(FuzzCounter.Crashes);
        Count($"crash {crash}");
        if (!IsCrashFailure(crash, outcome.Error))
        {
            Violate(operation, $"crash {crash} was injected but the call ended with {outcome}");
        }

        // Retry with the SAME key, as a caller must. The crash came before COMMIT, so the crashed attempt must have
        // left nothing behind: the retry applies the posting now, or is rejected on today's balances.
        var retryProbe = new ComputeProbe();
        var retry = await AttemptAsync(operation, retryProbe, crash: null, cancellationToken);
        if (retry.Result is { Status: PostingStatus.AlreadyApplied })
        {
            Violate(operation, $"crash {crash}: the retry found the key already applied, so the crashed attempt committed");
            return;
        }

        if (retry.Result is { Status: PostingStatus.Applied })
        {
            Count(FuzzCounter.CrashRetriesApplied);
        }

        JudgeNewKey(operation, retry, retryProbe);
    }

    private async Task<Outcome> AttemptAsync(
        FuzzOperation operation,
        ComputeProbe probe,
        CrashPlan? crash,
        CancellationToken cancellationToken)
    {
        _crashes.Plan = crash;
        try
        {
            return new Outcome(await operation.ExecuteAsync(_ledger, probe, cancellationToken), null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new Outcome(null, ex);
        }
        finally
        {
            _crashes.Plan = null;
        }
    }

    /// <summary>
    /// A thrown crash must reach the caller unchanged. A killed session must surface as one of the two exceptions the
    /// ILedger contract tells callers to retry with the same key: "unavailable" before COMMIT was sent, "outcome
    /// unknown" (or "unavailable") at COMMIT — never as a raw database exception. Anything else, above all success,
    /// means the ledger hid the crash.
    /// </summary>
    private static bool IsCrashFailure(CrashPlan crash, Exception? error) => crash.Mode switch
    {
        CrashMode.Throw => error is InjectedCrashException,
        CrashMode.TerminateSession => crash.Point == LedgerFaultPoint.BeforeCommit
            ? error is LedgerOutcomeUnknownException or LedgerUnavailableException
            : error is LedgerUnavailableException,
        _ => false,
    };

    /// <summary>What a key that was never applied before may legitimately produce.</summary>
    private void JudgeNewKey(FuzzOperation operation, Outcome outcome, ComputeProbe probe)
    {
        switch (outcome)
        {
            case { Result: { Status: PostingStatus.Applied } result }:
                CheckAppliedEntries(operation, result, probe);
                if (!_model.TryRecordApplied(operation, result))
                {
                    Violate(operation, "a second Applied result for the same key: money moved twice");
                }

                Count(FuzzCounter.Applied);
                Count($"applied {operation.Shape}");
                break;

            case { Result: { Status: PostingStatus.AlreadyApplied } }:
                Violate(operation, "a key never applied before reported AlreadyApplied");
                break;

            case { Error: InsufficientFundsException ex }:
                CheckOverdraftAttribution(operation, ex);
                Count(FuzzCounter.Overdrafts);
                Count($"overdraft {operation.Shape}");
                break;

            case { Error: ArgumentException } when operation is SettlementOperation && probe.LastPostings is { Count: < 2 }:
                // Every payer was empty: nothing to settle. PostingRules rejects it and nothing is written.
                Count(FuzzCounter.EmptySettlements);
                break;

            default:
                Violate(operation, $"unexpected outcome {outcome}");
                break;
        }
    }

    private void CheckAppliedEntries(FuzzOperation operation, PostingResult result, ComputeProbe probe)
    {
        foreach (var entry in result.Entries.Where(e => e.Account != _issuance && e.BalanceAfter < 0))
        {
            Violate(operation, $"applied entry left account {entry.Account} at {entry.BalanceAfter}");
        }

        if (operation is FixedOperation fixedOperation)
        {
            if (!result.Entries.Select(e => (e.Account, e.Amount))
                    .SequenceEqual(fixedOperation.Command.Postings.Select(p => (p.Account, p.Amount))))
            {
                Violate(operation, $"applied entries [{Describe(result.Entries)}] differ from the command");
            }

            return;
        }

        var settlement = (SettlementOperation)operation;
        if (probe.Calls < 1 || probe.LastBalances is not { } balances || probe.LastPostings is not { } computed)
        {
            Violate(operation, "applied without calling compute");
            return;
        }

        var locked = settlement.AccountsToLock.Distinct().ToHashSet();
        if (!locked.SetEquals(balances.Keys))
        {
            Violate(operation, $"compute saw balances of [{string.Join(", ", balances.Keys)}], not of the locked accounts");
        }

        var expected = PostingRules.Normalize(computed);
        if (!result.Entries.Select(e => (e.Account, e.Amount)).SequenceEqual(expected.Select(p => (p.Account, p.Amount))))
        {
            Violate(operation, $"applied entries [{Describe(result.Entries)}] differ from what compute returned");
        }

        // The balances handed to compute were read under the row locks: each entry must start exactly from them.
        foreach (var entry in result.Entries)
        {
            if (!balances.TryGetValue(entry.Account, out var before) || entry.BalanceAfter != before + entry.Amount)
            {
                Violate(operation, $"entry for {entry.Account} ends at {entry.BalanceAfter}, but compute was shown {before} and posted {entry.Amount}");
            }
        }
    }

    /// <summary>
    /// The contract: the account that could not cover its debit — entries are written one statement per account, in
    /// order, so it is always known (null only if that ordering assumption broke). Never an account that cannot
    /// overdraw: a credit, the issuance account, or a payer whose debit fit the balance it was shown under lock.
    /// </summary>
    private void CheckOverdraftAttribution(FuzzOperation operation, InsufficientFundsException ex)
    {
        if (operation.AccountsThatMayOverdraw.Count == 0)
        {
            Violate(operation, $"rejected for insufficient funds ({ex.Account}) although it cannot overdraw");
            return;
        }

        if (ex.Account is not { } account || !operation.AccountsThatMayOverdraw.Contains(account))
        {
            Violate(
                operation,
                $"insufficient funds attributed to {ex.Account?.ToString() ?? "null"}; "
                + $"only [{string.Join(", ", operation.AccountsThatMayOverdraw)}] can overdraw");
        }
    }

    private async Task ReplayAsync(Random random, CancellationToken cancellationToken)
    {
        if (_model.PickApplied(random) is not { } applied)
        {
            return;
        }

        var probe = new ComputeProbe();
        var outcome = await AttemptAsync(applied.Operation, probe, crash: null, cancellationToken);
        if (outcome.Result is { Status: PostingStatus.AlreadyApplied } result
            && result.TransactionId == applied.Result.TransactionId
            && result.Entries.SequenceEqual(applied.Result.Entries)
            && probe.Calls == 0)
        {
            Count(FuzzCounter.Replays);
            return;
        }

        Violate(
            applied.Operation,
            $"replay with the same intent returned {outcome} [{(outcome.Result is { } r ? Describe(r.Entries) : "")}] "
            + $"with {probe.Calls} compute call(s); expected AlreadyApplied of transaction {applied.Result.TransactionId} "
            + $"[{Describe(applied.Result.Entries)}] without calling compute");
    }

    private async Task ReuseWithDifferentIntentAsync(Random random, CancellationToken cancellationToken)
    {
        if (_model.PickApplied(random) is not { } applied)
        {
            return;
        }

        var conflicting = DifferentIntent(applied.Operation, random);
        if (conflicting.IntentHash().AsSpan().SequenceEqual(applied.Operation.IntentHash()))
        {
            Violate(applied.Operation, $"test bug: '{conflicting.Shape}' produced the same intent");
            return;
        }

        var probe = new ComputeProbe();
        var outcome = await AttemptAsync(conflicting, probe, crash: null, cancellationToken);
        if (outcome.Error is IdempotencyConflictException ex && ex.Key == applied.Operation.Key && probe.Calls == 0)
        {
            Count(FuzzCounter.Conflicts);
            Count(conflicting.Shape);
            return;
        }

        Violate(applied.Operation, $"{conflicting.Shape}: expected IdempotencyConflict without calling compute, got {outcome} with {probe.Calls} compute call(s)");
    }

    private void Violate(FuzzOperation operation, string message) =>
        Violate($"[{operation.Key}, {operation.Shape}] {message}");

    private void Count(string counter) => _counts.AddOrUpdate(counter, 1, (_, value) => value + 1);

    private static string Describe(IEnumerable<AppliedEntry> entries) =>
        string.Join(" ", entries.Select(e => $"{e.Account}:{e.Amount}->{e.BalanceAfter}"));
}

internal readonly record struct Outcome(PostingResult? Result, Exception? Error)
{
    public override string ToString() =>
        Result is { } result
            ? $"{result.Status} (transaction {result.TransactionId})"
            : $"{Error?.GetType().Name}: {Error?.Message}";
}

/// <summary>Names of the counters the test asserts minimums on.</summary>
internal static class FuzzCounter
{
    public const string Applied = "applied: new key";
    public const string Overdrafts = "rejected: insufficient funds";
    public const string EmptySettlements = "rejected: settlement with nothing to move";
    public const string Replays = "replayed: AlreadyApplied with the identical result";
    public const string Conflicts = "reused key with another intent: IdempotencyConflict";
    public const string Crashes = "crashes injected";
    public const string CrashRetriesApplied = "crashed, then applied by the retry with the same key";
}
