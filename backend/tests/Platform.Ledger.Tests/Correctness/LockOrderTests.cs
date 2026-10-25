using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// Rows are locked in ascending account id whatever order the caller lists them in (CLAUDE.md 3.2 #11) — the rule
/// that keeps concurrent postings deadlock-free. Observed directly instead of hoped for from a fuzz run: the highest
/// account is held by another session, the posting is left blocked on it, and every LOWER account must already be
/// locked by the posting. Locking in caller order (or descending) would block on the highest one first, holding nothing.
/// </summary>
public sealed class LockOrderTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("ABC")]
    [InlineData("CBA")]
    [InlineData("BCA")]
    public async Task Computed_postings_lock_accounts_in_ascending_id_order_whatever_order_the_caller_passes(string callerOrder)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var ascending = await ThreeFundedAccountsAsync(db);

        var result = await AssertLowerAccountsLockedWhileBlockedOnTheHighestAsync(db, ascending, () => db.Ledger.PostComputedAsync(
            IdempotencyKey.From($"settle:lock-order:{callerOrder}"),
            TransactionKind.Settle,
            null,
            "lock order probe",
            InCallerOrder(ascending, callerOrder),
            _ => [new Posting(ascending[0], -1), new Posting(ascending[1], -1), new Posting(ascending[2], 2)],
            Ct));

        Assert.Equal(PostingStatus.Applied, result.Status);
    }

    [Theory]
    [InlineData("ABC")]
    [InlineData("CBA")]
    public async Task Fixed_postings_lock_accounts_in_ascending_id_order_whatever_order_the_caller_passes(string callerOrder)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var ascending = await ThreeFundedAccountsAsync(db);
        var amounts = new Dictionary<AccountId, long> { [ascending[0]] = -1, [ascending[1]] = -1, [ascending[2]] = 2 };
        var command = LedgerCommand.Create(
            IdempotencyKey.From($"transfer:lock-order:{callerOrder}"),
            TransactionKind.Transfer,
            InCallerOrder(ascending, callerOrder).Select(a => new Posting(a, amounts[a])));

        var result = await AssertLowerAccountsLockedWhileBlockedOnTheHighestAsync(db, ascending, () => db.Ledger.PostAsync(command, Ct));

        Assert.Equal(PostingStatus.Applied, result.Status);
    }

    private static async Task<AccountId[]> ThreeFundedAccountsAsync(TestDatabase db)
    {
        AccountId[] accounts =
        [
            await Accounts.PlayerAsync(db, 1, 10, Ct),
            await Accounts.PlayerAsync(db, 2, 10, Ct),
            await Accounts.PlayerAsync(db, 3, 10, Ct),
        ];
        return [.. accounts.OrderBy(a => a.Value)];
    }

    /// <summary>"CBA" = highest id first, "BCA" = middle, highest, lowest...</summary>
    private static AccountId[] InCallerOrder(AccountId[] ascending, string order) => [.. order.Select(letter => ascending[letter - 'A'])];

    private static async Task<PostingResult> AssertLowerAccountsLockedWhileBlockedOnTheHighestAsync(
        TestDatabase db,
        AccountId[] ascending,
        Func<Task<PostingResult>> post)
    {
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await holder.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand("SELECT 1 FROM ledger.account AS a WHERE a.id = $1 FOR UPDATE", holder, holding))
        {
            hold.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = ascending[^1].Value });
            await hold.ExecuteNonQueryAsync(Ct);
        }

        var posting = post();
        try
        {
            // Released well within the runtime role's lock_timeout (5 s): probing takes milliseconds.
            Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, holder.ProcessID, 1, Ct));
            foreach (var lower in ascending[..^1])
            {
                await using var probe = db.Admin.CreateCommand("SELECT 1 FROM ledger.account AS a WHERE a.id = $1 FOR UPDATE NOWAIT");
                probe.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = lower.Value });
                var error = await Assert.ThrowsAsync<PostgresException>(() => probe.ExecuteScalarAsync(Ct));
                Assert.Equal(PostgresErrorCodes.LockNotAvailable, error.SqlState);
            }
        }
        finally
        {
            await holding.RollbackAsync(Ct);
        }

        return await posting;
    }
}
