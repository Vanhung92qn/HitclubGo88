using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Security;

/// <summary>How the ledger reports failures (found by adversarial review): never "not applied" when unsure.</summary>
public sealed class FailureSemanticsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A retry that waits behind another attempt still holding the same key must not look like "not applied":
    /// the other attempt may commit right after.
    /// </summary>
    [Fact]
    public async Task Retry_blocked_by_an_in_flight_attempt_with_the_same_key_reports_outcome_unknown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var command = LedgerCommand.Create(
            IdempotencyKey.From("issue:in-flight:0001"), TransactionKind.CoinIssue,
            [new Posting(issuance, -300), new Posting(player, 300)]);

        var reachedCommit = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        db.Ledger.FaultInjector = async (point, _, _) =>
        {
            if (point == LedgerFaultPoint.BeforeCommit)
            {
                reachedCommit.SetResult();
                await release.Task;
            }
        };
        var first = db.Ledger.PostAsync(command, Ct);
        await reachedCommit.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // Second attempt through a separate pool that gives up waiting after 1 s.
        var impatient = new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Options = "-c lock_timeout=1000" };
        await using (var impatientSource = NpgsqlDataSource.Create(impatient.ConnectionString))
        {
            var retry = TestDatabase.LedgerOver(impatientSource);
            var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => retry.PostAsync(command, Ct));
            // It only waited for the other attempt: no COMMIT of its own, and that attempt had not ended.
            Assert.Equal(UnknownOutcomeCause.KeyHeldByAnotherAttempt, error.Cause);
        }

        release.SetResult();
        Assert.Equal(PostingStatus.Applied, (await first).Status);
        db.Ledger.FaultInjector = null;
        Assert.Equal(PostingStatus.AlreadyApplied, (await db.Ledger.PostAsync(command, Ct)).Status);
        Assert.Equal(300, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    /// <summary>
    /// The same wait, given up on the CALLER'S token instead of lock_timeout (round-3 review). Npgsql reports that as
    /// OperationCanceledException, which the contract does not let a caller read as an answer about the key — and the
    /// attempt in flight may still commit — so the ledger must say "unknown", exactly as for lock_timeout.
    /// </summary>
    [Fact]
    public async Task Retry_cancelled_while_an_attempt_with_the_same_key_is_in_flight_reports_outcome_unknown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var command = LedgerCommand.Create(
            IdempotencyKey.From("issue:in-flight-cancel:0001"), TransactionKind.CoinIssue,
            [new Posting(issuance, -300), new Posting(player, 300)]);

        var reachedCommit = new TaskCompletionSource<int>();
        var release = new TaskCompletionSource();
        db.Ledger.FaultInjector = async (point, connection, _) =>
        {
            if (point == LedgerFaultPoint.BeforeCommit)
            {
                reachedCommit.SetResult(connection.ProcessID);
                await release.Task;
            }
        };
        var first = db.Ledger.PostAsync(command, Ct);
        var firstProcess = await reachedCommit.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var retry = TestDatabase.LedgerOver(db.App).PostAsync(command, patience.Token);
        // Cancel only once the retry is really waiting on the in-flight attempt's key.
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, firstProcess, 1, Ct));
        await patience.CancelAsync();

        var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => retry);
        Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
        Assert.Equal(UnknownOutcomeCause.KeyHeldByAnotherAttempt, error.Cause);

        release.SetResult();
        Assert.Equal(PostingStatus.Applied, (await first).Status);
        db.Ledger.FaultInjector = null;
        Assert.Equal(PostingStatus.AlreadyApplied, (await db.Ledger.PostAsync(command, Ct)).Status);
        Assert.Equal(300, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    /// <summary>
    /// Review P5.6 round 3, M3-4. The key is APPLIED — a committed transaction holds it — and the retry that goes to
    /// read what was applied is cancelled while it reads (the entries are behind a lock: a migration's, say). The
    /// ledger knows the key is applied, and says so. It used to give this the label of a wait for an attempt still in
    /// flight — "this call sent no COMMIT" — from which a caller that knows its own attempts may conclude "nothing of
    /// this key is applied": the one thing the ledger knew to be false.
    /// </summary>
    [Fact]
    public async Task Retry_cancelled_while_it_reads_what_another_attempt_applied_says_that_the_key_is_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var command = LedgerCommand.Create(
            IdempotencyKey.From("issue:applied-unread:0001"), TransactionKind.CoinIssue,
            [new Posting(issuance, -300), new Posting(player, 300)]);
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(command, Ct)).Status);

        await using var locker = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await locker.BeginTransactionAsync(Ct);
        await using (var lockEntries = new NpgsqlCommand("LOCK TABLE ledger.entry IN ACCESS EXCLUSIVE MODE", locker, held))
        {
            await lockEntries.ExecuteNonQueryAsync(Ct);
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var retry = TestDatabase.LedgerOver(db.App).PostAsync(command, patience.Token);
        // Cancelled only once the retry has found its key held by a committed transaction and waits to read its entries.
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, locker.ProcessID, 1, Ct));
        await patience.CancelAsync();

        var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => retry);
        Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
        Assert.Equal(UnknownOutcomeCause.KeyAppliedByAnotherAttempt, error.Cause);

        await held.RollbackAsync(Ct);
        Assert.Equal(PostingStatus.AlreadyApplied, (await db.Ledger.PostAsync(command, Ct)).Status);
        Assert.Equal(300, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    /// <summary>
    /// Review P5.6 round 4, M4-5: the same read, ended any OTHER way a database in trouble ends it — the role's
    /// lock_timeout (55P03), a statement_timeout (57014), the connection cut under it. The key is applied all the same,
    /// and the ledger has just learnt it: it says <see cref="UnknownOutcomeCause.KeyAppliedByAnotherAttempt"/>, as for
    /// the caller's token. Each of the three used to surface as <see cref="LedgerUnavailableException"/> — "was not
    /// applied: the database is unavailable" — for a key the call had found applied a statement earlier; the caller's
    /// token, the one way M3-4 covered, is the rare one.
    /// </summary>
    [Theory]
    [InlineData("lock_timeout")]
    [InlineData("statement_timeout")]
    [InlineData("terminated")]
    public async Task Retry_that_cannot_read_what_another_attempt_applied_says_that_the_key_is_applied_however_the_read_ended(string ending)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var command = LedgerCommand.Create(
            IdempotencyKey.From($"issue:applied-unread:{ending}"), TransactionKind.CoinIssue,
            [new Posting(issuance, -300), new Posting(player, 300)]);
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(command, Ct)).Status);

        await using var locker = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await locker.BeginTransactionAsync(Ct);
        await using (var lockEntries = new NpgsqlCommand("LOCK TABLE ledger.entry IN ACCESS EXCLUSIVE MODE", locker, held))
        {
            await lockEntries.ExecuteNonQueryAsync(Ct);
        }

        // The retry's own pool: one that gives up its wait for the entries after a second, by one timeout or the other —
        // or waits as the runtime role does (five seconds), and has its connection cut meanwhile.
        var settings = new NpgsqlConnectionStringBuilder(db.AppConnectionString);
        if (ending != "terminated")
        {
            settings.Options = $"-c {ending}=1000";
        }

        await using var source = NpgsqlDataSource.Create(settings.ConnectionString);
        var retry = TestDatabase.LedgerOver(source).PostAsync(command, Ct);
        if (ending == "terminated")
        {
            // Cut only once the retry has found its key held by a committed transaction and waits to read its entries.
            Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, locker.ProcessID, 1, Ct));
            await using var blocked = db.App.CreateCommand("SELECT s.pid FROM pg_stat_activity AS s WHERE $1 = ANY (pg_blocking_pids(s.pid))");
            blocked.Parameters.Add(new NpgsqlParameter { Value = locker.ProcessID });
            var reader = (int)(await blocked.ExecuteScalarAsync(Ct))!;
            // By the runtime role itself: a role may end its own sessions.
            Assert.True(await Backends.TerminateAsync(db.App, reader, Ct));
        }

        var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => retry);
        Assert.Equal(UnknownOutcomeCause.KeyAppliedByAnotherAttempt, error.Cause);
        var expected = ending switch
        {
            "lock_timeout" => PostgresErrorCodes.LockNotAvailable,
            "statement_timeout" => PostgresErrorCodes.QueryCanceled,
            _ => PostgresErrorCodes.AdminShutdown,
        };
        Assert.Equal(expected, Assert.IsType<PostgresException>(error.InnerException).SqlState);

        await held.RollbackAsync(Ct);
        Assert.Equal(PostingStatus.AlreadyApplied, (await db.Ledger.PostAsync(command, Ct)).Status);
        Assert.Equal(300, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    /// <summary>
    /// The third place the ledger says "unknown" without a COMMIT of its own (M3-4): the claim conflicted — which only
    /// a COMMITTED transaction makes it do — and that transaction is then not found. It cannot happen (nothing deletes
    /// a ledger transaction); the test makes it, through the ledger's seam, to pin what is said if it ever does: the
    /// key was applied by somebody — never "held, may roll back", and never "this call may have applied it".
    /// </summary>
    [Fact]
    public async Task A_conflict_whose_committed_holder_is_then_not_found_says_that_the_key_was_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var command = LedgerCommand.Create(
            IdempotencyKey.From("issue:holder-gone:0001"), TransactionKind.CoinIssue,
            [new Posting(issuance, -300), new Posting(player, 300)]);
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(command, Ct)).Status);

        var conflicts = 0;
        var retrying = TestDatabase.LedgerOver(db.App);
        retrying.KeyConflictInjector = async (_, cancellationToken) =>
        {
            Interlocked.Increment(ref conflicts);
            // As the owner, with the triggers and the foreign keys off: the row no session of the system can delete.
            await using var connection = await db.Admin.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var delete = new NpgsqlCommand("DELETE FROM ledger.transaction WHERE idempotency_key = $1", connection, transaction))
            {
                delete.Parameters.Add(new NpgsqlParameter { Value = command.Key.Value });
                Assert.Equal(1, await delete.ExecuteNonQueryAsync(cancellationToken));
            }

            await transaction.CommitAsync(cancellationToken);
        };

        var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => retrying.PostAsync(command, Ct));

        Assert.Equal(1, conflicts);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Equal(UnknownOutcomeCause.KeyAppliedByAnotherAttempt, error.Cause);
    }

    /// <summary>With several debits, the account that could not pay is named exactly, never guessed.</summary>
    [Fact]
    public async Task Insufficient_funds_names_the_debit_that_failed_when_there_are_several()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var rich = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var poor = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        var winner = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 3, Ct);
        await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From("issue:multi-debit:0001"), TransactionKind.CoinIssue,
            [new Posting(issuance, -1_000), new Posting(rich, 1_000)]), Ct);
        Assert.True(poor.Value > rich.Value, "the failing debit must be a LATER statement of the batch for this test to mean anything");

        var settle = LedgerCommand.Create(IdempotencyKey.From("settle:multi-debit:0001"), TransactionKind.Settle,
            [new Posting(rich, -100), new Posting(poor, -100), new Posting(winner, 200)]);
        var error = await Assert.ThrowsAsync<InsufficientFundsException>(() => db.Ledger.PostAsync(settle, Ct));

        Assert.Equal(poor, error.Account);
        Assert.Equal(1_000, await db.Ledger.GetBalanceAsync(rich, Ct));
    }

    [Fact]
    public void Scram_verifier_has_the_postgresql_storage_format_and_never_contains_the_password()
    {
        var verifier = RuntimeRolePassword.ScramSha256Verifier("s3cret-Password_1", new byte[16]);

        Assert.Matches(@"^SCRAM-SHA-256\$4096:[A-Za-z0-9+/=]+\$[A-Za-z0-9+/=]+:[A-Za-z0-9+/=]+$", verifier);
        Assert.DoesNotContain("s3cret", verifier, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => RuntimeRolePassword.ScramSha256Verifier("has space"));
    }

    /// <summary>
    /// A failing ALTER ROLE quotes the statement it ran — verifier included — in the error's Where field (round-2
    /// review). The error that comes out must carry none of it.
    /// </summary>
    [Fact]
    public async Task A_failed_password_change_does_not_carry_the_verifier_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var error = await Record.ExceptionAsync(() => RuntimeRolePassword.SetAsync(db.Admin, "Some-Password-123", "no_such_role", Ct));

        Assert.NotNull(error);
        var text = new System.Text.StringBuilder();
        for (var e = error; e is not null; e = e.InnerException)
        {
            text.AppendLine(e.ToString());
            if (e is PostgresException pg)
            {
                text.AppendLine(pg.Where).AppendLine(pg.InternalQuery).AppendLine(pg.Detail).AppendLine(pg.Hint);
            }
        }

        Assert.Contains(PostgresErrorCodes.UndefinedObject, text.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("SCRAM-SHA-256$", text.ToString(), StringComparison.Ordinal);
        // The C# layer on its own: the server-side guard below already keeps the text clean, so only the shape of the
        // exception shows whether this layer still strips (a cancellation would wrap the server error, Where included).
        Assert.IsType<InvalidOperationException>(error);
        Assert.Null(error.InnerException);
    }

    /// <summary>
    /// The server side of the same guard (round-3 review): csvlog and jsonlog write an error's CONTEXT whatever
    /// log_error_verbosity says, and Where reaches every client — so the DO block itself must raise an error that no
    /// longer quotes the ALTER ROLE statement. Run on its own, without the C# stripping.
    /// </summary>
    [Fact]
    public async Task A_failed_alter_role_raises_an_error_that_does_not_quote_the_verifier()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const string marker = "SCRAM-SHA-256$4096:MARKER";
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var stash = new NpgsqlCommand(
            "SELECT set_config('platform.app_role_verifier', $1, true), set_config('platform.app_role_name', 'no_such_role', true)",
            connection,
            transaction))
        {
            stash.Parameters.Add(new NpgsqlParameter { Value = marker + "$AAAA:BBBB" });
            await stash.ExecuteNonQueryAsync(Ct);
        }

        await using var alter = new NpgsqlCommand(RuntimeRolePassword.AlterRoleSql, connection, transaction);
        var error = await Assert.ThrowsAsync<PostgresException>(() => alter.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.UndefinedObject, error.SqlState);
        Assert.DoesNotContain(
            marker,
            string.Join('|', error.Where, error.InternalQuery, error.Detail, error.Hint, error.MessageText, error.ToString()),
            StringComparison.Ordinal);
    }
}
