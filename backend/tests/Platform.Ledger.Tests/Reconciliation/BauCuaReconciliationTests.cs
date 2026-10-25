using Games.BauCua;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Bầu Cua's rounds (docs/THIET-KE-BAU-CUA.md §4.9), against rounds played through the real
/// store. Each check gets its own break — a ledger transaction no round would post, or a row rewritten as the OWNER — and
/// must report exactly it: the right check, the right round, nothing spurious.
/// </summary>
public sealed class BauCuaReconciliationTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;

    // Deer, fish and shrimp show once each (each pays 2x); gourd, rooster and crab show on no die (they lose).
    private static readonly Dice OneEach = new(Animal.Deer, Animal.Fish, Animal.Shrimp);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.baucua_round"));
        Assert.Equal(110_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BauCuaRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:baucua:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, OneEach, Ct);
        await played.World.BetAsync(live.Id, Ct, BauCuaWorld.Request(played.Loser, 1, (Gourd, 2_000)));
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BauCuaRoundEscrow, live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:baucua:live", escrow, played.Loser.Main, 1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaLiveRoundEscrowHoldsItsBets, live.Id);
    }

    [Fact]
    public async Task A_position_that_is_not_the_sum_of_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.baucua_round_player SET stake = stake + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaPositionsEqualTheirBets, played.Settled.Id);
    }

    [Theory]
    [InlineData("UPDATE game.baucua_round_player SET returned = returned + 1 WHERE round_id = {0} AND player_id = {1}")]
    [InlineData("UPDATE game.baucua_round_player SET returned = NULL WHERE round_id = {0} AND player_id = {2}")]
    public async Task A_settled_round_that_did_not_pay_each_player_its_stored_return_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, rewrite, played.Settled.Id, played.Winner.Id, played.Loser.Id));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    /// <summary>The status moved without the money: every stake still in escrow, nobody refunded.</summary>
    [Fact]
    public async Task A_round_marked_refunded_whose_money_never_moved_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, OneEach, Ct);
        await played.World.BetAsync(live.Id, Ct, BauCuaWorld.Request(played.Loser, 1, (Gourd, 2_000)));
        await CorruptAsync(db, $"UPDATE game.baucua_round SET status = 4, closed_at = now(), voided_at = now() WHERE id = {live.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(report, log, live.Id, ReconciliationCheck.BauCuaEndedRoundEscrowIsEmpty, ReconciliationCheck.BauCuaRoundPaidEachPlayerItsReturn);
    }

    /// <summary>A settlement that keeps failing leaves the round closed past its time: the game stands still.</summary>
    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, OneEach, Ct);
        await played.World.BetAsync(live.Id, Ct, BauCuaWorld.Request(played.Loser, 1, (Gourd, 2_000)));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await played.World.Store.CloseAsync(played.Lease, live.Id, Ct));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromMinutes(3), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaGameKeepsItsSchedule, live.Id);
    }

    /// <summary>
    /// One round settled — the winner on Deer (10,000 back 20,000 at one match), the loser on Gourd (5,000, no match) — and
    /// one refunded (the loser's 1,000 back): what every check above breaks from.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.BettingAsync(lease, OneEach, Ct);
        await world.BetAsync(settled.Id, Ct, BauCuaWorld.Request(winner, 1, (Deer, 10_000)), BauCuaWorld.Request(loser, 1, (Gourd, 5_000)));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Ct));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));

        var refunded = await world.BettingAsync(lease, OneEach, Ct);
        await world.BetAsync(refunded.Id, Ct, BauCuaWorld.Request(loser, 1, (Gourd, 1_000)));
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

    private sealed record Played(BauCuaWorld World, BauCuaLease Lease, BauCuaRoundRecord Settled, BauCuaRoundRecord Refunded, TestPlayer Winner, TestPlayer Loser);
}
