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
/// shares, so the payment follows the shares — as a close that shared wrongly would have it — and only this check can see it. Each is
/// reported on the pop, by this check alone.
/// </summary>
public sealed class BauCuaPopReconciliationTests(PostgresFixture fixture)
{
    private const short FourReels = 2012;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Deer = (int)Animal.Deer;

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
        // The check read the pop: three players on its gate's two sides — a and b on Crab, c beside it on Fish.
        Assert.Equal(
            $"{played.A.Id}:10000 {played.B.Id}:30000",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(player_id || ':' || stake, ' ' ORDER BY player_id) FROM game.jackpot_share WHERE pop_id = {played.Pop.Id} AND wallet"));
    }

    [Fact]
    public async Task A_player_on_the_popped_gate_left_without_a_share_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, pop => $"DELETE FROM game.jackpot_share WHERE pop_id = {pop.Pop.Id} AND player_id = {pop.B.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, played.Pop.Id, $"player {played.B.Id} bet 30000 on the gate, its real player's share holds a stake of 0");
    }

    [Fact]
    public async Task A_share_of_a_player_who_bet_another_gate_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(
            db,
            pop => $"INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet) VALUES ({pop.Pop.Id}, {pop.C.Id}, 'c', 20000, 1000, true)");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, played.Pop.Id, $"player {played.C.Id} bet 0 on the gate, its real player's share holds a stake of 20000");
    }

    [Fact]
    public async Task A_share_of_another_stake_than_the_players_on_the_gate_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, pop => $"UPDATE game.jackpot_share SET stake = stake + 1 WHERE pop_id = {pop.Pop.Id} AND player_id = {pop.A.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, played.Pop.Id, $"player {played.A.Id} bet 10000 on the gate, its real player's share holds a stake of 10001");
    }

    /// <summary>
    /// A round of 2012 that popped an ask of Crab: a on Crab 10,000 and Deer 5,000, b on Crab 30,000, c on Fish 20,000. Closed — the
    /// pop shares a's 10,000 and b's 30,000 —, then <paramref name="beforeSettlement"/> (if any) rewrites the shares as the owner, and
    /// the round settles: the shares paid as they stand, then the round.
    /// </summary>
    private static async Task<Played> PopAsync(TestDatabase db, Func<Played, string>? beforeSettlement)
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
        Assert.True((await new BauCuaJackpotAsker(db.App, [16, 12, FourReels], [16, FourReels], [FourReels]).AskAsync(FourReels, Crab, "owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        var pop = (await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Jackpot!;
        Assert.Equal(JackpotPopStatus.Popped, pop.Status);
        var played = new Played(pop, a, b, c);
        if (beforeSettlement is not null)
        {
            await CorruptAsync(db, beforeSettlement(played));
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

    /// <summary>Rewrites a share as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>One violation, of this check, on the pop, saying <paramref name="said"/>, and logged as an error.</summary>
    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, long popId, string said)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((ReconciliationCheck.BauCuaPopSharedEveryWalletOnItsGate, (long?)popId), (violation.Check, violation.Subject));
        Assert.Contains(said, violation.Detail, StringComparison.Ordinal);
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private sealed record Played(JackpotPop Pop, TestPlayer A, TestPlayer B, TestPlayer C);
}
