using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Aviator's rounds (docs/THIET-KE-AVIATOR.md §6.5), against rounds played through the real store. Each
/// check gets its own break, a ledger transaction no round would post or a row rewritten as the OWNER, and must report exactly it.
/// </summary>
public sealed class AviatorReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.aviator_round"));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.AviatorRoundEscrow, played.Settled, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:aviator:ended", played.Player.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.AviatorEndedRoundIsEmpty, played.Settled);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_open_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, Ct);
        await played.World.Store.PlaceBetAsync(AviatorWorld.Bet(played.Player, 1, 5_000), Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.AviatorRoundEscrow, live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:aviator:live", played.Player.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        // The extra hundred is on nobody's bet: both the escrow and the player's books say so.
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.AviatorLiveRoundEscrowHoldsItsOpenBets && v.Subject == live.Id);
        Assert.NotEmpty(log.Records);
    }

    [Fact]
    public async Task A_cash_out_paid_other_than_its_bet_says_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.aviator_bet SET cash_rate = cash_rate + 1, won = floor(stake::numeric * (cash_rate + 1) / 100) WHERE id = {played.CashedBet}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.AviatorRoundPaidEachPlayerItsBets && v.Subject == played.Settled);
    }

    [Fact]
    public async Task A_hand_cash_out_after_the_crash_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.aviator_bet SET cashed_at = (SELECT crash_at + interval '1 second' FROM game.aviator_round WHERE id = {played.Settled}) WHERE id = {played.CashedBet}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.AviatorCashOutIsWithinTheFlight, played.CashedBet);
    }

    [Fact]
    public async Task A_round_left_live_past_a_full_flight_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, Ct);
        await played.World.ShiftAsync(live.Id, TimeSpan.FromHours(2), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.AviatorGameKeepsItsSchedule, live.Id);
    }

    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var other = await world.Players.PlayerAsync(1_000_000, Ct);

        // A settled round: a hand's cash-out, an automatic one the crash paid, a lost one.
        var settled = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_001, 150), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(other, 1, 20_000), Ct);
        await world.LiftAsync(lease, settled.Id, 300, flownMs: 3_000, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);
        var cashedBet = (await world.BetRowAsync(settled.Id, player.Id, 1, Ct)).Id;
        await world.CrashAsync(lease, settled.Id, Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(5), Ct);

        // A round voided in the air: a cash-out stays, an open bet comes back.
        var voided = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(other, 1, 20_000), Ct);
        await world.LiftAsync(lease, voided.Id, 900, flownMs: 2_000, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);
        await using (var expire = db.Admin.CreateCommand("UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = 2506"))
        {
            await expire.ExecuteNonQueryAsync(Ct);
        }

        var successor = await world.LeaseAsync("host-b", Ct);
        Assert.True(await world.Store.FreezeAbsentAsync(successor, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(successor, voided.Id, Ct));
        await world.ShiftAsync(voided.Id, TimeSpan.FromSeconds(5), Ct);
        return new Played(world, successor, settled.Id, voided.Id, player, cashedBet);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    private static async Task CorruptAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var corrupt = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.True(await corrupt.ExecuteNonQueryAsync(Ct) >= 1);
        }

        await transaction.CommitAsync(Ct);
    }

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long subject)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)subject), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private sealed record Played(AviatorWorld World, AviatorLease Lease, long Settled, long Voided, TestPlayer Player, long CashedBet);
}
