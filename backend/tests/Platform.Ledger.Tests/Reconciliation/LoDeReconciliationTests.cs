using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Lô Đề's draws (docs/THIET-KE-LO-DE.md §10), against draws played through the real store.
/// Each check gets its own break — a ledger transaction no draw would post, or a row rewritten as the OWNER — and must
/// report exactly it: the right check, the right draw, nothing spurious.
/// </summary>
public sealed class LoDeReconciliationTests(PostgresFixture fixture)
{
    // The North's catalog (V132).
    private const short Lo2 = 1;
    private const short DeDacBiet = 9;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_draws_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.lode_draw"));
        // The winner's đề 75 paid 98,000 for 1,000; the loser's lô 12 cost 27,000 and its void gave the 1,000 back.
        Assert.Equal(100_000 - 1_000 + 98_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
        Assert.Equal(100_000 - 27_000, await played.World.BalanceAsync(played.Loser.Main, Ct));
    }

    [Fact]
    public async Task An_ended_draw_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.LoDeDrawEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:lode:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.LoDeEndedDrawEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_draw_whose_escrow_is_not_its_tickets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, LoDeWorld.Plan(), Ct);
        Assert.True((await played.World.Store.SellAsync(LoDeWorld.Order(played.Loser, live.Id, DeDacBiet, 2_000, 2_000, "75"), Ct)).IsSold);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.LoDeDrawEscrow, live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:lode:live", escrow, played.Loser.Main, 1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.LoDeLiveDrawEscrowHoldsItsTickets, live.Id);
    }

    /// <summary>
    /// A winner's stored return one coin above what it was paid: the payment, the house's share and the sheet all disagree
    /// with it — each check says so of the same draw.
    /// </summary>
    [Fact]
    public async Task A_settled_draw_whose_stored_return_is_not_what_it_paid_is_reported_by_every_check_it_breaks()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.lode_ticket SET returned = returned + 1 WHERE draw_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(
            report,
            log,
            played.Settled.Id,
            ReconciliationCheck.LoDeDrawPaidEachBuyerItsReturn,
            ReconciliationCheck.LoDeHouseTookWhatTheDrawLeft,
            ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays);
    }

    /// <summary>A loser's result erased from a settled draw: its buyer is not settled, and the sheet gives it a result.</summary>
    [Fact]
    public async Task A_settled_draw_with_a_ticket_without_its_result_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.lode_ticket SET returned = NULL, hits = NULL WHERE draw_id = {played.Settled.Id} AND player_id = {played.Loser.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(
            report,
            log,
            played.Settled.Id,
            ReconciliationCheck.LoDeDrawPaidEachBuyerItsReturn,
            ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays);
    }

    /// <summary>
    /// The returns stored and paid agree with each other — but not with the sheet: what only settling the draw again by the
    /// family's rules can see (review round 1, MEDIUM). The special prize rewritten from 74175 to 74174: the winner's đề 75
    /// is a loser by its sheet, and every other check still holds.
    /// </summary>
    [Fact]
    public async Task A_settled_draw_whose_stored_returns_are_not_its_sheets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.lode_draw SET sheet[1] = '74174' WHERE id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays, played.Settled.Id);
    }

    /// <summary>house_capital moved on a draw's reference beyond what the draw left — to someone who bought nothing.</summary>
    [Fact]
    public async Task A_settled_draw_that_did_not_give_the_house_what_it_left_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var stranger = await played.World.Players.PlayerAsync(0, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:lode:house"),
                TransactionKind.Settle,
                [new Posting(house, -500), new Posting(stranger.Main, 500)],
                new LedgerReference(LedgerReferenceKind.LoDeDraw, played.Settled.Id)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.LoDeHouseTookWhatTheDrawLeft, played.Settled.Id);
    }

    /// <summary>The status moved without the money: every ticket's cost still in escrow, nobody refunded.</summary>
    [Fact]
    public async Task A_draw_marked_refunded_whose_money_never_moved_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, LoDeWorld.Plan(), Ct);
        Assert.True((await played.World.Store.SellAsync(LoDeWorld.Order(played.Loser, live.Id, DeDacBiet, 2_000, 2_000, "75"), Ct)).IsSold);
        await CorruptAsync(db, $"UPDATE game.lode_draw SET status = 4, closed_at = now(), voided_at = now() WHERE id = {live.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(report, log, live.Id, ReconciliationCheck.LoDeEndedDrawEscrowIsEmpty, ReconciliationCheck.LoDeDrawPaidEachBuyerItsReturn);
    }

    /// <summary>
    /// A draw waiting for the state's results that is neither settled nor voided a day past its time: its money sits in its escrow.
    /// </summary>
    [Fact]
    public async Task A_draw_still_live_long_after_it_was_due_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, LoDeWorld.Plan(), Ct);
        Assert.True((await played.World.Store.SellAsync(LoDeWorld.Order(played.Loser, live.Id, DeDacBiet, 2_000, 2_000, "75"), Ct)).IsSold);
        await played.World.MakeDueAsync(live.Id, cancellationToken: Ct);
        Assert.True(await played.World.Store.CloseAsync(played.Lease, live.Id, chooser: null, Ct));
        await CorruptAsync(
            db,
            $"UPDATE game.lode_draw SET opens_at = now() - interval '26 hours', closes_at = now() - interval '25 hours', settles_at = now() - interval '25 hours', closed_at = now() - interval '25 hours' WHERE id = {live.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.LoDeGameKeepsItsSchedule, live.Id);
        // A late draw is the operator's to see, and holds no other game's compaction up (review round 1, LOW).
        Assert.True(ReconciliationChecks.IsOperational(ReconciliationCheck.LoDeGameKeepsItsSchedule));
    }

    /// <summary>
    /// One draw settled — the winner's đề 75 (1,000 back 98,000), the loser's lô 12 (27,000) — and one refunded (the loser's
    /// đề of 1,000 back): what every check above breaks from.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);
        var settled = await world.OpenAsync(lease, LoDeWorld.Plan(LoDeWorld.Day.AddDays(-2)), Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(winner, settled.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(loser, settled.Id, Lo2, 1_000, 27_000, "12"), Ct)).IsSold);
        await world.MakeDueAsync(settled.Id, cancellationToken: Ct);
        await world.CloseOnAsync(lease, settled, cancellationToken: Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));
        var refunded = await world.OpenAsync(lease, LoDeWorld.Plan(LoDeWorld.Day.AddDays(-1)), Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(loser, refunded.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        return new Played(world, lease, settled, refunded, winner, loser);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the draws' balance changes.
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

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long drawId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)drawId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private static void AssertExactly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, long drawId, params ReconciliationCheck[] checks)
    {
        Assert.Equal(
            checks.Select(c => $"{c} {drawId}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));
        Assert.All(
            report.Violations,
            violation => Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal)));
    }

    private sealed record Played(LoDeWorld World, LoDeLease Lease, LoDeDrawRecord Settled, LoDeDrawRecord Refunded, TestPlayer Winner, TestPlayer Loser);
}
