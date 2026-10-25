using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// <see cref="InsufficientFundsException"/>: nothing is written, the key stays usable, and <c>Account</c> names the debit
/// that failed (contract: entries are written one statement per account in order, so it is known; never guessed).
/// Npgsql does not name the failing command when it is the FIRST of a batch, so that position is tested on purpose.
/// The case of a later statement among several debits is covered by
/// <c>Security.FailureSemanticsTests.Insufficient_funds_names_the_debit_that_failed_when_there_are_several</c>.
/// </summary>
public sealed class InsufficientFundsAttributionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_single_debit_that_cannot_be_covered_names_its_account_writes_nothing_and_leaves_the_key_usable(
        bool debitIsTheFirstStatement)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var low = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var high = await Accounts.PlayerAsync(db, 2, 0, Ct);
        Assert.True(low.Value < high.Value);
        var (payer, payee) = debitIsTheFirstStatement ? (low, high) : (high, low);
        await db.Ledger.PostAsync(Commands.Issue("issue:short:fund", issuance, payer, 10), Ct);
        var command = Commands.Transfer("transfer:short:0001", payer, payee, 11);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var error = await Assert.ThrowsAsync<InsufficientFundsException>(() => db.Ledger.PostAsync(command, Ct));

        Assert.Equal(payer, error.Account);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));

        // Nothing was applied, so the same key is still free: once the payer can cover it, the retry applies.
        await db.Ledger.PostAsync(Commands.Issue("issue:short:top-up", issuance, payer, 1), Ct);
        var retry = await db.Ledger.PostAsync(command, Ct);

        Assert.Equal(PostingStatus.Applied, retry.Status);
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(payer, Ct));
        Assert.Equal(11, await db.Ledger.GetBalanceAsync(payee, Ct));
    }

    [Fact]
    public async Task With_several_debits_a_failing_first_statement_is_named_exactly_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var poor = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var rich = await Accounts.PlayerAsync(db, 2, 0, Ct);
        var winner = await Accounts.PlayerAsync(db, 3, 0, Ct);
        Assert.True(poor.Value < rich.Value && rich.Value < winner.Value);
        await db.Ledger.PostAsync(Commands.Issue("issue:short:poor", issuance, poor, 10), Ct);
        await db.Ledger.PostAsync(Commands.Issue("issue:short:rich", issuance, rich, 1_000), Ct);
        var settle = LedgerCommand.Create(
            IdempotencyKey.From("settle:short:0001"),
            TransactionKind.Settle,
            [new Posting(poor, -100), new Posting(rich, -100), new Posting(winner, 200)]);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var error = await Assert.ThrowsAsync<InsufficientFundsException>(() => db.Ledger.PostAsync(settle, Ct));

        Assert.Equal(poor, error.Account);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }
}
