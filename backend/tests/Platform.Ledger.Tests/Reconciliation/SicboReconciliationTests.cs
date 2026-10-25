using Games.Sicbo;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Sicbo's rounds (docs/THIET-KE-SICBO.md §4.9), against rounds played through the real store.
/// Each check gets its own break — a ledger transaction no round would post, or a row rewritten as the OWNER — and must
/// report exactly it: the right check, the right round, nothing spurious.
/// </summary>
public sealed class SicboReconciliationTests(PostgresFixture fixture)
{
    private const int Tai = 3;
    private const int Xiu = 4;

    // 2-2-5: nine, Xỉu wins, Tài loses.
    private static readonly Dice Nine = new(2, 2, 5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.sicbo_round"));
        Assert.Equal(110_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.SicboRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:sicbo:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.SicboEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, SicboWorld.Draw(Nine), Ct);
        await played.World.BetAsync(live.Id, Ct, SicboWorld.Request(played.Loser, 1, (Tai, 2_000)));
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.SicboRoundEscrow, live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:sicbo:live", escrow, played.Loser.Main, 1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.SicboLiveRoundEscrowHoldsItsBets, live.Id);
    }

    [Fact]
    public async Task A_position_that_is_not_the_sum_of_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.sicbo_round_player SET stake = stake + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.SicboPositionsEqualTheirBets, played.Settled.Id);
    }

    [Theory]
    [InlineData("UPDATE game.sicbo_round_player SET returned = returned + 1 WHERE round_id = {0} AND player_id = {1}")]
    [InlineData("UPDATE game.sicbo_round_player SET returned = NULL WHERE round_id = {0} AND player_id = {2}")]
    public async Task A_settled_round_that_did_not_pay_each_player_its_stored_return_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, rewrite, played.Settled.Id, played.Winner.Id, played.Loser.Id));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.SicboRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    /// <summary>The status moved without the money (review round 1, HIGH-1): every stake still in escrow, nobody refunded.</summary>
    [Fact]
    public async Task A_round_marked_refunded_whose_money_never_moved_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, SicboWorld.Draw(Nine), Ct);
        await played.World.BetAsync(live.Id, Ct, SicboWorld.Request(played.Loser, 1, (Tai, 2_000)));
        await CorruptAsync(db, $"UPDATE game.sicbo_round SET status = 4, closed_at = now(), voided_at = now() WHERE id = {live.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(report, log, live.Id, ReconciliationCheck.SicboEndedRoundEscrowIsEmpty, ReconciliationCheck.SicboRoundPaidEachPlayerItsReturn);
    }

    /// <summary>A settlement that keeps failing leaves the round closed past its time: the game stands still (review round 1, HIGH-1).</summary>
    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, SicboWorld.Draw(Nine), Ct);
        await played.World.BetAsync(live.Id, Ct, SicboWorld.Request(played.Loser, 1, (Tai, 2_000)));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await played.World.Store.CloseAsync(played.Lease, live.Id, Ct));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromMinutes(3), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.SicboGameKeepsItsSchedule, live.Id);
    }

    /// <summary>
    /// One round settled — the winner on Xỉu (10,000 back 20,000), the loser on Tài (5,000) — and one refunded (the loser's
    /// 1,000 back): what every check above breaks from.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.BettingAsync(lease, SicboWorld.Draw(Nine), Ct);
        await world.BetAsync(settled.Id, Ct, SicboWorld.Request(winner, 1, (Xiu, 10_000)), SicboWorld.Request(loser, 1, (Tai, 5_000)));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Ct));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));

        var refunded = await world.BettingAsync(lease, SicboWorld.Draw(Nine), Ct);
        await world.BetAsync(refunded.Id, Ct, SicboWorld.Request(loser, 1, (Tai, 1_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        return new Played(world, lease, settled, refunded, winner, loser);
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

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long roundId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)roundId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private static void AssertExactly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, long roundId, params ReconciliationCheck[] checks)
    {
        Assert.Equal(
            checks.Select(c => $"{c} {roundId}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));
        Assert.All(
            report.Violations,
            violation => Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal)));
    }

    private sealed record Played(SicboWorld World, SicboLease Lease, SicboRoundRecord Settled, SicboRoundRecord Refunded, TestPlayer Winner, TestPlayer Loser);
}
