using Npgsql;
using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests;

/// <summary>
/// Smoke tests of the ledger spine against real PostgreSQL, using the runtime role like the hosts do.
/// The exhaustive suite (concurrency, crash injection, fuzzing) builds on the same fixture.
/// </summary>
public sealed class LedgerSmokeTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Account_kinds_in_code_match_the_database()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var inDatabase = await ReadKindsAsync(db, "SELECT code, name FROM ledger.account_kind ORDER BY code");
        var inCode = Enum.GetValues<AccountKind>().ToDictionary(k => (short)k, k => SnakeCase(k.ToString()));

        Assert.Equal(inCode.OrderBy(p => p.Key), inDatabase.OrderBy(p => p.Key));
    }

    [Fact]
    public async Task Transaction_kinds_in_code_match_the_database()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var inDatabase = await ReadKindsAsync(db, "SELECT code, name FROM ledger.transaction_kind ORDER BY code");
        var inCode = Enum.GetValues<TransactionKind>().ToDictionary(k => (short)k, k => SnakeCase(k.ToString()));

        Assert.Equal(inCode.OrderBy(p => p.Key), inDatabase.OrderBy(p => p.Key));
    }

    [Fact]
    public async Task Coin_issue_moves_money_and_writes_exactly_one_outbox_message()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1001, Ct);

        var result = await db.Ledger.PostAsync(Issue("issue:smoke:0001", issuance, player, 5_000), Ct);

        Assert.Equal(PostingStatus.Applied, result.Status);
        Assert.Equal(5_000, await db.Ledger.GetBalanceAsync(player, Ct));
        Assert.Equal(-5_000, await db.Ledger.GetBalanceAsync(issuance, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message"));
    }

    [Fact]
    public async Task Same_key_and_intent_is_applied_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1001, Ct);
        var command = Issue("issue:smoke:0002", issuance, player, 700);

        var first = await db.Ledger.PostAsync(command, Ct);
        var second = await db.Ledger.PostAsync(command, Ct);

        Assert.Equal(PostingStatus.Applied, first.Status);
        Assert.Equal(PostingStatus.AlreadyApplied, second.Status);
        Assert.Equal(first.TransactionId, second.TransactionId);
        Assert.Equal(first.Entries, second.Entries);
        Assert.Equal(700, await db.Ledger.GetBalanceAsync(player, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task Same_key_with_a_different_intent_is_a_conflict_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1001, Ct);
        await db.Ledger.PostAsync(Issue("issue:smoke:0003", issuance, player, 700), Ct);

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => db.Ledger.PostAsync(Issue("issue:smoke:0003", issuance, player, 701), Ct));

        Assert.Equal(700, await db.Ledger.GetBalanceAsync(player, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task Overdraft_is_rejected_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var alice = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var bob = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        await db.Ledger.PostAsync(Issue("issue:smoke:0004", issuance, alice, 100), Ct);
        var before = await CountHistoryAsync(db);

        var overdraft = LedgerCommand.Create(
            IdempotencyKey.From("transfer:smoke:0004"),
            TransactionKind.Transfer,
            [new Posting(alice, -101), new Posting(bob, 101)]);
        var error = await Assert.ThrowsAsync<InsufficientFundsException>(() => db.Ledger.PostAsync(overdraft, Ct));

        Assert.Equal(alice, error.Account);
        Assert.Equal(100, await db.Ledger.GetBalanceAsync(alice, Ct));
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(bob, Ct));
        Assert.Equal(before, await CountHistoryAsync(db));
    }

    [Theory]
    [InlineData("UPDATE ledger.account SET balance = balance + 1000000")]
    [InlineData("INSERT INTO ledger.account (kind, allow_negative, owner_id, balance) VALUES (1, false, 99, 1000000)")]
    [InlineData("DELETE FROM ledger.entry")]
    [InlineData("UPDATE ledger.entry SET amount = amount")]
    [InlineData("DELETE FROM ledger.transaction")]
    [InlineData("DELETE FROM outbox.message")]
    public async Task Runtime_role_cannot_create_money_or_rewrite_history(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await using var command = db.App.CreateCommand(sql);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    private static LedgerCommand Issue(string key, AccountId issuance, AccountId player, long amount) =>
        LedgerCommand.Create(
            IdempotencyKey.From(key),
            TransactionKind.CoinIssue,
            [new Posting(issuance, -amount), new Posting(player, amount)]);

    private static async Task<(long Transactions, long Entries, long Messages)> CountHistoryAsync(TestDatabase db) =>
        (await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"),
         await db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry"),
         await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message"));

    private static async Task<Dictionary<short, string>> ReadKindsAsync(TestDatabase db, string sql)
    {
        var kinds = new Dictionary<short, string>();
        await using var command = db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            kinds.Add(reader.GetInt16(0), reader.GetString(1));
        }

        return kinds;
    }

    private static string SnakeCase(string pascalCase) =>
        string.Concat(pascalCase.Select((c, i) =>
            i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
