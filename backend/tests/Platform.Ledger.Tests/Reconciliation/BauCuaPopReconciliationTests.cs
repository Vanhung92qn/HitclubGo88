using Games.BauCua;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// <see cref="ReconciliationCheck.BauCuaPopSharedEveryWalletOnItsGate"/> against a round of Bầu Cua FourReels (2012) popped through the
/// real store — version 2: everyone on the asked gate shares the pool (docs/THIET-KE-HU.md §5). Played whole, it reconciles. A share
/// left out, a share of a player who bet another gate, a share of another stake: each is written before the settlement pays the
/// shares, so the payment follows the shares — as a close that shared wrongly would have it, the pool split among the wrong stakes by
/// the rule every close shares by (<see cref="JackpotResharing"/>) — and only this check can see it. Each is reported on the pop, by
/// this check alone.
///
/// <see cref="ReconciliationCheck.BauCuaFourCellsAlikeExactlyWhenPopped"/> against the same round and one whose ask found nobody on
/// its gate (cancelled, its cells as drawn): both reconcile. Four alike without a pop, a pop whose cells were not laid, four alike on
/// another gate than the pop's: each is reported on the round, by this check alone.
/// </summary>
public sealed class BauCuaPopReconciliationTests(PostgresFixture fixture)
{
    private const short FourReels = 2012;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Deer = (int)Animal.Deer;
    private const int Shrimp = (int)Animal.Shrimp;

