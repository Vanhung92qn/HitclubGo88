using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// <see cref="PostgresLedger.PostWithinAsync"/>: the caller's own rows, the accounts it opens and the postings are ONE
/// database transaction — all commit or none do, whatever point a crash hits — and the work runs only for a new key.
/// The scenario is a sign-up: a business row, two player accounts, and coins granted to one of them.
/// </summary>
public sealed class PostWithinTests(PostgresFixture fixture)
{
    private const long PlayerId = 501;
    private const long Granted = 1_000;
    private const string Intent = "sign-up grant";

    private static readonly IdempotencyKey Key = IdempotencyKey.From("signup:player-501");
    private static readonly LedgerReference Reference = new(Kind: 1, Id: PlayerId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Every fault point the ledger declares: a point added later is covered without touching this file.</summary>
    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task The_work_rows_the_accounts_it_opens_and_the_postings_commit_together()
    {
        await using var db = await CreateDatabaseAsync();
        var work = new SignupWork();

        var result = await PostAsync(db.Ledger, work);

        Assert.Equal(PostingStatus.Applied, result.Status);
        Assert.Equal(1, work.Runs);
        Assert.Equal(1, await SignupRowsAsync(db));
        Assert.Equal(2, await PlayerAccountsAsync(db));
        var main = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, PlayerId, Ct);
        Assert.Equal(Granted, await db.Ledger.GetBalanceAsync(main, Ct));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    [Fact]
    public async Task An_exception_from_the_work_rolls_back_its_rows_its_accounts_and_the_claim_and_reaches_the_caller_unchanged()
    {
        await using var db = await CreateDatabaseAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var rejected = new InvalidOperationException("Rejected by the business rule, after writing.");
        var work = new SignupWork { ThrowAfterWriting = rejected };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PostAsync(db.Ledger, work));

        // The very same exception: not wrapped, not classified as a ledger outcome.
        Assert.Same(rejected, error);
        Assert.Equal(1, work.Runs);
        Assert.Equal(0, await SignupRowsAsync(db));
        Assert.Equal(0, await PlayerAccountsAsync(db));
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));

        // The claim rolled back too: the same key is free.
        var retry = await PostAsync(db.Ledger, new SignupWork());
        Assert.Equal(PostingStatus.Applied, retry.Status);
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    [Fact]
    public async Task The_work_never_runs_for_a_key_already_applied_and_a_different_intent_is_a_conflict()
    {
        await using var db = await CreateDatabaseAsync();
        var work = new SignupWork();
        var applied = await PostAsync(db.Ledger, work);

        var again = await PostAsync(db.Ledger, work);
        var conflict = await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            db.Ledger.PostWithinAsync(Key, TransactionKind.CoinIssue, Reference, "another intent", work.RunAsync, Ct));

        Assert.Equal(PostingStatus.AlreadyApplied, again.Status);
        Assert.Equal(applied.TransactionId, again.TransactionId);
        Assert.Equal(applied.Entries, again.Entries);
        Assert.Equal(applied.TransactionId, conflict.AppliedTransactionId);
        Assert.Equal(1, work.Runs);
        Assert.Equal(1, await SignupRowsAsync(db));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task An_exception_at_any_fault_point_rolls_back_the_work_and_the_same_key_then_applies_it_exactly_once(LedgerFaultPoint point)
    {
        await using var db = await CreateDatabaseAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var injected = new InvalidOperationException($"Injected fault at {point}.");
        var fault = new OneShotFault(point, (_, _) => Task.FromException(injected));
        db.Ledger.FaultInjector = fault.InjectAsync;
        var work = new SignupWork();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PostAsync(db.Ledger, work));

        Assert.Same(injected, error);
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        await AssertNothingCommittedAsync(db, before);
        await AssertTheSameKeyAppliesExactlyOnceAsync(db, work, runsBefore: work.Runs);
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_session_killed_at_any_fault_point_rolls_back_the_work_and_the_same_key_then_applies_it_exactly_once(LedgerFaultPoint point)
    {
        await using var db = await CreateDatabaseAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) =>
            terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;
        var work = new SignupWork();

        var error = await Record.ExceptionAsync(() => PostAsync(db.Ledger, work));

        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        Assert.True(terminated, "The session was still alive after pg_terminate_backend.");
        // Same classification as a posting without work (CrashInjectionTests): certain before the COMMIT, unknown at it.
        if (point == LedgerFaultPoint.BeforeCommit)
        {
            Assert.Equal(Key, Assert.IsType<LedgerOutcomeUnknownException>(error).Key);
        }
        else
        {
            Assert.Equal(Key, Assert.IsType<LedgerUnavailableException>(error).Key);
        }

        await AssertNothingCommittedAsync(db, before);
        await AssertTheSameKeyAppliesExactlyOnceAsync(db, work, runsBefore: work.Runs);
    }

    [Fact]
    public async Task A_deadlock_inside_the_work_retries_the_whole_transaction_in_a_new_one()
    {
        await using var db = await CreateDatabaseAsync();
        // Thrown AFTER the work wrote its row: if the retry reused the first transaction, the row would collide.
        var work = new SignupWork
        {
            ThrowAfterWriting = new PostgresException("Injected deadlock.", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected),
        };

        var result = await PostAsync(db.Ledger, work);

        Assert.Equal(PostingStatus.Applied, result.Status);
        Assert.Equal(2, work.Runs);
        Assert.Equal(1, await SignupRowsAsync(db));
        Assert.Equal(2, await PlayerAccountsAsync(db));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    [Fact]
    public async Task Postings_the_work_returns_are_validated_and_a_rejected_set_rolls_back_the_work()
    {
        await using var db = await CreateDatabaseAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var work = new SignupWork { Unbalanced = true };

        await Assert.ThrowsAsync<ArgumentException>(() => PostAsync(db.Ledger, work));

        await AssertNothingCommittedAsync(db, before);
    }

    [Fact]
    public async Task A_commit_whose_reply_is_lost_is_unknown_and_the_same_key_then_finds_it_applied_without_running_the_work()
    {
        await using var db = await CreateDatabaseAsync();
        await using var proxy = await SeverableTcpProxy.StartAsync(db.AppConnectionString, Ct);
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder =>
        {
            proxy.Route(builder);
            builder.Pooling = false;
        });
        var ledger = RuntimeLedger.Create(dataSource);
        var fault = new OneShotFault(LedgerFaultPoint.BeforeCommit, (_, _) =>
        {
            proxy.SeverOnNextReply();
            return Task.CompletedTask;
        });
        ledger.FaultInjector = fault.InjectAsync;
        var work = new SignupWork();

        var error = await Assert.ThrowsAsync<LedgerOutcomeUnknownException>(() => PostAsync(ledger, work));

        Assert.Equal(Key, error.Key);
        Assert.IsNotType<PostgresException>(error.InnerException);
        // The server committed — the row, the accounts, the grant; only its answer was lost.
        Assert.Equal(1, await SignupRowsAsync(db));
        Assert.Equal(2, await PlayerAccountsAsync(db));

        // The case the same-key retry exists for (review round 1: no test reached it through the work).
        var retry = await PostAsync(ledger, work);

        Assert.Equal(PostingStatus.AlreadyApplied, retry.Status);
        Assert.Equal(1, work.Runs);
        Assert.Equal(1, await SignupRowsAsync(db));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    [Fact]
    public async Task A_constraint_of_the_callers_own_table_reaches_the_caller_unchanged_not_as_a_ledger_invariant()
    {
        await using var db = await CreateDatabaseAsync();
        await using (var taken = db.Admin.CreateCommand($"INSERT INTO public.signup (player_id, name) VALUES ({PlayerId}, 'taken')"))
        {
            await taken.ExecuteNonQueryAsync(Ct);
        }

        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        // Labelled "Ledger invariant ... rejected" before review round 1: alerts pointed at the ledger.
        var error = await Assert.ThrowsAsync<PostgresException>(() => PostAsync(db.Ledger, new SignupWork()));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal("signup_pkey", error.ConstraintName);
        Assert.Equal(0, await PlayerAccountsAsync(db));
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Fact]
    public async Task A_key_applied_by_a_computed_posting_is_a_conflict_for_work_even_under_the_same_intent_text()
    {
        await using var db = await CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var other = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, PlayerId + 1, Ct);
        await db.Ledger.PostComputedAsync(
            Key, TransactionKind.CoinIssue, Reference, Intent, [issuance, other], _ => [new Posting(issuance, -5), new Posting(other, 5)], Ct);
        var work = new SignupWork();

        // Read as "already applied", the work would be skipped and its caller told its row exists.
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => PostAsync(db.Ledger, work));

        Assert.Equal(0, work.Runs);
        Assert.Equal(0, await SignupRowsAsync(db));
    }

    [Fact]
    public async Task Finding_an_existing_account_never_waits_for_a_posting_in_flight_on_it()
    {
        await using var db = await CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        // Another sign-up's grant, applied but not committed: a new version of the coin_issuance row, in flight.
        await using var inFlight = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await inFlight.BeginTransactionAsync(Ct);
        await using (var update = new NpgsqlCommand($"UPDATE ledger.account SET balance = balance WHERE id = {issuance.Value}", inFlight, transaction))
        {
            await update.ExecuteNonQueryAsync(Ct);
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(TimeSpan.FromSeconds(3));

        // An INSERT ... ON CONFLICT first queued here until that transaction ended (review round 1).
        var found = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, patience.Token);

        Assert.Equal(issuance, found);
    }

    [Fact]
    public async Task A_ledger_rejection_met_inside_the_work_stays_a_ledger_invariant()
    {
        await using var db = await CreateDatabaseAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        // An owned kind without an owner: ck_account_owner_matches_kind, the ledger's own constraint — not the caller's.
        var error = await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => db.Ledger.PostWithinAsync(
            Key, TransactionKind.CoinIssue, Reference, Intent,
            async (context, ct) =>
            {
                await context.EnsureAccountAsync(AccountKind.PlayerMain, null, ct);
                return [];
            },
            Ct));

        Assert.Contains("ck_account_owner_matches_kind", error.Message, StringComparison.Ordinal);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Fact]
    public async Task A_lock_timeout_inside_the_work_is_unavailable_retry_with_the_same_key()
    {
        await using var db = await CreateDatabaseAsync();
        // Another transaction writes the same business row and holds it: the work's INSERT waits on it until the
        // runtime role's lock_timeout (5 s, V002) — a transient failure, never the caller's "rejected".
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"INSERT INTO public.signup (player_id, name) VALUES ({PlayerId}, 'held')", holder, transaction))
        {
            await hold.ExecuteNonQueryAsync(Ct);
        }

        // Its own lock_timeout, short: the test neither leans on the role's default nor waits 5 s for it.
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder => builder.Options = "-c lock_timeout=300");
        var ledger = RuntimeLedger.Create(dataSource);

        var error = await Assert.ThrowsAsync<LedgerUnavailableException>(() => PostAsync(ledger, new SignupWork()));

        Assert.Equal(Key, error.Key);
        Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    [Fact]
    public async Task An_account_opened_meanwhile_by_another_transaction_is_found_once_that_one_commits()
    {
        await using var db = await CreateDatabaseAsync();
        const long Owner = 777;
        await using var other = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        long opened;
        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, asset)
            SELECT k.code, k.allow_negative, k.singleton, {Owner}, 1 FROM ledger.account_kind AS k WHERE k.code = {(short)AccountKind.PlayerMain}
            RETURNING id
            """,
            other,
            transaction))
        {
            opened = (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        // Not visible yet, so the lookup finds nothing and the INSERT ... ON CONFLICT waits on the uncommitted row.
        var ensuring = db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, Owner, Ct);
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, other.ProcessID, 1, Ct));
        await transaction.CommitAsync(Ct);

        Assert.Equal(new AccountId(opened), await ensuring);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task Account_lookups_find_their_row_through_the_unique_index(bool balance, bool owned)
    {
        await using var db = await CreateDatabaseAsync();
        var column = balance ? PostgresLedger.AccountColumn.Balance : PostgresLedger.AccountColumn.Id;
        long? owner = owned ? PlayerId : null;
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        // No sequential scan allowed: a predicate the index cannot serve shows up as a Filter, or as no index at all.
        await using (var noScan = new NpgsqlCommand("SET enable_seqscan = off", connection))
        {
            await noScan.ExecuteNonQueryAsync(Ct);
        }

        await using var explain = new NpgsqlCommand("EXPLAIN (FORMAT JSON) " + PostgresLedger.AccountLookupSql(column, owner), connection);
        PostgresLedger.AddAccountLookupParameters(explain, owned ? AccountKind.PlayerMain : AccountKind.CoinIssuance, owner);
        var plan = (string)(await explain.ExecuteScalarAsync(Ct))!;

        // owner_id IS NOT DISTINCT FROM $2 was never an index condition: every lookup read all accounts of the kind.
        var indexConditions = System.Text.RegularExpressions.Regex.Matches(plan, "\"Index Cond\": \"([^\"]*)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains(indexConditions, c => c.Contains("owner_id", StringComparison.Ordinal));
        Assert.DoesNotMatch("\"Filter\": \"[^\"]*owner_id", plan);
    }

    [Theory]
    [InlineData("LDG01", null, true)]                 // the ledger's own trigger (RAISE carries no schema)
    [InlineData("23514", "ledger", true)]             // a ledger table's constraint
    [InlineData("23505", "outbox", true)]             // an outbox table's constraint
    [InlineData("23505", "identity", false)]          // the caller's own table
    [InlineData("23503", null, false)]                // entry_prepare's RAISE: the documented gap
    public void The_ledgers_own_rejections_are_told_from_the_callers(string sqlState, string? schema, bool ledgerOwn)
    {
        var error = new PostgresException("Injected.", "ERROR", "ERROR", sqlState, schemaName: schema);

        Assert.Equal(ledgerOwn, PostgresLedger.IsLedgerOwn(error));
    }

    [Fact]
    public async Task The_context_cannot_be_used_once_the_work_has_returned()
    {
        await using var db = await CreateDatabaseAsync();
        var work = new SignupWork();
        await PostAsync(db.Ledger, work);

        var kept = Assert.IsType<LedgerTransactionContext>(work.LastContext);

        Assert.Throws<ObjectDisposedException>(() => kept.CreateCommand("SELECT 1"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => kept.EnsureAccountAsync(AccountKind.PlayerMain, 502, Ct));
    }

    private static Task<PostingResult> PostAsync(PostgresLedger ledger, SignupWork work) =>
        ledger.PostWithinAsync(Key, TransactionKind.CoinIssue, Reference, Intent, work.RunAsync, Ct);

    /// <summary>A migrated database plus a business table of the test's own, writable by the runtime role.</summary>
    private async Task<TestDatabase> CreateDatabaseAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var command = db.Admin.CreateCommand(
            """
            CREATE TABLE public.signup (player_id bigint PRIMARY KEY, name text NOT NULL);
            GRANT SELECT, INSERT ON public.signup TO platform_app;
            """);
        await command.ExecuteNonQueryAsync(Ct);
        return db;
    }

    private static async Task AssertNothingCommittedAsync(TestDatabase db, LedgerSnapshot before)
    {
        Assert.Equal(0, await SignupRowsAsync(db));
        Assert.Equal(0, await PlayerAccountsAsync(db));
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    private static async Task AssertTheSameKeyAppliesExactlyOnceAsync(TestDatabase db, SignupWork work, int runsBefore)
    {
        db.Ledger.FaultInjector = null;

        var retry = await PostAsync(db.Ledger, work);
        var again = await PostAsync(db.Ledger, work);

        Assert.Equal(PostingStatus.Applied, retry.Status);
        Assert.Equal(PostingStatus.AlreadyApplied, again.Status);
        Assert.Equal(runsBefore + 1, work.Runs);
        Assert.Equal(1, await SignupRowsAsync(db));
        Assert.Equal(2, await PlayerAccountsAsync(db));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 1, Ct);
    }

    private static Task<long> SignupRowsAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT count(*) FROM public.signup");

    private static Task<long> PlayerAccountsAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind IN (1, 2) AND owner_id = {PlayerId}");

    /// <summary>The caller's work: a business row, the player's two accounts, and the grant.</summary>
    private sealed class SignupWork
    {
        private int _runs;

        /// <summary>Thrown on the FIRST run only, after the row and the accounts were written.</summary>
        public Exception? ThrowAfterWriting { get; init; }

        public bool Unbalanced { get; init; }

        public int Runs => Volatile.Read(ref _runs);

        public LedgerTransactionContext? LastContext { get; private set; }

        public async Task<IEnumerable<Posting>> RunAsync(LedgerTransactionContext context, CancellationToken cancellationToken)
        {
            var run = Interlocked.Increment(ref _runs);
            LastContext = context;

            await using (var insert = context.CreateCommand("INSERT INTO public.signup (player_id, name) VALUES ($1, $2)"))
            {
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = PlayerId });
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "player-501" });
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            var main = await context.EnsureAccountAsync(AccountKind.PlayerMain, PlayerId, cancellationToken);
            await context.EnsureAccountAsync(AccountKind.PlayerSafe, PlayerId, cancellationToken);
            var issuance = await context.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken);

            if (run == 1 && ThrowAfterWriting is { } error)
            {
                throw error;
            }

            return [new Posting(issuance, -Granted), new Posting(main, Unbalanced ? Granted + 1 : Granted)];
        }
    }
}
