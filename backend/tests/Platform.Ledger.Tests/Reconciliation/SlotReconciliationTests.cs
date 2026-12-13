using Games.Slots.DragonBall;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of the mini slots (docs/THIET-KE-MINI-SLOT.md §9), against spins played through the real store. Each
/// check gets its own break — a ledger transaction no spin would post, or a row rewritten as the OWNER — and must report exactly
/// it: the right check, the right subject, nothing spurious.
/// </summary>
public sealed class SlotReconciliationTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Spins_of_every_version_pops_included_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal(13L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
    }

    [Theory]
    [InlineData("won = won + 1")]
    [InlineData("contribution = contribution + 1")]
    [InlineData("total_bet = total_bet + 1")]
    public async Task A_spin_whose_row_says_other_than_its_transaction_moved_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, spin, _) = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.slot_spin SET {rewrite} WHERE id = {spin}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.SlotSpinMovedWhatItSays && violation.Subject == spin);
    }

    [Fact]
    public async Task A_transaction_that_moves_a_jackpot_without_a_spin_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player) = await PlayAsync(db);
        var pool = await world.PoolIdAsync(MiniPokerMachine.Gid, 100);
        var jackpot = await db.Ledger.EnsureAccountAsync(AccountKind.SlotJackpot, pool, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:slot:door", player.Main, jackpot, 7), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.SlotJackpotMovesOnlyWithASpin && violation.Subject == pool);
        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.SlotJackpotHoldsWhatItsSpinsLeft && violation.Subject == pool);
    }

    [Fact]
    public async Task A_pop_that_left_other_than_the_seed_and_a_jackpot_below_its_seed_are_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player) = await PlayAsync(db);
        var pool = await world.PoolIdAsync(KimCuongClassicMachine.Gid, 100);
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.slot_spin WHERE pool_id = {pool} AND jackpot_won > 0 ORDER BY id LIMIT 1");
        await CorruptAsync(
            db,
            $"""
            UPDATE ledger.entry AS e SET balance_after = balance_after - 1
              FROM ledger.transaction AS t, ledger.account AS a
             WHERE e.transaction_id = t.id AND a.id = e.account_id AND t.reference_kind = {LedgerReferenceKind.SlotSpin} AND t.reference_id = {pop}
               AND a.kind = {(short)AccountKind.SlotJackpot}
            """);
        await CorruptAsync(db, $"UPDATE game.slot_pool SET seed = seed + 1000000 WHERE id = {await world.PoolIdAsync(MiniPokerMachine.Gid, 100)}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.SlotJackpotHoldsItsSeed && violation.Subject == pop);
        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.SlotJackpotHoldsItsSeed && violation.Detail.Contains("below its seed", StringComparison.Ordinal));
        Assert.NotNull(player);
    }

    [Fact]
    public async Task A_transaction_naming_a_spin_that_does_not_exist_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player) = await PlayAsync(db);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:slot:orphan"),
                TransactionKind.Settle,
                [new Posting(player.Main, -5), new Posting(house, 5)],
                new LedgerReference(LedgerReferenceKind.SlotSpin, 999_999)),
            Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound && violation.Subject == 999_999);
        Assert.NotNull(world);
    }

    /// <summary>A loss, a line win and a pop in each version: the spin returned is Mini Poker's line win.</summary>
    private static async Task<(SlotWorld World, long Spin, TestPlayer Player)> PlayAsync(TestDatabase db)
    {
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.QueensHand, Ct);
        var spin = (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!.SpinId;
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        await world.OrderAsync(player, MiniPokerMachine.Gid, null, Ct);
        await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        await world.SpinAsync(player, MiniPokerMachine.Gid, 1_000, SlotWorld.OneLine, Ct);

        await world.OrderAsync(player, KimCuongClassicMachine.Gid, SlotWorld.TwoPurpleGrid, Ct);
        await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct);
        await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct);
        await world.OrderAsync(player, KimCuongClassicMachine.Gid, null, Ct);
        await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct);
        await world.SpinAsync(player, KimCuongClassicMachine.Gid, 10_000, SlotWorld.TwentyLines, Ct);

        await world.SpinAsync(player, DragonBallMachine.Gid, 100, SlotWorld.TwentySevenLines, Ct);
        await world.SpinAsync(player, DragonBallMachine.Gid, 100, SlotWorld.TwentySevenLines, Ct);
        await world.OrderAsync(player, DragonBallMachine.Gid, null, Ct);
        await world.SpinAsync(player, DragonBallMachine.Gid, 100, SlotWorld.TwentySevenLines, Ct);
        await world.SpinAsync(player, DragonBallMachine.Gid, 1_000, SlotWorld.TwentySevenLines, Ct);

        // Two lines of a stake a pop's top-up makes interesting: the last spin of the batch.
        await world.SpinAsync(player, MiniPokerMachine.Gid, 10_000, SlotWorld.OneLine, Ct);
        return (world, spin, player);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();

        // A threshold no test reaches: no relay runs here, and the outbox fills with the spins' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    private static async Task CorruptAsync(TestDatabase db, string statement)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var rewrite = new Npgsql.NpgsqlCommand(statement, connection, transaction))
        {
            Assert.True(await rewrite.ExecuteNonQueryAsync(Ct) >= 1, statement);
        }

        await transaction.CommitAsync(Ct);
    }
}
