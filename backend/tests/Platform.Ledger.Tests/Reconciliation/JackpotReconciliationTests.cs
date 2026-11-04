using Games.RongHo;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.RongHo;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of the shared jackpot's real players' shares (docs/THIET-KE-HU.md §9), against a Rồng Hổ pop played
/// through the real store — a wallet on the popped gate beside the virtual table's names, its share paid by the house before
/// the round's settlement. Each check gets its own break — a transfer no pop would post, a pop left unpaid, a share rewritten
/// as the OWNER — and must report exactly it: the right check, the right subject, nothing spurious.
/// </summary>
public sealed class JackpotReconciliationTests(PostgresFixture fixture)
{
    private static readonly Coup DragonOnABlackKing = RongHoWorld.Deal("ks", "9h");

    // Two names the virtual table showed on Hổ (gate 2), and the table's whole stake.
    private static readonly JackpotClose Shown = new(
        200_000,
        new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [2] = [new JackpotStake(7_000_000_001, "Thu Trang", 30_000), new JackpotStake(7_000_000_002, "Hoang Nam", 10_000)],
        });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pop_shared_with_a_wallet_and_paid_before_the_settlement_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PopAsync(db, settle: true);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
    }

    /// <summary>A transfer referenced to the pop that is not its shares — here one coin more to the wallet — is reported, the pop's own transfer is not.</summary>
    [Fact]
    public async Task A_transfer_referenced_to_a_pop_that_is_not_its_real_players_shares_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, settle: true);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var forged = await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:jackpot:forged"),
                TransactionKind.Transfer,
                [new Posting(played.Player.Main, 1), new Posting(house, -1)],
                new LedgerReference(LedgerReferenceKind.JackpotPop, played.Pop.Id)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.JackpotPopPaidItsRealPlayers, forged.TransactionId);
    }

    /// <summary>A pop its real players shared, decided long ago, whose round never settled — its shares never paid — is reported.</summary>
    [Fact]
    public async Task A_pop_whose_real_players_were_never_paid_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, settle: false);
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET decided_at = decided_at - interval '11 minutes' WHERE id = {played.Pop.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.JackpotRealPlayersPaidInTime, played.Pop.Id);
    }

    /// <summary>A wallet's share that does not hold what the wallet bet on the popped gate is reported (the transfer itself still matches the share).</summary>
    [Fact]
    public async Task A_wallet_on_the_popped_gate_whose_share_is_not_its_stake_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, settle: true);
        await CorruptAsync(db, $"UPDATE game.jackpot_share SET stake = stake + 1 WHERE pop_id = {played.Pop.Id} AND player_id = {played.Player.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RongHoPopSharedEveryWalletOnItsGate, played.Pop.Id);
    }

    /// <summary>A real player's share of someone who never bet the popped gate (nothing paid on it) is reported.</summary>
    [Fact]
    public async Task A_real_players_share_of_someone_who_did_not_bet_the_gate_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PopAsync(db, settle: true);
        var stranger = await played.World.Players.PlayerAsync(1_000, Ct);
        await CorruptAsync(db, $"INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet) VALUES ({played.Pop.Id}, {stranger.Id}, 'stranger', 1000, 0, true)");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RongHoPopSharedEveryWalletOnItsGate, played.Pop.Id);
    }

    /// <summary>
    /// A round of Rồng Hổ that popped an ask of Hổ: a player betting 10,000 there beside the virtual table's names
    /// (<see cref="Shown"/>), the round closed and, when <paramref name="settle"/>, settled — the share paid first.
    /// </summary>
    private static async Task<Played> PopAsync(TestDatabase db, bool settle)
    {
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct)).Stands);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(player, 1, (Gate.Tiger, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);
        Assert.Equal(JackpotPopStatus.Popped, closed.Jackpot?.Status);
        if (settle)
        {
            Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        }

        return new Played(world, closed.Jackpot!, player);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>Rewrites rows as the database owner, triggers off — the only way such a state can arise.</summary>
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

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long subject)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)subject), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private sealed record Played(RongHoWorld World, JackpotPop Pop, TestPlayer Player);
}
