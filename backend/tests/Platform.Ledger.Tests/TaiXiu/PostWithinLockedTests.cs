using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// <see cref="PostgresLedger.PostWithinLockedAsync"/> (docs/THIET-KE-P5.md §4.5): the work sees the locked balances, its
/// rows and the postings commit together or not at all — at every fault point — it may post only to the locked accounts,
/// it never runs for a key already applied, and the accounts stay locked until the transaction ends.
/// </summary>
public sealed class PostWithinLockedTests(PostgresFixture fixture)
{
    private const string Intent = "move 300 from A to B, note it";

    private static readonly LedgerReference Reference = new(LedgerReferenceKind.GameRound, 77);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task The_work_sees_every_locked_balance_and_its_rows_commit_with_the_postings()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (a, b) = await TwoAccountsAsync(db, 1_000);
        await CreateNotesAsync(db);
        IReadOnlyDictionary<AccountId, long>? seen = null;

        var result = await db.Ledger.PostWithinLockedAsync(
            Key("lock:applied"), TransactionKind.Bet, Reference, Intent, [a, b],
            async (context, balances, ct) =>
            {
                seen = balances;
                await NoteAsync(context, "written", ct);
                return [new Posting(a, -300), new Posting(b, 300)];
            },
            Ct);

        Assert.Equal(PostingStatus.Applied, result.Status);
        Assert.Equal(new Dictionary<AccountId, long> { [a] = 1_000, [b] = 0 }, seen);
        Assert.Equal(700, await db.Ledger.GetBalanceAsync(a, Ct));
        Assert.Equal(300, await db.Ledger.GetBalanceAsync(b, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM test_notes"));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 2, Ct);
    }

    [Fact]
    public async Task A_posting_to_an_account_not_locked_is_refused_and_nothing_is_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (a, b) = await TwoAccountsAsync(db, 1_000);
        var c = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 3, Ct);
        await CreateNotesAsync(db);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => db.Ledger.PostWithinLockedAsync(
            Key("lock:outside"), TransactionKind.Bet, Reference, Intent, [a, b],
            async (context, balances, ct) =>
            {
                await NoteAsync(context, "written", ct);
                return [new Posting(a, -300), new Posting(c, 300)];
            },
            Ct));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM test_notes"));
    }

    [Fact]
    public async Task The_work_never_runs_for_a_key_already_applied_and_another_intent_or_another_kind_of_posting_is_a_conflict()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (a, b) = await TwoAccountsAsync(db, 1_000);
        var runs = 0;
        Task<IEnumerable<Posting>> Work(LedgerTransactionContext context, IReadOnlyDictionary<AccountId, long> balances, CancellationToken ct)
        {
            runs++;
            return Task.FromResult<IEnumerable<Posting>>([new Posting(a, -300), new Posting(b, 300)]);
        }

        var applied = await db.Ledger.PostWithinLockedAsync(Key("lock:once"), TransactionKind.Bet, Reference, Intent, [a, b], Work, Ct);
        var again = await db.Ledger.PostWithinLockedAsync(Key("lock:once"), TransactionKind.Bet, Reference, Intent, [a, b], Work, Ct);
        await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            db.Ledger.PostWithinLockedAsync(Key("lock:once"), TransactionKind.Bet, Reference, "another intent", [a, b], Work, Ct));
        // The same words, stated for PostWithinAsync: its own tag, so never "already applied".
        await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            db.Ledger.PostWithinAsync(Key("lock:once"), TransactionKind.Bet, Reference, Intent, (_, _) => Task.FromResult<IEnumerable<Posting>>([]), Ct));

        Assert.Equal(PostingStatus.AlreadyApplied, again.Status);
        Assert.Equal(applied.TransactionId, again.TransactionId);
        Assert.Equal(1, runs);
        Assert.Equal(700, await db.Ledger.GetBalanceAsync(a, Ct));
    }

    /// <summary>
    /// The balances the work decides on cannot move under it: a transfer from a locked account waits until the
    /// transaction ends, and then sees what it left.
    /// </summary>
    [Fact]
    public async Task The_accounts_stay_locked_until_the_transaction_ends()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (a, b) = await TwoAccountsAsync(db, 1_000);
        var inWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var locked = db.Ledger.PostWithinLockedAsync(
            Key("lock:held"), TransactionKind.Bet, Reference, Intent, [a, b],
            async (_, balances, ct) =>
            {
                inWork.SetResult();
                await release.Task.WaitAsync(ct);
                return [new Posting(a, -balances[a]), new Posting(b, balances[a])];
            },
            Ct);
        await inWork.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var transfer = db.Ledger.PostAsync(Commands.Transfer("transfer:during-lock", a, b, 100), Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(transfer.IsCompleted, "The transfer went through while the account was locked.");

        release.SetResult();
        await locked;
        // The whole balance moved under the lock; the transfer, let through afterwards, finds nothing to take.
        await Assert.ThrowsAsync<InsufficientFundsException>(() => transfer);
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(a, Ct));
        Assert.Equal(1_000, await db.Ledger.GetBalanceAsync(b, Ct));
    }

    /// <summary>A crash at any point applies nothing: no posting, no row of the work, the key still free.</summary>
    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_crash_at_any_point_leaves_neither_the_postings_nor_the_rows(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (a, b) = await TwoAccountsAsync(db, 1_000);
        await CreateNotesAsync(db);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        db.Ledger.FaultInjector = (at, _, _) => at == point ? throw new IOException($"crash at {at}") : Task.CompletedTask;

        await Assert.ThrowsAnyAsync<Exception>(() => db.Ledger.PostWithinLockedAsync(
            Key("lock:crash"), TransactionKind.Bet, Reference, Intent, [a, b],
            async (context, _, ct) =>
            {
                await NoteAsync(context, "written", ct);
                return [new Posting(a, -300), new Posting(b, 300)];
            },
            Ct));

        db.Ledger.FaultInjector = null;
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM test_notes"));
    }

    private static IdempotencyKey Key(string value) => IdempotencyKey.From(value);

    private static async Task<(AccountId A, AccountId B)> TwoAccountsAsync(TestDatabase db, long fundsOfA) =>
        (await Accounts.PlayerAsync(db, 1, fundsOfA, Ct), await Accounts.PlayerAsync(db, 2, 0, Ct));

    /// <summary>The caller's own table, as a game's would be: created by the owner, written by the runtime role.</summary>
    private static async Task CreateNotesAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand(
            "CREATE TABLE test_notes (id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, note text NOT NULL); GRANT SELECT, INSERT ON test_notes TO platform_app");
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task NoteAsync(LedgerTransactionContext context, string note, CancellationToken ct)
    {
        await using var command = context.CreateCommand("INSERT INTO test_notes (note) VALUES ($1)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = note });
        await command.ExecuteNonQueryAsync(ct);
    }
}
