using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// A replayed key answers with the ORIGINAL application — its entries and their historical balance_after — however
/// much the balances moved since, and moves nothing (<see cref="PostingResult"/> contract).
/// </summary>
public sealed class AlreadyAppliedFidelityTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Replaying_a_key_after_later_activity_returns_the_original_entries_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var alice = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var bob = await Accounts.PlayerAsync(db, 2, 0, Ct);
        var issue = Commands.Issue("issue:fidelity:first", issuance, alice, 100);
        var transfer = Commands.Transfer("transfer:fidelity:second", alice, bob, 30);
        var issued = await db.Ledger.PostAsync(issue, Ct);
        var transferred = await db.Ledger.PostAsync(transfer, Ct);
        await db.Ledger.PostAsync(Commands.Issue("issue:fidelity:third", issuance, alice, 50), Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal(120, before.BalanceOf(alice));

        var replayedIssue = await db.Ledger.PostAsync(issue, Ct);
        var replayedTransfer = await db.Ledger.PostAsync(transfer, Ct);

        Assert.Equal(PostingStatus.AlreadyApplied, replayedIssue.Status);
        Assert.Equal(issued.TransactionId, replayedIssue.TransactionId);
        // Then: alice 100, issuance -100 — not today's 120 and -150.
        Assert.Equal(Commands.Sorted(new AppliedEntry(issuance, -100, -100), new AppliedEntry(alice, 100, 100)), replayedIssue.Entries);
        Assert.Equal(issued.Entries, replayedIssue.Entries);

        Assert.Equal(PostingStatus.AlreadyApplied, replayedTransfer.Status);
        Assert.Equal(transferred.TransactionId, replayedTransfer.TransactionId);
        Assert.Equal(Commands.Sorted(new AppliedEntry(alice, -30, 70), new AppliedEntry(bob, 30, 30)), replayedTransfer.Entries);
        Assert.Equal(transferred.Entries, replayedTransfer.Entries);

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Fact]
    public async Task Replaying_a_computed_key_after_later_activity_returns_the_original_entries_without_computing_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var winner = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var loser = await Accounts.PlayerAsync(db, 2, 60, Ct);
        var key = IdempotencyKey.From("settle:fidelity:round-9");
        var invocations = 0;
        IEnumerable<Posting> LoserOwes100(IReadOnlyDictionary<AccountId, long> balances)
        {
            Interlocked.Increment(ref invocations);
            var paid = Math.Min(100, balances[loser]);
            return [new Posting(loser, -paid), new Posting(winner, paid)];
        }

        var settled = await db.Ledger.PostComputedAsync(
            key, TransactionKind.Settle, new LedgerReference(1, 9), "round 9: loser owes 100", [winner, loser], LoserOwes100, Ct);
        // Afterwards the loser could pay the full 100 — a recomputation would now give a different answer.
        await db.Ledger.PostAsync(Commands.Issue("issue:fidelity:later", issuance, loser, 500), Ct);
        await db.Ledger.PostAsync(Commands.Transfer("transfer:fidelity:later", winner, loser, 10), Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var replayed = await db.Ledger.PostComputedAsync(
            key, TransactionKind.Settle, new LedgerReference(1, 9), "round 9: loser owes 100", [winner, loser], LoserOwes100, Ct);

        Assert.Equal(PostingStatus.AlreadyApplied, replayed.Status);
        Assert.Equal(1, invocations);
        Assert.Equal(settled.TransactionId, replayed.TransactionId);
        Assert.Equal(Commands.Sorted(new AppliedEntry(loser, -60, 0), new AppliedEntry(winner, 60, 60)), replayed.Entries);
        Assert.Equal(settled.Entries, replayed.Entries);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }
}
