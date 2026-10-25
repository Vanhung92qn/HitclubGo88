using System.Diagnostics;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// Crashes in the middle of a posting (P1 verify table, row 5): at every <see cref="LedgerFaultPoint"/> nothing partial
/// is ever committed, and resending the SAME key applies the movement exactly once — including when the ledger could
/// not know whether its COMMIT happened.
/// </summary>
public sealed class CrashInjectionTests(PostgresFixture fixture)
{
    private const long Opening = 1_000;
    private const long Moved = 300;

    /// <summary>Settings PostgreSQL only lets a superuser pin to a role; see <see cref="SlowCommitsAndLogEveryStatementAsync"/>.</summary>
    private static readonly string[] SlowCommitSettings =
        ["commit_delay = 100000", "commit_siblings = 0", "log_min_duration_statement = 0"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Every fault point the ledger declares: a point added later is covered without touching this file.</summary>
    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task An_exception_at_any_fault_point_applies_nothing_and_the_same_key_then_applies_exactly_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (alice, bob) = await FundedPairAsync(db);
        var command = Commands.Transfer("transfer:crash:throw", alice, bob, Moved);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var injected = new InvalidOperationException($"Injected fault at {point}.");
        var fault = new OneShotFault(point, (_, _) => Task.FromException(injected));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.Ledger.PostAsync(command, Ct));

