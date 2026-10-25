using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Security;

/// <summary>Concurrency properties of the schema (found by adversarial review of locking and ordering).</summary>
public sealed class ConcurrencyDesignTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Entry ids are assigned before the row-lock wait, so under contention they do not follow the order in
    /// which balances changed. account_seq does: every account's history must be an unbroken chain.
    /// </summary>
    [Fact]
    public async Task Every_account_history_is_an_unbroken_chain_in_account_seq_order_under_contention()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var hub = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var spokes = new List<AccountId>();
        for (var i = 0; i < 8; i++)
        {
            spokes.Add(await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 100 + i, Ct));
        }

        await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From("issue:chain:hub"), TransactionKind.CoinIssue,
            [new Posting(issuance, -1_000_000), new Posting(hub, 1_000_000)]), Ct);

        // 400 transfers out of and back into one shared account, from 16 workers at once.
        var work = Enumerable.Range(0, 400).Select(i => (Func<Task>)(async () =>
        {
            var spoke = spokes[i % spokes.Count];
            var outward = i % 3 != 0;
            await db.Ledger.PostAsync(LedgerCommand.Create(
                IdempotencyKey.From($"transfer:chain:{i:D4}"), TransactionKind.Transfer,
                outward ? [new Posting(hub, -10), new Posting(spoke, 10)] : [new Posting(spoke, -1), new Posting(hub, 1)]), Ct);
        })).ToList();
        await Parallel.ForEachAsync(work, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct },
            async (job, _) =>
            {
                try
                {
                    await job();
                }
                catch (InsufficientFundsException)
                {
                    // A spoke may not have received anything yet; rejected transfers are part of the scenario.
                }
            });

        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*)
              FROM (SELECT e.account_id, e.account_seq, e.amount, e.balance_after,
                           lag(e.balance_after) OVER (PARTITION BY e.account_id ORDER BY e.account_seq) AS previous,
                           lag(e.account_seq) OVER (PARTITION BY e.account_id ORDER BY e.account_seq) AS previous_seq
                      FROM ledger.entry AS e) AS h
             WHERE h.balance_after <> coalesce(h.previous, 0) + h.amount
                OR h.account_seq <> coalesce(h.previous_seq, 0) + 1
            """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*)
              FROM ledger.account AS a
              LEFT JOIN LATERAL (SELECT e.balance_after, e.account_seq FROM ledger.entry AS e
                                  WHERE e.account_id = a.id ORDER BY e.account_seq DESC LIMIT 1) AS last ON true
             WHERE a.balance <> coalesce(last.balance_after, 0) OR a.entry_seq <> coalesce(last.account_seq, 0)
            """));
    }

    /// <summary>
    /// The money transaction must not issue NOTIFY (it would serialize every COMMIT cluster-wide); the relay is
    /// woken after the commit instead.
    /// </summary>
    [Fact]
    public async Task Relay_is_woken_after_commit_without_any_notify_inside_the_money_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_trigger WHERE tgrelid = 'outbox.message'::regclass AND NOT tgisinternal"));

        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);

        await using var listener = await db.App.OpenConnectionAsync(Ct);
        var received = new TaskCompletionSource<string>();
        listener.Notification += (_, e) => received.TrySetResult(e.Channel);
        await using (var listen = new NpgsqlCommand("LISTEN outbox", listener))
        {
            await listen.ExecuteNonQueryAsync(Ct);
        }

        await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From("issue:wake:0001"), TransactionKind.CoinIssue,
            [new Posting(issuance, -5), new Posting(player, 5)]), Ct);

        await listener.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal("outbox", await received.Task.WaitAsync(TimeSpan.FromSeconds(1), Ct));
    }

    /// <summary>
    /// Ledger row locks are NO KEY UPDATE: a foreign key from another table to ledger.account (game.bet will
    /// have one) takes KEY SHARE locks, which FOR UPDATE would conflict with and NO KEY UPDATE does not.
    /// </summary>
    [Fact]
    public async Task Computed_posting_is_not_blocked_by_a_foreign_key_share_lock_on_an_account()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var loser = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var winner = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From("issue:keyshare:0001"), TransactionKind.CoinIssue,
            [new Posting(issuance, -100), new Posting(loser, 100)]), Ct);

        await using (var create = db.Admin.CreateCommand(
            "CREATE TABLE public.child (account_id bigint NOT NULL REFERENCES ledger.account (id))"))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await holder.BeginTransactionAsync(Ct);
        await using (var insert = new NpgsqlCommand($"INSERT INTO public.child (account_id) VALUES ({loser.Value})", holder, held))
        {
            await insert.ExecuteNonQueryAsync(Ct); // holds KEY SHARE on the loser's row until rolled back
        }

        var settle = db.Ledger.PostComputedAsync(
            IdempotencyKey.From("settle:keyshare:0001"), TransactionKind.Settle, null, "keyshare round",
            [loser, winner],
            balances => [new Posting(loser, -balances[loser]), new Posting(winner, balances[loser])],
            Ct);

        Assert.Equal(PostingStatus.Applied, (await settle.WaitAsync(TimeSpan.FromSeconds(3), Ct)).Status);
        await held.RollbackAsync(Ct);
    }

    /// <summary>
    /// A round settled in one transaction can have thousands of legs, and its accounts stay locked until COMMIT
    /// returns. When every deferred balance event summed the whole transaction, COMMIT was O(N^2): 23.8 s for 4,000
    /// legs (round 3). Only the highest-account entry sums it now. The bound is ~100 times the expected COMMIT and
    /// several times below what O(N^2) takes for these legs.
    /// </summary>
    [Fact]
    public async Task A_posting_with_thousands_of_legs_commits_in_near_linear_time()
    {
        const int Legs = 3_000;
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        await using (var create = db.Admin.CreateCommand(
            "INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, asset) " +
            $"SELECT 1, false, false, g, 1 FROM generate_series(1, {Legs}) AS g"))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        var players = new List<Posting>(Legs + 1);
        await using (var select = db.Admin.CreateCommand("SELECT id FROM ledger.account WHERE kind = 1 ORDER BY id"))
        await using (var reader = await select.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                players.Add(new Posting(new AccountId(reader.GetInt64(0)), 1));
            }
        }

        Assert.Equal(Legs, players.Count);
        players.Add(new Posting(issuance, -Legs));
        var commitStarted = TimeSpan.Zero;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        db.Ledger.FaultInjector = (point, _, _) =>
        {
            if (point == LedgerFaultPoint.BeforeCommit)
            {
                commitStarted = clock.Elapsed;
            }

            return Task.CompletedTask;
        };

        var result = await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("issue:many-legs:0001"), TransactionKind.CoinIssue, players), Ct);

        var commit = clock.Elapsed - commitStarted;
        Assert.Equal(PostingStatus.Applied, result.Status);
        Assert.Equal(Legs + 1, result.Entries.Count);
        Assert.True(commit < TimeSpan.FromSeconds(2), $"COMMIT of {Legs + 1} legs took {commit.TotalMilliseconds:F0} ms.");
    }

    /// <summary>System singletons are locked LAST in ascending order: their ids sit above every other account.</summary>
    [Fact]
    public async Task System_singleton_accounts_have_the_highest_ids()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);

        Assert.True(await db.ScalarAsync<bool>(
            "SELECT (SELECT min(id) FROM ledger.account WHERE singleton) > (SELECT max(id) FROM ledger.account WHERE NOT singleton)"));
        Assert.True(await db.ScalarAsync<bool>(
            "SELECT max(id) <= 9007199254740991 FROM ledger.account"));
    }
}
