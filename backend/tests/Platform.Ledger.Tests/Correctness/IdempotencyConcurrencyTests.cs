using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// One idempotency key under real concurrency (docs/KE-HOACH-NEN-TANG.md, P1 verify table, rows 1-2). The call that
/// claims the key is held right after its claim until the others are provably blocked behind it inside PostgreSQL:
/// the race these tests are about cannot silently fail to happen.
/// </summary>
public sealed class IdempotencyConcurrencyTests(PostgresFixture fixture)
{
    /// <summary>
    /// Sessions of the ledger under test; the other calls queue for them in the pool. Bounded so this class stays well
    /// below the runtime role's CONNECTION LIMIT while other classes run in parallel.
    /// </summary>
    private const int PoolSize = 16;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_thousand_concurrent_calls_with_the_same_command_apply_it_exactly_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder => builder.MaxPoolSize = PoolSize);
        var ledger = RuntimeLedger.Create(dataSource);
        var claimant = new ClaimantHold(db.Admin, blockedSessions: PoolSize - 1);
        ledger.FaultInjector = claimant.InjectAsync;
        var command = Commands.Issue("issue:race:same-command", issuance, player, 5);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 1_000).Select(_ => AttemptAsync(ledger, command)));

        // First the key itself: claimed by exactly one call, while others provably waited on that claim.
        Assert.Equal(1, claimant.Claims);
        Assert.True(
            claimant.MostBlocked >= PoolSize - 1,
            $"Only {claimant.MostBlocked} sessions ever waited behind the claim: the calls did not race.");
        Assert.Empty(outcomes.Where(o => o.Error is not null).Select(o => o.Error!.GetType().Name).Distinct());
        var results = outcomes.Select(o => o.Result!).ToList();
        var applied = Assert.Single(results, r => r.Status == PostingStatus.Applied);
        Assert.Equal(999, results.Count(r => r.Status == PostingStatus.AlreadyApplied));
        Assert.Equal(Commands.Sorted(new AppliedEntry(issuance, -5, -5), new AppliedEntry(player, 5, 5)), applied.Entries);
        Assert.All(results, result =>
        {
            Assert.Equal(applied.TransactionId, result.TransactionId);
            Assert.Equal(applied.Entries, result.Entries);
        });

        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((1L, 2L, 1L), after.Counts);
        Assert.Equal(5, after.BalanceOf(player));
        Assert.Equal(-5, after.BalanceOf(issuance));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    [Fact]
    public async Task Concurrent_calls_with_one_key_and_different_amounts_apply_exactly_one_and_reject_every_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder => builder.MaxPoolSize = PoolSize);
        var ledger = RuntimeLedger.Create(dataSource);
        var claimant = new ClaimantHold(db.Admin, blockedSessions: PoolSize - 1);
        ledger.FaultInjector = claimant.InjectAsync;
        var key = IdempotencyKey.From("issue:race:different-intents");

        // Amounts 1..100 under one key: a hundred different movements claiming to be the same one.
        var outcomes = await Task.WhenAll(Enumerable.Range(1, 100)
            .Select(amount => AttemptAsync(ledger, Commands.Issue(key.Value, issuance, player, amount))));

        // First the key itself: claimed by exactly one call, while others provably waited on that claim.
        Assert.Equal(1, claimant.Claims);
        Assert.True(
            claimant.MostBlocked >= PoolSize - 1,
            $"Only {claimant.MostBlocked} sessions ever waited behind the claim: the calls did not race.");
        var winner = Assert.Single(outcomes, o => o.Result is not null);
        Assert.Equal(PostingStatus.Applied, winner.Result!.Status);
        var rejected = outcomes.Where(o => o.Result is null).ToList();
        Assert.Equal(99, rejected.Count);
        Assert.All(rejected, o => Assert.Equal(key, Assert.IsType<IdempotencyConflictException>(o.Error).Key));

        var amount = winner.Command.Postings.Single(p => p.Account == player).Amount;
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((1L, 2L, 1L), after.Counts);
        Assert.Equal(amount, after.BalanceOf(player));
        Assert.Equal(-amount, after.BalanceOf(issuance));
        // The key holds the winner's intent, so its later retries are recognised and every other intent is refused.
        Assert.Equal(IntentHash.Of(winner.Command), await db.ScalarAsync<byte[]>("SELECT t.intent_hash FROM ledger.transaction AS t"));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    /// <summary>
    /// Every call's outcome, failures included: a broken ledger must show up in the assertions on the key and the
    /// statuses, not as whichever exception Task.WhenAll happens to rethrow first.
    /// </summary>
    private static async Task<Outcome> AttemptAsync(PostgresLedger ledger, LedgerCommand command)
    {
        try
        {
            return new Outcome(command, await ledger.PostAsync(command, Ct), null);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new Outcome(command, null, error);
        }
    }

    private sealed record Outcome(LedgerCommand Command, PostingResult? Result, Exception? Error);
}
