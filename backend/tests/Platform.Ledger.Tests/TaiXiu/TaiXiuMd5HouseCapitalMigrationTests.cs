using System.Diagnostics;
using Games.TaiXiu;
using Npgsql;
using Platform.Infrastructure.Games.HouseFund;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// V770 (the owner, 2026-12-17: the house pays Tài Xỉu MD5 out of its capital, no fund; the lane's plan M1, approved by the portals'
/// lead) on databases that hold rows of before it (CLAUDE.md §4: a migration tried on the empty template proves nothing): a round live
/// across it settles on the house's capital and the books reconcile; a fund that ever moved, or a move waiting, stops it.
/// </summary>
public sealed class TaiXiuMd5HouseCapitalMigrationTests(PostgresFixture fixture)
{
    /// <summary>The migration before V770, as EF names it: what production holds until V770 is deployed.</summary>
    private const string BeforeV770 = "20261222100000_CatteTable";

    private const string V770 = "20261222200000_TaiXiuMd5HouseCapital";

    private static readonly Dice Fifteen = new(4, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The lead's Q6 (2026-12-17): a round opened on the schema before V770 that took a batch then, and settles after it. The batch is
    /// taken by THIS version's store, on the schema before V770: the code before took none at all on a fund of 0 — its admission refused
    /// every first bet for the fund (a bet always adds at least 1 to the reserve, and a fund of 0 holds none; the lead's money review of
    /// M1). So this is not the code before's batch: what keeps a round of the code before out of V770's way is V770's precondition (no fund
    /// ever moved, V770_stops_on_a_fund_that_ever_moved_or_has_a_move_waiting). This batch is balanced, so its posting of the reserve nets
    /// to zero and is dropped (LedgerCommand): the capital has no entry. The settlement after V770 gives the house's capital the stakes less
    /// the payout, and every check reads the round clean — with no date to start from. A move the worker refused before (a fund of 0
    /// cannot pay one out) moved nothing, and does not stop V770.
    /// </summary>
    [Fact]
    public async Task A_round_that_took_a_balanced_batch_before_V770_settles_after_it_on_the_houses_capital_and_reconciles()
    {
        TaiXiuLease? lease = null;
        TestPlayer? a = null;
        TestPlayer? b = null;
        long round = 0;
        long capital = 0;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV770,
            async db =>
            {
                var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
                lease = await world.StartAsync(Ct);
                Assert.Equal(new HouseFundMoveOutcome.Refused(HouseFundRefusal.ShortOfFunds), await world.MoveAsync(-1, Ct));
                a = await world.Family.PlayerAsync(1_000_000, Ct);
                b = await world.Family.PlayerAsync(1_000_000, Ct);
                round = (await world.OpenAsync(lease, Ct)).Id;

                var taken = await world.Store.PostBetBatchAsync(
                    TaiXiuMd5World.Batch(round, TaiXiuMd5World.Bet(a, Side.Tai, 1_000_000), TaiXiuMd5World.Bet(b, Side.Xiu, 1_000_000)), Ct);

                Assert.Equal(2, taken.Taken.Count);
                Assert.Equal((1_980_000L, 1_980_000L, 0L), await world.BookAsync(round, Ct));
                Assert.Equal(2_000_000, await world.EscrowAsync(round, Ct));
                Assert.Equal(0, await world.CapitalMovedByAsync(round));
                Assert.Equal(0, await world.FundEntriesAsync());
                capital = await world.CapitalAsync(Ct);
            },
            async db =>
            {
                var world = new TaiXiuMd5World(db);
                await world.CloseAsync(lease!, round, Ct);
                Assert.True(await world.Store.SettleAsync(lease!, round, Ct));

                // 4-5-6 is Tài: a takes ⌊1.98 × 1,000,000⌋, the house the 20,000 left of the stakes.
                Assert.Equal((1_980_000L, 0L), (await world.BalanceAsync(a!.Main, Ct), await world.BalanceAsync(b!.Main, Ct)));
                Assert.Equal(20_000, await world.CapitalMovedByAsync(round));
                Assert.Equal(capital + 20_000, await world.CapitalAsync(Ct));
                Assert.Equal(0, await world.EscrowAsync(round, Ct));
                Assert.Equal(0, await world.FundEntriesAsync());
            },
            V770,
            atLatest: async db =>
            {
                var report = await new TaiXiuMd5World(db).ReconcileAsync(Ct);
                Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
            });
    }