        // The very same exception: not swallowed, not wrapped, not turned into a success by a hidden retry.
        Assert.Same(injected, error);
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        await AssertTheSameKeyAppliesExactlyOnceAsync(db, db.Ledger, command, before, alice, bob);
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_session_killed_at_any_fault_point_applies_nothing_and_the_same_key_then_applies_exactly_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (alice, bob) = await FundedPairAsync(db);
        var command = Commands.Transfer("transfer:crash:kill", alice, bob, Moved);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) =>
            terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Record.ExceptionAsync(() => db.Ledger.PostAsync(command, Ct));

        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        Assert.True(terminated, "The session was still alive after pg_terminate_backend.");
        // A terminated backend answers the next message with FATAL 57P01 and closes. Before COMMIT that answer is
        // certain — nothing can have committed — and transient: "unavailable, retry with the same key". AT the COMMIT
        // it is not certain — PostgreSQL can send the same FATAL right after the commit became durable (next test) —
        // so the only truthful answer there is "unknown".
        if (point == LedgerFaultPoint.BeforeCommit)
        {
            var unknown = Assert.IsType<LedgerOutcomeUnknownException>(error);
            Assert.Equal(command.Key, unknown.Key);
            Assert.Equal(UnknownOutcomeCause.CommitUnanswered, unknown.Cause);
        }
        else
        {
            var unavailable = Assert.IsType<LedgerUnavailableException>(error);
            Assert.Equal(command.Key, unavailable.Key);
            if (await ServerRunsOnWindowsAsync(db))
            {
                // A server on Windows (a developer's local cluster — production and CI are Linux) cuts the connection of a
                // terminated backend without the FATAL: the client sees a broken connection, the same class of failure.
                Assert.IsNotType<PostgresException>(Assert.IsType<NpgsqlException>(unavailable.InnerException, exactMatch: false));
            }
            else
            {
                Assert.Equal(PostgresErrorCodes.AdminShutdown, Assert.IsType<PostgresException>(unavailable.InnerException).SqlState);
            }
        }

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        await AssertTheSameKeyAppliesExactlyOnceAsync(db, db.Ledger, command, before, alice, bob);
    }

    /// <summary>
    /// The case that makes "unknown" necessary: the session is terminated while its COMMIT is becoming durable. The
    /// transaction commits, yet the client receives FATAL 57P01 right after the CommandComplete — reported as an error,
    /// it would invite a second movement under a new key.
    /// </summary>
    /// <remarks>
    /// The termination is aimed 20 ms into the COMMIT, inside its 100 ms commit_delay. No wait event marks that delay
    /// (PostgreSQL 18), so on a loaded machine the deferred checks before it can outlast the 20 ms — the termination then
    /// lands before the commit record and the transaction rolls back — or the COMMIT can end before the probe sees it. Both
    /// were seen on CI (four red runs, NHAT-KY). Each try is checked for what really happened; a try that did not
    /// terminate a commit becoming durable is made again, on a fresh database, up to <see cref="CommitTries"/> times.
    /// </remarks>
    [Fact]
    public async Task A_session_terminated_while_its_commit_becomes_durable_is_unknown_and_the_same_key_reports_it_applied()
    {
        var tries = new List<CommitInterleaving>();
        while (tries.Count < CommitTries)
        {
            await using var db = await fixture.CreateDatabaseAsync();
            var interleaving = await TerminateDuringCommitAndCheckAsync(db);
            if (interleaving == CommitInterleaving.CommittedThenTerminated)
            {
                return;
            }

            tries.Add(interleaving);
        }

        Assert.Fail($"No commit was terminated while becoming durable in {CommitTries} tries: {string.Join(", ", tries)}.");
    }

    private const int CommitTries = 5;

    private enum CommitInterleaving
    {
        /// <summary>The case under test: committed, then the client got FATAL.</summary>
        CommittedThenTerminated,

        /// <summary>Terminated before its commit record: rolled back.</summary>
        TerminatedBeforeCommit,

        /// <summary>Never caught inside its COMMIT, or terminated only after it had answered.</summary>
        Missed,
    }

    /// <summary>One try: a transfer whose session is terminated inside its COMMIT, checked for the way it really went.</summary>
    private static async Task<CommitInterleaving> TerminateDuringCommitAndCheckAsync(TestDatabase db)
    {
        var (alice, bob) = await FundedPairAsync(db);
        var command = Commands.Transfer("transfer:crash:commit-terminated", alice, bob, Moved);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        await SlowCommitsAndLogEveryStatementAsync(db);
        // A data source of its own: the settings above apply to sessions opened from now on.
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder => builder.Pooling = false);
        var ledger = RuntimeLedger.Create(dataSource);
        Task<bool>? termination = null;
        var fault = new OneShotFault(LedgerFaultPoint.BeforeCommit, (connection, ct) =>
        {
            var processId = connection.ProcessID;
            termination = Task.Run(() => TerminateDuringCommitAsync(db, processId, ct), ct);
            return Task.CompletedTask;
        });
        ledger.FaultInjector = fault.InjectAsync;

        var error = await Record.ExceptionAsync(() => ledger.PostAsync(command, Ct));

        Assert.NotNull(termination);
        var terminated = await termination;
        var afterCrash = await LedgerProbe.SnapshotAsync(db, Ct);
        var committed = afterCrash.Counts == (before.Transactions + 1, before.Entries + 2, before.OutboxMessages + 1);
        if (!terminated || error is null)
        {
            // Nothing interrupted it: the transfer went through as any other.
            Assert.Null(error);
            Assert.True(committed, "A transfer that met no termination did not commit.");
            return CommitInterleaving.Missed;
        }

        // Whichever side of the commit record the termination landed on, the client cannot know: anything but "unknown"
        // would be a lie.
        Assert.Equal(command.Key, Assert.IsType<LedgerOutcomeUnknownException>(error).Key);
        if (!committed)
        {
            Assert.Equal(before.Counts, afterCrash.Counts);
        }

        var retry = await ledger.PostAsync(command, Ct);

        // Committed: the same key reports it applied and moves nothing more. Rolled back: the same key applies it, once.
        Assert.Equal(committed ? PostingStatus.AlreadyApplied : PostingStatus.Applied, retry.Status);
        Assert.Equal(ExpectedEntries(alice, bob), retry.Entries);
        var afterRetry = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal(Opening - Moved, afterRetry.BalanceOf(alice));
        if (committed)
        {
            LedgerProbe.AssertUnchanged(afterCrash, afterRetry);
        }

        await LedgerProbe.AssertReconciledAsync(db, before.Transactions + 1, Ct);
        return committed ? CommitInterleaving.CommittedThenTerminated : CommitInterleaving.TerminatedBeforeCommit;
    }

    [Fact]
    public async Task A_commit_cut_off_before_it_reaches_the_server_is_unknown_and_the_same_key_then_applies_exactly_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (alice, bob) = await FundedPairAsync(db);
        await using var proxy = await SeverableTcpProxy.StartAsync(db.AppConnectionString, Ct);
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder =>
        {
            proxy.Route(builder);
            builder.Pooling = false;
        });
        var ledger = RuntimeLedger.Create(dataSource);
        var command = Commands.Transfer("transfer:crash:commit-lost", alice, bob, Moved);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var linksWhenCut = -1;
        var fault = new OneShotFault(LedgerFaultPoint.BeforeCommit, (_, _) =>
        {
            linksWhenCut = proxy.OpenLinks;
            proxy.SeverNow();
            return Task.CompletedTask;
        });
        ledger.FaultInjector = fault.InjectAsync;

        var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => ledger.PostAsync(command, Ct));

        Assert.Equal(1, linksWhenCut);
        Assert.Equal(command.Key, error.Key);
        Assert.Equal(UnknownOutcomeCause.CommitUnanswered, error.Cause);
        // No reply at all reached the client: the failure is the connection, not an answer from the server.
        Assert.IsNotType<PostgresException>(error.InnerException);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        await AssertTheSameKeyAppliesExactlyOnceAsync(db, ledger, command, before, alice, bob);
    }

    [Fact]
    public async Task A_commit_whose_reply_is_lost_is_unknown_and_the_same_key_then_reports_it_already_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (alice, bob) = await FundedPairAsync(db);
        await using var proxy = await SeverableTcpProxy.StartAsync(db.AppConnectionString, Ct);
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder =>
        {
            proxy.Route(builder);
            builder.Pooling = false;
        });
        var ledger = RuntimeLedger.Create(dataSource);
        var command = Commands.Transfer("transfer:crash:reply-lost", alice, bob, Moved);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var linksWhenArmed = -1;
        var fault = new OneShotFault(LedgerFaultPoint.BeforeCommit, (_, _) =>
        {
            linksWhenArmed = proxy.OpenLinks;
            proxy.SeverOnNextReply();
            return Task.CompletedTask;
        });
        ledger.FaultInjector = fault.InjectAsync;

        var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => ledger.PostAsync(command, Ct));

        Assert.Equal(1, linksWhenArmed);
        Assert.Equal(command.Key, error.Key);
        Assert.Equal(UnknownOutcomeCause.CommitUnanswered, error.Cause);
        Assert.IsNotType<PostgresException>(error.InnerException);
        var afterCut = await LedgerProbe.SnapshotAsync(db, Ct);
        // The server committed; only its answer was lost.
        Assert.Equal((before.Transactions + 1, before.Entries + 2, before.OutboxMessages + 1), afterCut.Counts);
        Assert.Equal(Opening - Moved, afterCut.BalanceOf(alice));
        Assert.Equal(Moved, afterCut.BalanceOf(bob));

        var retry = await ledger.PostAsync(command, Ct);

        Assert.Equal(PostingStatus.AlreadyApplied, retry.Status);
        Assert.Equal(ExpectedEntries(alice, bob), retry.Entries);
        LedgerProbe.AssertUnchanged(afterCut, await LedgerProbe.SnapshotAsync(db, Ct));
        await LedgerProbe.AssertReconciledAsync(db, before.Transactions + 1, Ct);
    }

    /// <summary>
    /// Amounts that depend on balances are recomputed by the retry from what is committed THEN, never replayed from the
    /// attempt that crashed (CLAUDE.md 3.2 #11: decisions read balances inside the transaction, under lock).
    /// </summary>
    [Fact]
    public async Task A_computed_posting_that_crashed_is_recomputed_on_retry_from_the_balances_committed_since()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var winner = await Accounts.PlayerAsync(db, 1, 0, Ct);
        var loser = await Accounts.PlayerAsync(db, 2, 60, Ct);
        var key = IdempotencyKey.From("settle:crash:round-7");
        var seen = new List<long>();
        IEnumerable<Posting> LoserOwes100(IReadOnlyDictionary<AccountId, long> balances)
        {
            seen.Add(balances[loser]);
            var paid = Math.Min(100, balances[loser]);
            return [new Posting(loser, -paid), new Posting(winner, paid)];
        }

        var fault = new OneShotFault(
            LedgerFaultPoint.AfterEntriesInserted,
            (_, _) => Task.FromException(new InvalidOperationException("Injected fault.")));
        db.Ledger.FaultInjector = fault.InjectAsync;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Ledger.PostComputedAsync(
            key, TransactionKind.Settle, new LedgerReference(1, 7), "round 7: loser owes 100", [winner, loser], LoserOwes100, Ct));
        await db.Ledger.PostAsync(Commands.Issue("issue:crash:top-up", issuance, loser, 20), Ct);

        var retry = await db.Ledger.PostComputedAsync(
            key, TransactionKind.Settle, new LedgerReference(1, 7), "round 7: loser owes 100", [winner, loser], LoserOwes100, Ct);

        Assert.Equal(PostingStatus.Applied, retry.Status);
        long[] loserBalancesSeen = [60, 80];
        Assert.Equal(loserBalancesSeen, seen);
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(loser, Ct));
        Assert.Equal(80, await db.Ledger.GetBalanceAsync(winner, Ct));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 3, Ct);
    }

    private static async Task<(AccountId Alice, AccountId Bob)> FundedPairAsync(TestDatabase db) =>
        (await Accounts.PlayerAsync(db, 1, Opening, Ct), await Accounts.PlayerAsync(db, 2, 0, Ct));

    private static AppliedEntry[] ExpectedEntries(AccountId alice, AccountId bob) =>
        Commands.Sorted(new AppliedEntry(alice, -Moved, Opening - Moved), new AppliedEntry(bob, Moved, Moved));

    /// <summary>Whether the SERVER — not this test process — runs on Windows (<c>version()</c>: "… on x86_64-windows, …").</summary>
    private static async Task<bool> ServerRunsOnWindowsAsync(TestDatabase db) =>
        (await db.ScalarAsync<string>("SELECT version()")).Contains("-windows", StringComparison.OrdinalIgnoreCase);

    private static async Task AssertTheSameKeyAppliesExactlyOnceAsync(
        TestDatabase db,
        PostgresLedger ledger,
        LedgerCommand command,
        LedgerSnapshot before,
        AccountId alice,
        AccountId bob)
    {
        var retry = await ledger.PostAsync(command, Ct);
        var again = await ledger.PostAsync(command, Ct);

        Assert.Equal(PostingStatus.Applied, retry.Status);
        Assert.Equal(PostingStatus.AlreadyApplied, again.Status);
        Assert.Equal(retry.TransactionId, again.TransactionId);
        Assert.Equal(ExpectedEntries(alice, bob), retry.Entries);
        Assert.Equal(retry.Entries, again.Entries);
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 2, before.OutboxMessages + 1), after.Counts);
        Assert.Equal(Opening - Moved, after.BalanceOf(alice));
        Assert.Equal(Moved, after.BalanceOf(bob));
        await LedgerProbe.AssertReconciledAsync(db, before.Transactions + 1, Ct);
    }

    /// <summary>
    /// Production conditions, pinned to the runtime role in THIS test's database only (the owner sets them: they are
    /// superuser-only). log_min_duration_statement — 500 ms in deploy/compose.yml, reached by any slow COMMIT — at 0
    /// makes every COMMIT followed by a duration LOG line, which is where PostgreSQL acts on a pending termination,
    /// AFTER the CommandComplete is queued. commit_delay (100 ms; commit_siblings 0 so it always applies) holds the
    /// backend inside the commit's critical section, interrupts held off, where a slow fsync would hold it in production.
    /// </summary>
    private static async Task SlowCommitsAndLogEveryStatementAsync(TestDatabase db)
    {
        var database = await db.ScalarAsync<string>("SELECT current_database()");
        foreach (var setting in SlowCommitSettings)
        {
            await using var alter = db.Admin.CreateCommand($"ALTER ROLE platform_app IN DATABASE \"{database}\" SET {setting}");
            await alter.ExecuteNonQueryAsync(Ct);
        }
    }

    /// <summary>
    /// Waits until the backend has been inside its COMMIT for 20 ms — past the deferred checks (well under a
    /// millisecond), inside the 100 ms commit delay — then terminates it.
    /// </summary>
    private static async Task<bool> TerminateDuringCommitAsync(TestDatabase db, int processId, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        TimeSpan? committingSince = null;
        while (watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            await using (var probe = db.Admin.CreateCommand(
                "SELECT s.state = 'active' AND s.query = 'COMMIT' FROM pg_stat_activity AS s WHERE s.pid = $1"))
            {
                probe.Parameters.Add(new NpgsqlParameter { Value = processId });
                if (await probe.ExecuteScalarAsync(cancellationToken) is true)
                {
                    committingSince ??= watch.Elapsed;
                }
            }

            if (committingSince is { } since && watch.Elapsed - since >= TimeSpan.FromMilliseconds(20))
            {
                return await Backends.TerminateAsync(db.Admin, processId, cancellationToken);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(2), cancellationToken);
        }

        return false;
    }
}
