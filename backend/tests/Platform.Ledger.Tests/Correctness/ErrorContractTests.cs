using System.Net.Sockets;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// The error contract of <see cref="ILedger"/> (round-2 review): only <see cref="LedgerOutcomeUnknownException"/> and
/// <see cref="LedgerUnavailableException"/> mean "retry with the same key". An error that would fail again must be
/// final — a caller following the contract would otherwise resend it forever.
/// </summary>
public sealed class ErrorContractTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_unknown_account_is_a_final_invariant_violation_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await Accounts.PlayerAsync(db, 1, 100, Ct);
        var unknown = new AccountId(123_456_789);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE id = {unknown.Value}"));

        var error = await Assert.ThrowsAsync<LedgerInvariantViolationException>(() =>
            db.Ledger.PostAsync(Commands.Transfer("transfer:unknown-account:0001", player, unknown, 10), Ct));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
        Assert.Equal(100, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    [Fact]
    public async Task A_balance_beyond_the_javascript_safe_range_is_a_final_invariant_violation_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        await db.Ledger.PostAsync(Commands.Issue("issue:js-safe:0001", issuance, player, MoneyLimits.MaxAbsoluteAmount), Ct);

        var error = await Assert.ThrowsAsync<LedgerInvariantViolationException>(() =>
            db.Ledger.PostAsync(Commands.Issue("issue:js-safe:0002", issuance, player, 1), Ct));

        var cause = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, cause.SqlState);
        Assert.Equal("ck_account_balance_js_safe", cause.ConstraintName);
        Assert.Equal(MoneyLimits.MaxAbsoluteAmount, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    /// <summary>
    /// A conflict is not a rejection: the key IS applied, by another intent (round-4 review). The exception names the
    /// ledger transaction that holds the key, so a caller can see what happened instead of compensating blindly.
    /// </summary>
    [Fact]
    public async Task A_key_applied_with_another_intent_names_the_transaction_that_holds_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var applied = await db.Ledger.PostAsync(Commands.Issue("issue:conflict:0001", issuance, player, 100), Ct);

        var error = await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            db.Ledger.PostAsync(Commands.Issue("issue:conflict:0001", issuance, player, 200), Ct));

        Assert.Equal(applied.TransactionId, error.AppliedTransactionId);
        Assert.Equal(100, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    /// <summary>
    /// The unique index on idempotency keys compares bytes (COLLATE "C"), not the database's libc collation: a glibc
    /// upgrade that reorders characters would otherwise corrupt the index that applies a key at most once.
    /// </summary>
    [Fact]
    public async Task Idempotency_keys_compare_bytewise_whatever_the_database_collation()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal("C", await db.ScalarAsync<string>(
            "SELECT c.collname::text FROM pg_attribute AS a JOIN pg_collation AS c ON c.oid = a.attcollation " +
            "WHERE a.attrelid = 'ledger.\"transaction\"'::regclass AND a.attname = 'idempotency_key'"));
    }

    /// <summary>A row lock held too long: transient, nothing applied, and the key is not burned.</summary>
    [Fact]
    public async Task A_lock_wait_that_times_out_is_unavailable_and_the_same_key_then_applies_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var loser = await Accounts.PlayerAsync(db, 1, 100, Ct);
        var winner = await Accounts.PlayerAsync(db, 2, 0, Ct);
        var key = IdempotencyKey.From("settle:lock-timeout:0001");
        Task<PostingResult> SettleAsync(PostgresLedger ledger) => ledger.PostComputedAsync(
            key, TransactionKind.Settle, null, "lock-timeout round", [loser, winner],
            balances => [new Posting(loser, -balances[loser]), new Posting(winner, balances[loser])],
            Ct);

        await using var impatientSource = RuntimeLedger.CreateDataSource(db, builder => builder.Options = "-c lock_timeout=300");
        await using (var holder = await db.Admin.OpenConnectionAsync(Ct))
        await using (var held = await holder.BeginTransactionAsync(Ct))
        {
            await using (var lockRow = new NpgsqlCommand(
                $"SELECT 1 FROM ledger.account WHERE id = {winner.Value} FOR UPDATE", holder, held))
            {
                await lockRow.ExecuteNonQueryAsync(Ct);
            }

            var error = await Assert.ThrowsAsync<LedgerUnavailableException>(() => SettleAsync(RuntimeLedger.Create(impatientSource)));

            Assert.Equal(key, error.Key);
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(error.InnerException).SqlState);
            await held.RollbackAsync(Ct);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.\"transaction\" WHERE kind = 21"));
        Assert.Equal(PostingStatus.Applied, (await SettleAsync(db.Ledger)).Status);
        Assert.Equal(PostingStatus.AlreadyApplied, (await SettleAsync(db.Ledger)).Status);
        Assert.Equal(100, await db.Ledger.GetBalanceAsync(winner, Ct));
    }

    /// <summary>
    /// Pins the classification against the Npgsql version in use: transient means "the same request can pass
    /// later"; a permission error, a missing table or a rejected invariant never will.
    /// </summary>
    [Theory]
    [InlineData(PostgresErrorCodes.DeadlockDetected, true)]
    [InlineData(PostgresErrorCodes.SerializationFailure, true)]
    [InlineData(PostgresErrorCodes.LockNotAvailable, true)]
    [InlineData(PostgresErrorCodes.QueryCanceled, true)]
    [InlineData(PostgresLedger.IdleInTransactionSessionTimeout, true)]
    [InlineData(PostgresErrorCodes.AdminShutdown, true)]
    [InlineData(PostgresErrorCodes.TooManyConnections, true)]
    [InlineData(PostgresErrorCodes.CannotConnectNow, true)]
    [InlineData(PostgresErrorCodes.ConnectionFailure, true)]
    [InlineData(PostgresErrorCodes.InsufficientPrivilege, false)]
    [InlineData(PostgresErrorCodes.UndefinedTable, false)]
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, false)]
    [InlineData(PostgresErrorCodes.CheckViolation, false)]
    [InlineData("LDG05", false)]
    public void Server_errors_are_transient_only_if_the_same_request_can_pass_later(string sqlState, bool transient) =>
        Assert.Equal(transient, PostgresLedger.IsTransient(new PostgresException("test", "ERROR", "ERROR", sqlState)));

    [Fact]
    public void Client_side_failures_are_transient_only_when_caused_by_the_network_or_a_timeout()
    {
        Assert.True(PostgresLedger.IsTransient(new NpgsqlException("read failed", new IOException("connection reset"))));
        Assert.True(PostgresLedger.IsTransient(new NpgsqlException("connect failed", new SocketException())));
        Assert.True(PostgresLedger.IsTransient(new NpgsqlException("pool exhausted", new TimeoutException())));
        Assert.False(PostgresLedger.IsTransient(new NpgsqlException("protocol violation")));
    }

    [Theory]
    [InlineData("LDG01", true)]
    [InlineData("LDG05", true)]
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, true)]
    [InlineData(PostgresErrorCodes.CheckViolation, true)]
    [InlineData(PostgresErrorCodes.UniqueViolation, true)]
    [InlineData(PostgresErrorCodes.InsufficientPrivilege, false)]
    [InlineData(PostgresErrorCodes.DeadlockDetected, false)]
    public void Invariant_violations_are_the_schema_triggers_and_integrity_constraints(string sqlState, bool invariant) =>
        Assert.Equal(invariant, PostgresLedger.IsInvariantViolation(new PostgresException("test", "ERROR", "ERROR", sqlState)));
}
