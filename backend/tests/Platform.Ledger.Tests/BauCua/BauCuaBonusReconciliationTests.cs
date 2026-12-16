using Games.BauCua;
using Games.BauCua.Bonus;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.BauCua.BauCuaBonusStoreTests;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Bầu Cua Bonus (3012) under the family's reconciliation (LedgerReconciler.BauCua.cs; docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8.2):
/// its rounds reconcile clean; the ledger is held to the returns the settlement stored, and those returns to the round's dice and cells,
/// worked out again in SQL — so a settlement paying the wrong multiple, stored and posted alike, is named too. On real PostgreSQL through
/// the runtime role; every corruption written as the owner with the triggers off, under what the hosts would ever write.
/// </summary>
public sealed class BauCuaBonusReconciliationTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Rooster = (int)Animal.Rooster;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Shrimp = (int)Animal.Shrimp;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The family's checks hold the version's rounds too: a round paid by its cell and a refunded round reconcile clean, and a return
    /// rewritten on the Bonus round is named twice — paid other than stored, stored other than its dice and cells give.
    /// </summary>
    [Fact]
    public async Task A_round_paid_by_its_cell_and_a_refunded_round_reconcile_clean_and_a_rewritten_return_is_named()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BonusWorldAsync(db, new BonusSetting(OneTripleCell), new ScriptedDraws(3, 0));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var paid = await world.BettingAsync(lease, new Dice(Animal.Fish, Animal.Fish, Animal.Fish), Ct);
        await world.BetAsync(paid.Id, Ct, BauCuaWorld.Request(player, 1, (Fish, 1_000), (Gourd, 2_000)));
        await CloseAndSettleAsync(world, lease, paid.Id);
        var refunded = await world.BettingAsync(lease, new Dice(Animal.Deer, Animal.Gourd, Animal.Crab), Ct);
        await world.BetAsync(refunded.Id, Ct, BauCuaWorld.Request(player, 1, (Shrimp, 4_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        // Fish x3 under its cell: 1,000 x 101 back; Gourd lost; the refund gave the 4,000 back.
        Assert.Equal(100_000 - 3_000 + 101_000, await world.BalanceAsync(player.Main, Ct));

        var clean = await ReconcileAsync(db);
        Assert.True(clean.IsClean, Named(clean));
        Assert.Equal("3012:3,3012:4", await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || status, ',' ORDER BY id) FROM game.baucua_round"));

        await AsOwnerUnderTheLedgerAsync(db, $"UPDATE game.baucua_round_player SET returned = returned - 100_000 WHERE round_id = {paid.Id}");

        var broken = await ReconcileAsync(db);
        Assert.Equal(
            [
                (ReconciliationCheck.BauCuaRoundPaidEachPlayerItsReturn, (long?)paid.Id),
                (ReconciliationCheck.BauCuaBonusRoundReturnsFollowItsDiceAndCells, (long?)paid.Id),
            ],
            broken.Violations.Select(v => (v.Check, v.Subject)).ToArray());
    }

    /// <summary>
    /// Two settled rounds holding every case of a bet under the cells: a cell paid on its exact count; a cell's animal shown on fewer
    /// dice than it names (the classic 2), on none (lost) and on more (the classic 3); an animal without a cell won (2) and lost. They
    /// reconcile clean: worked out again from the dice and cells, coin for coin what the settlement stored and posted. Then, under the
    /// ledger, a cell's profit and a die rewritten — what was stored and posted still agree, so only the recomputation names the two
    /// rounds. A settlement that pays a cell on a count it does not name stores and posts alike: this check is the one that sees it.
    /// </summary>
    [Fact]
    public async Task A_settled_rounds_returns_are_worked_out_again_from_its_dice_and_cells()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Round 1: Crab (4 of six) 2 dice x10, then Fish (3 of the five left) 2 dice x10. Round 2: Gourd (1 of six) 1 die x5, then Deer
        // (0 of the five left) 1 die x5.
        var world = await BonusWorldAsync(db, new BonusSetting(TwoCells), new ScriptedDraws(4, 1, 3, 1, 1, 0, 0, 0));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        var exact = await world.BettingAsync(lease, new Dice(Animal.Crab, Animal.Crab, Animal.Fish), Ct);
        await world.BetAsync(exact.Id, Ct, BauCuaWorld.Request(player, 1, (Crab, 1_000), (Fish, 2_000), (Shrimp, 1_000)));
        await CloseAndSettleAsync(world, lease, exact.Id);
        var over = await world.BettingAsync(lease, new Dice(Animal.Gourd, Animal.Gourd, Animal.Rooster), Ct);
        await world.BetAsync(over.Id, Ct, BauCuaWorld.Request(player, 1, (Gourd, 1_000), (Deer, 1_000), (Rooster, 1_000)));
        await CloseAndSettleAsync(world, lease, over.Id);

        var clean = await ReconcileAsync(db);
        Assert.True(clean.IsClean, Named(clean));
        Assert.Equal(
            "{4,3} {2,2} {10,10}|{1,0} {1,1} {5,5}",
            await db.ScalarAsync<string>(
                "SELECT string_agg(concat_ws(' ', bonus_gates, bonus_dice, bonus_payouts), '|' ORDER BY id) FROM game.baucua_round"));
        // Each round's stake and return. Round 1: Crab on exactly the 2 dice its cell names, 1,000 x 11; Fish on 1 of its cell's 2, the
        // classic 2,000 x 2; Shrimp lost.
        // Round 2: Gourd on 2 where its cell names 1, the classic 1,000 x 3; Deer on none, lost, cell or not; Rooster, no cell, 1,000 x 2.
        Assert.Equal(
            "4000:15000|3000:5000",
            await db.ScalarAsync<string>("SELECT string_agg(stake || ':' || returned, '|' ORDER BY round_id) FROM game.baucua_round_player"));
        Assert.Equal(100_000 - 4_000 + 15_000 - 3_000 + 5_000, await world.BalanceAsync(player.Main, Ct));

        // Round 1's Crab cell made x20 (due 1,000 x 21 + 4,000); round 2's third die made a Gourd (Gourd on 3: the classic 4; Rooster
        // lost: due 4,000). Stored and posted are left as they were.
        await AsOwnerUnderTheLedgerAsync(db, $"UPDATE game.baucua_round SET bonus_payouts = '{{20,10}}' WHERE id = {exact.Id}");
        await AsOwnerUnderTheLedgerAsync(db, $"UPDATE game.baucua_round SET die3 = {Gourd} WHERE id = {over.Id}");

        var broken = await ReconcileAsync(db);
        Assert.Equal(
            [
                (ReconciliationCheck.BauCuaBonusRoundReturnsFollowItsDiceAndCells, (long?)exact.Id),
                (ReconciliationCheck.BauCuaBonusRoundReturnsFollowItsDiceAndCells, (long?)over.Id),
            ],
            broken.Violations.Select(v => (v.Check, v.Subject)).ToArray());
        Assert.Contains("(stored 15000, due 25000)", broken.Violations[0].Detail, StringComparison.Ordinal);
        Assert.Contains("(stored 5000, due 4000)", broken.Violations[1].Detail, StringComparison.Ordinal);
    }

    private static async Task CloseAndSettleAsync(BauCuaWorld world, BauCuaLease lease, long roundId)
    {
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, roundId, Ct));
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
    }

    private static async Task<ReconciliationReport> ReconcileAsync(TestDatabase db)
    {
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), new RecordingLogger<LedgerReconciler>());
        return await reconciler.RunAsync(Ct);
    }

    private static string Named(ReconciliationReport report) =>
        string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}"));

    /// <summary>One row rewritten as the owner with the triggers off (the cells' and the rounds' asserts): what no host would write.</summary>
    private static async Task AsOwnerUnderTheLedgerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var rewrite = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await rewrite.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
