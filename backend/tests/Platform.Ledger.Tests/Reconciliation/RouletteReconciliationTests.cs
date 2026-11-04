using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Roulette;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Roulette's rounds (docs/THIET-KE-ROULETTE.md §4.11), against rounds played through the real store — a
/// cancel in them, so what a cancel writes is reconciled too. Each check gets its own break — a ledger transaction no round would
/// post, or a row rewritten as the OWNER — and must report exactly it: the right check, the right round, nothing spurious.
/// </summary>
public sealed class RouletteReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_cancelled_and_refunded_rounds_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.roulette_round"));
        // The winner: 3,000 cancelled, then 1,000 on red won on 1 (2,000 back).
        Assert.Equal(101_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RouletteRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:roulette:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RouletteEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_live_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RouletteRoundEscrow, played.Live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:roulette:live", played.Winner.Main, escrow, 1_000), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RouletteLiveRoundEscrowHoldsItsBets && v.Subject == played.Live.Id);
    }

    [Fact]
    public async Task A_position_that_is_not_the_sum_of_its_live_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.roulette_round_player SET stake = stake + 1000, returned = returned + 2000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RoulettePositionsEqualTheirBets && v.Subject == played.Settled.Id);
    }

    [Fact]
    public async Task A_bet_uncancelled_behind_the_books_back_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.roulette_bet SET cancelled_by = NULL WHERE round_id = {played.Settled.Id} AND cancelled_by IS NOT NULL");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RouletteCancelsEqualTheirBets && v.Subject == played.Settled.Id);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RoulettePositionsEqualTheirBets && v.Subject == played.Settled.Id);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RouletteGateTotalsEqualTheBets && v.Subject == played.Settled.Id);
    }

    /// <summary>A number rewritten behind the books: the money agrees with the stored returns, and only settling again can tell. 1 came and paid red; 2 would have paid black.</summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_number_gives_is_reported_though_the_money_agrees_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.roulette_round SET result = 2 WHERE id = {played.Settled.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var violation = Assert.Single(report.Violations);
        Assert.Equal(ReconciliationCheck.RouletteRoundGotWhatItsNumberSays, violation.Check);
        Assert.Equal(played.Settled.Id, violation.Subject);
    }

    [Fact]
    public async Task A_cancel_that_says_more_than_it_gave_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.roulette_cancel SET amount = amount + 1000 WHERE round_id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RouletteCancelsEqualTheirBets, played.Settled.Id);
    }

    [Fact]
    public async Task A_gate_total_that_is_not_its_live_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.roulette_round_gate SET stake = stake + 1000 WHERE round_id = {played.Settled.Id} AND gate = {RouletteWorld.Red}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RouletteGateTotalsEqualTheBets, played.Settled.Id);
    }

    [Theory]
    [InlineData("returned = returned + 1000")]
    [InlineData("cancelled = cancelled + 1000")]
    public async Task A_settled_round_whose_ledger_did_not_move_as_its_positions_say_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.roulette_round_player SET {rewrite} WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RouletteRoundPaidEachPlayerItsReturn && v.Subject == played.Settled.Id);
    }

    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Live.Id, TimeSpan.FromHours(1), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RouletteGameKeepsItsSchedule && v.Subject == played.Live.Id);
    }

    private sealed record Played(RouletteWorld World, RouletteRoundRecord Settled, RouletteRoundRecord Voided, RouletteRoundRecord Live, TestPlayer Winner);

    /// <summary>A settled round with a cancel, a refunded round with a cancel, and a round still taking bets.</summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.BettingAsync(lease, Ct);
        await world.BetAsync(settled.Id, Ct, RouletteWorld.Request(winner, 1, (RouletteWorld.Red, 3_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(settled.Id, winner), Ct);
        await world.BetAsync(settled.Id, Ct, RouletteWorld.Request(winner, 2, (RouletteWorld.Red, 1_000)), RouletteWorld.Request(loser, 1, (RouletteWorld.Black, 2_000)));
        await world.CloseAndSettleOnAsync(lease, settled.Id, 1, Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);

        var voided = await world.BettingAsync(lease, Ct);
        await world.BetAsync(voided.Id, Ct, RouletteWorld.Request(loser, 1, (1, 2_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(voided.Id, loser), Ct);
        await world.BetAsync(voided.Id, Ct, RouletteWorld.Request(loser, 2, (2, 4_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        var live = await world.BettingAsync(lease, Ct);
        await world.BetAsync(live.Id, Ct, RouletteWorld.Request(loser, 1, (5, 1_000)));
        return new Played(world, settled, voided, live, winner);
    }

    /// <summary>Rewrites a row as the OWNER, the triggers off: damage no code path could do.</summary>
    private static async Task RewriteAsync(TestDatabase db, string statement)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(statement, connection, transaction))
        {
            Assert.True(await command.ExecuteNonQueryAsync(Ct) >= 1, statement);
        }

        await transaction.CommitAsync(Ct);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long roundId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)roundId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }
}