    /// <summary>
    /// The precondition: no house fund ever moved. A fund that holds coins, one that moved and was emptied again, one whose entries P7b
    /// compacted away, and one with a move waiting for the worker each stop V770, named; the migration is one transaction, so nothing of it
    /// stays, and the owner settles the fund first.
    /// </summary>
    [Theory]
    [InlineData("holds", "holds 1000")]
    [InlineData("moved", "has moved")]
    [InlineData("compacted", "has moved")]
    [InlineData("waiting", "has a move waiting")]
    public async Task V770_stops_on_a_fund_that_ever_moved_or_has_a_move_waiting(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughWithStoresAsync(
            BeforeV770,
            db => SeedAsync(db, what),
            _ => throw new InvalidOperationException("V770 went through"),
            V770));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Equal("P0001", postgres.SqlState);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    /// <summary>
    /// The lead's money review of M1 (2026-12-17): no move is written after V770. backoffice_app held INSERT on the moves' columns (V582,
    /// granted per column, so the table's own INSERT privilege reads false even before); V770 revokes it at the table, which takes every
    /// column's with it — read here, on the cluster, not assumed. Before V770 the admin host's INSERT goes in (rolled back, so that the
    /// precondition does not stop V770 on it); after V770 it is refused. Reading the moves stays.
    /// </summary>
    [Fact]
    public async Task After_V770_the_admin_host_can_no_longer_write_a_house_fund_move()
    {
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV770,
            async db =>
            {
                Assert.Equal("true,true,true,true,true true true", await MovePrivilegesAsync(db));
                await using var backoffice = await OpenBackofficeAsync(db);
                await using var writing = await backoffice.BeginTransactionAsync(Ct);
                await using (var insert = WriteMoveCommand(backoffice, writing))
                {
                    Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
                }

                await writing.RollbackAsync(Ct);
            },
            async db =>
            {
                Assert.Equal("false,false,false,false,false false true", await MovePrivilegesAsync(db));
                await using var backoffice = await OpenBackofficeAsync(db);
                await using var insert = WriteMoveCommand(backoffice, transaction: null);
                var refused = Assert.IsType<PostgresException>(await Record.ExceptionAsync(() => insert.ExecuteNonQueryAsync(Ct)));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
                Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.house_fund_move"));
            },
            V770);
    }

    /// <summary>
    /// The lead's money review of M1 (2026-12-17): a move an admin host of the colour before (blue/green) is writing while V770 runs is never
    /// read past. V770 locks the moves' table against writes before its precondition reads: the INSERT not yet committed holds the table,
    /// V770 waits on it, and once the move commits the precondition reads it waiting and stops V770. Without the lock the precondition
    /// would read past the move it cannot see yet, V770 would commit, and the move would wait after it for a worker of the colour before to
    /// carry it into the fund, which a game host of the colour before then draws on.
    /// </summary>
    [Fact]
    public async Task V770_waits_on_a_move_being_written_and_stops_on_it_once_it_is_written()
    {
        NpgsqlConnection? writer = null;
        Task<bool>? waitedOn = null;
        try
        {
            var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughWithStoresAsync(
                BeforeV770,
                async db =>
                {
                    writer = await OpenBackofficeAsync(db);
                    var writing = await writer.BeginTransactionAsync(Ct);
                    await using (var insert = WriteMoveCommand(writer, writing))
                    {
                        Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
                    }

                    // The move commits once V770 waits on it — on the writer's own connection, inside its transaction: pg_locks is read live
                    // (pg_stat_activity would be a snapshot held for the transaction), and of this database alone (a relation's oid is only
                    // unique within its database). V770 may first wait minutes for the cluster's setup lock, which every suite's migrations
                    // take: a deadline of 5 minutes, which only a V770 that never waits reaches — a V770 that goes through drops the
                    // database, and the connection with it.
                    var connection = writer;
                    waitedOn = Task.Run(async () =>
                    {
                        var deadline = Stopwatch.StartNew();
                        var waited = false;
                        while (!waited && deadline.Elapsed < TimeSpan.FromMinutes(5))
                        {
                            await Task.Delay(100, Ct);
                            await using var waiting = new NpgsqlCommand(
                                """
                                SELECT count(*) FROM pg_locks
                                 WHERE database = (SELECT oid FROM pg_database WHERE datname = current_database())
                                   AND relation = 'game.house_fund_move'::regclass AND NOT granted
                                """,
                                connection,
                                writing);
                            waited = (long)(await waiting.ExecuteScalarAsync(Ct))! > 0;
                        }

                        await writing.CommitAsync(Ct);
                        return waited;
                    }, Ct);
                },
                _ => throw new InvalidOperationException("V770 went through"),
                V770));

            // V770 stopped on the move — not "V770 went through" — and it did so after it waited on it.
            var postgres = Assert.IsType<PostgresException>(refused);
            Assert.Equal("P0001", postgres.SqlState);
            Assert.Contains("has a move waiting", postgres.MessageText, StringComparison.Ordinal);
            Assert.True(await waitedOn!, "V770 never waited on the move being written");
        }
        finally
        {
            if (waitedOn is not null)
            {
                await Record.ExceptionAsync(() => waitedOn);
            }

            if (writer is not null)
            {
                await writer.DisposeAsync();
            }
        }
    }

    /// <summary>backoffice_app's INSERT on each column the admin host wrote (by name), on any column, and its SELECT, on the moves' table.</summary>
    private static Task<string> MovePrivilegesAsync(TestDatabase db) =>
        db.ScalarAsync<string>(
            """
            SELECT concat_ws(' ',
                   (SELECT string_agg(has_column_privilege('backoffice_app', 'game.house_fund_move', c, 'INSERT')::text, ',' ORDER BY c)
                      FROM unnest(ARRAY['amount', 'game_id', 'note', 'request_id', 'requested_by']) AS c),
                   has_any_column_privilege('backoffice_app', 'game.house_fund_move', 'INSERT')::text,
                   has_table_privilege('backoffice_app', 'game.house_fund_move', 'SELECT')::text)
            """);

    private static async Task<NpgsqlConnection> OpenBackofficeAsync(TestDatabase db)
    {
        var connection = new NpgsqlConnection(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await connection.OpenAsync(Ct);
        return connection;
    }

    /// <summary>A move as the admin host wrote one (V582's columns), for game 2100.</summary>
    private static NpgsqlCommand WriteMoveCommand(NpgsqlConnection connection, NpgsqlTransaction? transaction) =>
        new(
            "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id) VALUES (2100, 1000, 'admin:tester', 'a move', gen_random_uuid())",
            connection,
            transaction);

    private static async Task SeedAsync(TestDatabase db, string what)
    {
        var world = new TaiXiuMd5World(db);
        await world.StartAsync(Ct);
        switch (what)
        {
            case "holds":
                Assert.IsType<HouseFundMoveOutcome.Done>(await world.MoveAsync(1_000, Ct));
                break;
            case "moved":
                Assert.IsType<HouseFundMoveOutcome.Done>(await world.MoveAsync(1_000, Ct));
                Assert.IsType<HouseFundMoveOutcome.Done>(await world.MoveAsync(-1_000, Ct));
                Assert.Equal(0, await world.FundAsync(Ct));
                break;
            case "compacted":
                // What a run of P7b leaves of a round that moved the fund once its entries are gone: a record, and a balance of 0.
                await world.AdminAsync(
                    """
                    BEGIN;
                    SET LOCAL session_replication_role = replica;
                    WITH run AS (INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('the tests', now()) RETURNING id),
                         batch AS (INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until,
                                                                        transactions, entries, escrow_entries, escrows, rows_deleted)
                                   SELECT run.id, 2, 1, 1, 1, now(), now(), 2, 2, 0, 0, '{}'::jsonb FROM run RETURNING id)
                    INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
                    SELECT batch.id, f.account_id, f.game_id, 1000, 1000, 2, 1, 2 FROM batch, game.house_fund AS f WHERE f.game_id = 2100;
                    COMMIT;
                    """,
                    Ct);
                Assert.Equal(0, await world.FundAsync(Ct));
                break;
            case "waiting":
                await world.WriteMoveAsync(1_000, Ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(what), what, null);
        }
    }
}