    private static readonly Dice DeerDeerFish = new(Animal.Deer, Animal.Deer, Animal.Fish);
    private static readonly BauCuaReels FishGourdCrabDeer = new(Animal.Fish, Animal.Gourd, Animal.Crab, Animal.Deer);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_popped_round_that_shared_everyone_on_its_gate_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, beforeSettlement: null);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks read the pop: three players on its gate's two sides — a and b on Crab, c beside it on Fish —, and its round's
        // four cells laid on Crab.
        Assert.Equal(
            $"{played.A.Id}:10000 {played.B.Id}:30000",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(player_id || ':' || stake, ' ' ORDER BY player_id) FROM game.jackpot_share WHERE pop_id = {played.Pop.Id} AND wallet"));
        Assert.Equal($"{Crab} {Crab} {Crab} {Crab}", await CellsAsync(db, played.RoundId));
    }

    [Fact]
    public async Task A_round_whose_ask_found_nobody_on_its_gate_keeps_its_drawn_cells_and_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db, Shrimp, beforeSettlement: null);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The check read the round: an ask cancelled, its cells as the open drew them.
        Assert.Equal(JackpotPopStatus.Cancelled, played.Pop.Status);
        Assert.Equal($"{Fish} {(int)Animal.Gourd} {Crab} {Deer}", await CellsAsync(db, played.RoundId));
    }

    [Fact]
    public async Task Four_alike_cells_without_a_pop_are_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db, Shrimp, round => LayCells(round.RoundId, Shrimp, Shrimp, Shrimp, Shrimp));
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(
            await reconciler.RunAsync(Ct), log, ReconciliationCheck.BauCuaFourCellsAlikeExactlyWhenPopped, played.RoundId,
            $"its four cells show {Shrimp} {Shrimp} {Shrimp} {Shrimp}, its jackpot did not pop");
    }

    [Fact]
    public async Task A_pop_whose_cells_were_not_laid_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, pop => LayCells(pop.RoundId, Fish, (int)Animal.Gourd, Crab, Deer));
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(
            await reconciler.RunAsync(Ct), log, ReconciliationCheck.BauCuaFourCellsAlikeExactlyWhenPopped, played.RoundId,
            $"its four cells show {Fish} {(int)Animal.Gourd} {Crab} {Deer}, its jackpot popped on gate {Crab} (pop {played.Pop.Id})");
    }

    [Fact]
    public async Task Four_alike_cells_on_another_gate_than_the_pops_are_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, pop => LayCells(pop.RoundId, Fish, Fish, Fish, Fish));
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(
            await reconciler.RunAsync(Ct), log, ReconciliationCheck.BauCuaFourCellsAlikeExactlyWhenPopped, played.RoundId,
            $"its four cells show {Fish} {Fish} {Fish} {Fish}, its jackpot popped on gate {Crab} (pop {played.Pop.Id})");
    }

    [Fact]
    public async Task A_player_on_the_popped_gate_left_without_a_share_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(
            db,
            pop => $"DELETE FROM game.jackpot_share WHERE pop_id = {pop.Pop.Id} AND player_id = {pop.B.Id}; "
                + JackpotResharing.Sql(pop.Pop.Id, pop.Pop.Amount!.Value, (pop.A.Id, 10_000)),
            rows: 2);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BauCuaPopSharedEveryWalletOnItsGate, played.Pop.Id, $"player {played.B.Id} bet 30000 on the gate, its real player's share holds a stake of 0");
    }

    [Fact]
    public async Task A_share_of_a_player_who_bet_another_gate_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(
            db,
            pop => $"INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet) VALUES ({pop.Pop.Id}, {pop.C.Id}, 'c', 20000, 0, true); "
                + JackpotResharing.Sql(pop.Pop.Id, pop.Pop.Amount!.Value, (pop.A.Id, 10_000), (pop.B.Id, 30_000), (pop.C.Id, 20_000)),
            rows: 4);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BauCuaPopSharedEveryWalletOnItsGate, played.Pop.Id, $"player {played.C.Id} bet 0 on the gate, its real player's share holds a stake of 20000");
    }

    [Fact]
    public async Task A_share_of_another_stake_than_the_players_on_the_gate_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(
            db, pop => JackpotResharing.Sql(pop.Pop.Id, pop.Pop.Amount!.Value, (pop.A.Id, 10_001), (pop.B.Id, 30_000)), rows: 2);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BauCuaPopSharedEveryWalletOnItsGate, played.Pop.Id, $"player {played.A.Id} bet 10000 on the gate, its real player's share holds a stake of 10001");
    }

    [Fact]
    public async Task Two_players_on_the_popped_gate_with_another_stake_are_reported_in_their_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(
            db, pop => JackpotResharing.Sql(pop.Pop.Id, pop.Pop.Amount!.Value, (pop.A.Id, 10_001), (pop.B.Id, 30_001)), rows: 2);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        // a was made before b: the lower id first, on the same pop.
        Assert.True(played.A.Id < played.B.Id);
        Assert.Collection(
            report.Violations,
            v => Assert.Contains($"player {played.A.Id} bet 10000 on the gate, its real player's share holds a stake of 10001", v.Detail, StringComparison.Ordinal),
            v => Assert.Contains($"player {played.B.Id} bet 30000 on the gate, its real player's share holds a stake of 30001", v.Detail, StringComparison.Ordinal));
        Assert.All(report.Violations, v => Assert.Equal((ReconciliationCheck.BauCuaPopSharedEveryWalletOnItsGate, (long?)played.Pop.Id), (v.Check, v.Subject)));
    }

    /// <summary>
    /// A round of 2012 that popped an ask of Crab: a on Crab 10,000 and Deer 5,000, b on Crab 30,000, c on Fish 20,000. Closed — the
    /// pop shares a's 10,000 and b's 30,000 and lays the four cells on Crab —, then <paramref name="beforeSettlement"/> (if any)
    /// rewrites <paramref name="rows"/> rows as the owner, and the round settles: the shares paid as they stand, then the round.
    /// </summary>
    private static async Task<Played> PopAsync(TestDatabase db, Func<Played, string>? beforeSettlement, int rows = 1)
    {
        var played = await PlayAsync(db, Crab, beforeSettlement, rows);
        Assert.Equal(JackpotPopStatus.Popped, played.Pop.Status);
        return played;
    }

    /// <summary>
    /// The round of <see cref="PopAsync"/> with the ask on <paramref name="askedGate"/>: Crab pops, a gate nobody bet (Shrimp) is
    /// cancelled at the close and the cells stay as drawn — Fish, Gourd, Crab, Deer.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db, int askedGate, Func<Played, string>? beforeSettlement, int rows = 1)
    {
        var world = await BauCuaWorld.CreateAsync(db, Ct, FourReels, ReelLayout.Four);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, FishGourdCrabDeer, Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(2), Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(a, 1, (Crab, 10_000), (Deer, 5_000)),
            BauCuaWorld.Request(b, 1, (Crab, 30_000)),
            BauCuaWorld.Request(c, 1, (Fish, 20_000)));
        Assert.True((await new BauCuaJackpotAsker(db.App, [16, 12, FourReels], [16, FourReels], [FourReels]).AskAsync(FourReels, askedGate, "owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        var pop = (await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Jackpot!;
        var played = new Played(pop, round.Id, a, b, c);
        if (beforeSettlement is not null)
        {
            await CorruptAsync(db, beforeSettlement(played), rows);
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        return played;
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>The round's four cells, as a close that laid them wrongly would have left them.</summary>
    private static string LayCells(long roundId, int first, int second, int third, int fourth) =>
        $"UPDATE game.baucua_round SET reel1 = {first}, reel2 = {second}, reel3 = {third}, reel4 = {fourth} WHERE id = {roundId}";

    private static Task<string> CellsAsync(TestDatabase db, long roundId) =>
        db.ScalarAsync<string>($"SELECT concat_ws(' ', reel1, reel2, reel3, reel4) FROM game.baucua_round WHERE id = {roundId}");

    /// <summary>Rewrites shares or a round as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql, int rows)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(rows, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>One violation, of <paramref name="check"/>, on <paramref name="subject"/>, saying <paramref name="said"/>, and logged as an error.</summary>
    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long subject, string said)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)subject), (violation.Check, violation.Subject));
        Assert.Contains(said, violation.Detail, StringComparison.Ordinal);
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private sealed record Played(JackpotPop Pop, long RoundId, TestPlayer A, TestPlayer B, TestPlayer C);
}
