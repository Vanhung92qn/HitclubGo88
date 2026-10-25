using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Operations;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The end-to-end harness's ledger transfer (docs/THIET-KE-P4.md §7, V15): a harness player's coins move between its main
/// and its safe as a ledger transaction like any other, and the outbox relay is woken although the process running it has
/// no wake-up loop; no other player, and no more than 1,000 coins, can be moved.
/// </summary>
public sealed class HarnessTransferTests(PostgresFixture fixture)
{
    private const long Harness = 501;
    private const long Other = 502;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_harness_players_coins_go_to_its_safe_and_back_as_ledger_transactions_and_the_relay_is_woken_each_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);
        // As in the worker's e2e-transfer command: a one-off process, whose ledger's wake-up loop never runs.
        var transfer = new HarnessTransfer(db.App, TestDatabase.LedgerOver(db.App), TimeProvider.System);
        await using var relay = await db.App.OpenConnectionAsync(Ct);
        await using (var listen = new NpgsqlCommand($"LISTEN {OutboxRelay.Channel}", relay))
        {
            await listen.ExecuteNonQueryAsync(Ct);
        }

        var before = DateTimeOffset.UtcNow;
        var toSafe = await transfer.MoveAsync("e2e000000501", HarnessTransferDirection.ToSafe, 1, "key-to-safe", Ct);
        // The moment the change exists (V15 measures from it): after the call began, before it returned.
        Assert.InRange(toSafe!.CommittedAt, before, DateTimeOffset.UtcNow);
        Assert.True(await relay.WaitAsync(TimeSpan.FromSeconds(10), Ct), "The relay was not woken after the first transfer.");
        var inSafe = Assert.Single(await db.Ledger.ReadPlayerBalancesAsync([Harness], Ct));
        var toMain = await transfer.MoveAsync("e2e000000501", HarnessTransferDirection.ToMain, 1, "key-to-main", Ct);
        Assert.True(await relay.WaitAsync(TimeSpan.FromSeconds(10), Ct), "The relay was not woken after the second transfer.");

        Assert.Equal(PostingStatus.Applied, toSafe.Posting.Status);
        Assert.Equal(PostingStatus.Applied, toMain!.Posting.Status);
        Assert.Equal(new PlayerBalances(Harness, Gold: 9_999, GoldSeq: 2, Safe: 1, SafeSeq: 1), inSafe);
        Assert.Equal(new PlayerBalances(Harness, Gold: 10_000, GoldSeq: 3, Safe: 0, SafeSeq: 2), Assert.Single(await db.Ledger.ReadPlayerBalancesAsync([Harness], Ct)));
        // Their messages are there for the worker's consumer, as for any posting.
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM outbox.message WHERE (payload::jsonb ->> 'transactionId')::bigint IN ({toSafe.Posting.TransactionId}, {toMain.Posting.TransactionId})"));
    }

    [Fact]
    public async Task The_same_key_moves_coins_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);
        var transfer = new HarnessTransfer(db.App, db.Ledger, TimeProvider.System);

        var first = await transfer.MoveAsync("e2e000000501", HarnessTransferDirection.ToSafe, 7, "key-repeated", Ct);
        var again = await transfer.MoveAsync("e2e000000501", HarnessTransferDirection.ToSafe, 7, "key-repeated", Ct);

        Assert.Equal(PostingStatus.Applied, first!.Posting.Status);
        Assert.Equal(PostingStatus.AlreadyApplied, again!.Posting.Status);
        Assert.Equal(first.Posting.TransactionId, again.Posting.TransactionId);
        Assert.Equal(7, Assert.Single(await db.Ledger.ReadPlayerBalancesAsync([Harness], Ct)).Safe);
    }

    [Theory]
    [InlineData("realplayer1", 1, "key-refused")]     // a player the harness did not create
    [InlineData("e2e00000050", 1, "key-refused")]     // 8 digits
    [InlineData("e2e0000005010", 1, "key-refused")]   // 10 digits
    [InlineData("e2e000000501", 0, "key-refused")]
    [InlineData("e2e000000501", -1, "key-refused")]
    [InlineData("e2e000000501", 1_001, "key-refused")]
    [InlineData("e2e000000501", 1, "short")]
    [InlineData("e2e000000501", 1, "key:with:colons")]
    public async Task Anything_but_a_harness_player_and_at_most_a_thousand_coins_is_refused_before_the_database_is_asked(
        string username, long amount, string key)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);
        var transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => new HarnessTransfer(db.App, db.Ledger, TimeProvider.System).MoveAsync(username, HarnessTransferDirection.ToSafe, amount, key, Ct));

        Assert.Equal(transactions, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task A_harness_name_no_player_has_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);
        var transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");

        Assert.Null(await new HarnessTransfer(db.App, db.Ledger, TimeProvider.System).MoveAsync("e2e999999999", HarnessTransferDirection.ToSafe, 1, "key-nobody", Ct));

        Assert.Equal(transactions, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    /// <summary>
    /// A harness player (e2e000000501) and another (realplayer1), as sign-up leaves them: a player row, 10,000 coins on
    /// main, an empty safe.
    /// </summary>
    private static async Task PlayersAsync(TestDatabase db)
    {
        await using (var insert = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES (501, 1, 'e2e000000501', 'harnessshow', 'AQAAAAIAAYagAAAAEPlaceholderHashForHarnessTests==', 'harnessa', '501'),
                   (502, 1, 'realplayer1', 'realshow01', 'AQAAAAIAAYagAAAAEPlaceholderHashForHarnessTests==', 'reaxpyab', '502')
            """))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        foreach (var player in new[] { Harness, Other })
        {
            await Accounts.PlayerAsync(db, player, 10_000, Ct);
            await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, player, Ct);
        }
    }
}
