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
    /// The lead's Q6 (2026-12-17): a round opened before V770 that took a batch then, and settles after it. Before V770 a batch could
    /// only be taken balanced — a fund of 0 holds no reserve —, and the code before wrote such a batch as this one does: its posting of
    /// the reserve on the house's side nets to zero and is dropped (LedgerCommand), so neither the fund nor the capital has an entry. The
    /// settlement after V770 gives the house's capital the stakes less the payout, and every check reads the round clean — with no date
    /// to start from. A move the worker refused before (a fund of 0 cannot pay one out) moved nothing, and does not stop V770.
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
