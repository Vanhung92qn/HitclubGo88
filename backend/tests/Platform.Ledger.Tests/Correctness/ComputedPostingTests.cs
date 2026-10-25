using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// Postings whose amounts depend on balances (<see cref="ILedger.PostComputedAsync"/>): the balances handed to
/// <c>compute</c> are read under lock, inside the transaction that applies the result, and nothing outside the locked
/// set can be touched.
/// </summary>
public sealed class ComputedPostingTests(PostgresFixture fixture)
{
    private const string Intent = "round 42: loser owes 100";

    private static readonly LedgerReference Round = new(1, 42);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_settlement_caps_the_loser_at_his_balance_and_pays_the_winner_what_was_collected()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var winner = await Accounts.PlayerAsync(db, 1, 10, Ct);
        var loser = await Accounts.PlayerAsync(db, 2, 60, Ct);
        var seen = new List<KeyValuePair<AccountId, long>>();

        var result = await db.Ledger.PostComputedAsync(
            IdempotencyKey.From("settle:capped:round-42"),
            TransactionKind.Settle,
            Round,
            Intent,
            [loser, winner],
            balances =>
            {
                seen.AddRange(balances.OrderBy(b => b.Key.Value));
                var paid = Math.Min(100, balances[loser]);
                return [new Posting(loser, -paid), new Posting(winner, paid)];
            },
            Ct);

        // compute saw exactly the locked accounts, with their committed balances.
        Assert.Equal(
            new[] { KeyValuePair.Create(winner, 10L), KeyValuePair.Create(loser, 60L) }.OrderBy(b => b.Key.Value),
            seen);
        Assert.Equal(PostingStatus.Applied, result.Status);
        Assert.Equal(Commands.Sorted(new AppliedEntry(loser, -60, 0), new AppliedEntry(winner, 60, 70)), result.Entries);
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(loser, Ct));
        Assert.Equal(70, await db.Ledger.GetBalanceAsync(winner, Ct));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 3, Ct);
    }

    [Fact]
    public async Task Compute_is_not_invoked_when_the_key_was_already_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var winner = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var loser = await Accounts.PlayerAsync(db, 2, 60, Ct);
        var invocations = 0;
        IEnumerable<Posting> Settle(IReadOnlyDictionary<AccountId, long> balances)
        {
            Interlocked.Increment(ref invocations);
            return [new Posting(loser, -balances[loser]), new Posting(winner, balances[loser])];
        }

        var key = IdempotencyKey.From("settle:once:round-42");
        var first = await db.Ledger.PostComputedAsync(key, TransactionKind.Settle, Round, Intent, [loser, winner], Settle, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var replay = await db.Ledger.PostComputedAsync(key, TransactionKind.Settle, Round, Intent, [loser, winner], Settle, Ct);

        Assert.Equal(PostingStatus.Applied, first.Status);
        Assert.Equal(PostingStatus.AlreadyApplied, replay.Status);
        Assert.Equal(1, invocations);
        Assert.Equal(first.TransactionId, replay.TransactionId);
        Assert.Equal(first.Entries, replay.Entries);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    /// <summary>
    /// An account outside <c>accountsToLock</c> would be locked out of ascending order. The call is refused, nothing is
    /// written, and the key is NOT burned: the corrected call under the same key applies.
    /// </summary>
    [Fact]
    public async Task A_computed_posting_to_an_account_that_was_not_locked_throws_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var winner = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var loser = await Accounts.PlayerAsync(db, 2, 60, Ct);
        var bystander = await Accounts.PlayerAsync(db, 3, 0, Ct);
        var key = IdempotencyKey.From("settle:unlocked:round-42");
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        // A rejection (error contract, kind 2), not an InvalidOperationException: ObjectDisposedException is one of
        // those, and it says nothing about the key.
        var error = await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => db.Ledger.PostComputedAsync(
            key, TransactionKind.Settle, Round, Intent, [loser, winner],
            _ => [new Posting(loser, -60), new Posting(bystander, 60)],
            Ct));

        Assert.Contains(bystander.ToString(), error.Message, StringComparison.Ordinal);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));

        var corrected = await db.Ledger.PostComputedAsync(
            key, TransactionKind.Settle, Round, Intent, [loser, winner],
            _ => [new Posting(loser, -60), new Posting(winner, 60)],
            Ct);

        Assert.Equal(PostingStatus.Applied, corrected.Status);
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(bystander, Ct));
        Assert.Equal(60, await db.Ledger.GetBalanceAsync(winner, Ct));
    }

    [Fact]
    public async Task A_missing_account_among_the_accounts_to_lock_throws_before_compute_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var winner = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var loser = await Accounts.PlayerAsync(db, 2, 60, Ct);
        var missing = await LedgerProbe.MissingAccountAsync(db, Ct);
        var invocations = 0;
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var error = await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => db.Ledger.PostComputedAsync(
            IdempotencyKey.From("settle:missing:round-42"), TransactionKind.Settle, Round, Intent, [loser, winner, missing],
            _ =>
            {
                Interlocked.Increment(ref invocations);
                return [new Posting(loser, -60), new Posting(winner, 60)];
            },
            Ct));

        Assert.Contains(missing.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Equal(0, invocations);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }
}
