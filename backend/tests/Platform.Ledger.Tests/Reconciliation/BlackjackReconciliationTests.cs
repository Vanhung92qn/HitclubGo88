using Games.Blackjack;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Blackjack;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Blackjack.BlackjackWorld;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Blackjack's rounds (docs/THIET-KE-BLACKJACK.md §8), against rounds played through the real store. Each check gets its own
/// break — a ledger transaction no round would post, or a row rewritten as the OWNER — and must report exactly it: the right check, the right round.
/// </summary>
public sealed class BlackjackReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_of_every_shape_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);

        var report = await Reconciler(db).Reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // It saw them: settled, and voided.
        Assert.Equal("6,6,8", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.blackjack_round WHERE room = 2"));
        Assert.True(played.Settled > 0);
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BlackjackRoundEscrow, played.Settled, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:blackjack:ended", played.Player.Main, escrow, 100), Ct);
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BlackjackEndedRoundEscrowIsEmpty, played.Settled);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_what_stands_in_it_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, cancellationToken: Ct);
        await played.World.BetAsync(live, played.Player, 1_000, cancellationToken: Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BlackjackRoundEscrow, live, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:blackjack:live", escrow, played.Player.Main, 1), Ct);
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BlackjackLiveRoundEscrowHoldsWhatStands, live);
    }

    [Theory]
    [InlineData("UPDATE game.blackjack_round_player SET stake = stake + 1 WHERE round_id = {0}")]
    [InlineData("UPDATE game.blackjack_round_player SET returned = returned + 1 WHERE round_id = {0}")]
    public async Task A_row_that_does_not_say_what_the_ledger_moved_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, rewrite, played.Settled));
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.BlackjackRoundMoneyIsWhatItsRowsSay && violation.Subject == played.Settled);
        Assert.NotEmpty(log.Records);
    }

    [Fact]
    public async Task A_hand_paid_otherwise_than_the_rules_say_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.blackjack_hand SET returned = bet * 3 WHERE round_id = {played.Settled}");
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.BlackjackRoundPaidByTheRules && violation.Subject == played.Settled);
        Assert.NotEmpty(log.Records);
    }

    // The rows made to agree among themselves and with what a row says it paid: only the cards tell. 16 against 19 written as won; the pair bet that pays 12 times written as 24; 8 8 written as no pair.
    [Theory]
    [InlineData("UPDATE game.blackjack_hand SET result = 3, returned = bet * 2 WHERE round_id = {0} AND result = 1")]
    [InlineData("UPDATE game.blackjack_pair_bet SET returned = returned * 2 WHERE round_id = {0}")]
    [InlineData("UPDATE game.blackjack_pair_bet SET won = false, returned = 0 WHERE round_id = {0}")]
    public async Task A_row_at_odds_with_the_cards_is_reported_though_it_adds_up(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, rewrite, played.Settled));

        // Each player's returned follows its hands and pairs, so that nothing but the cards is wrong in the check's eyes.
        await CorruptAsync(db, $"""
            UPDATE game.blackjack_round_player AS p
               SET returned = (SELECT coalesce(sum(h.returned), 0) FROM game.blackjack_hand AS h WHERE h.round_id = p.round_id AND h.player_id = p.player_id)
                            + (SELECT coalesce(sum(b.returned), 0) FROM game.blackjack_pair_bet AS b WHERE b.round_id = p.round_id AND b.bettor_id = p.player_id)
             WHERE p.round_id = {played.Settled}
            """);
        var (reconciler, _) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.BlackjackRoundPaidByTheRules && violation.Subject == played.Settled);
    }

    [Fact]
    public async Task A_round_still_live_long_after_its_clock_is_reported_as_operations()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, cancellationToken: Ct);
        await CorruptAsync(db, $"UPDATE game.blackjack_round SET phase_ends_at = now() - interval '1 hour' WHERE id = {live}");
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BlackjackGameKeepsItsSchedule, live);
        Assert.True(ReconciliationChecks.IsOperational(ReconciliationCheck.BlackjackGameKeepsItsSchedule));
    }

    /// <summary>A blackjack, a pair hit, a surrender, a settled round, and a voided one.</summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(100_000, cancellationToken: Ct);
        var other = await world.SeatedAsync(100_000, cancellationToken: Ct);

        // A K (a blackjack) and 8 8 (a pair the first bet on) against 10 9.
        var settled = await world.OpenAsync(lease, cancellationToken: Ct);
        await world.BetAsync(settled, player, 2_000, cancellationToken: Ct);
        await world.BetAsync(settled, other, 1_000, cancellationToken: Ct);
        await world.PairAsync(settled, player, other, 1_000, Ct);
        await world.DealAsync(lease, settled, new Stacked(C(1), C(8), C(10), C(13), C(8, 1), C(9)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, settled, cancellationToken: Ct);
        await world.MoveAsync(settled, other, MoveKind.Stand, cancellationToken: Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled, Room, new Stacked(), Ct));
        await db.Admin.CreateCommand($"UPDATE game.blackjack_round SET ends_at = clock_timestamp() - interval '1 second' WHERE id = {settled}").ExecuteNonQueryAsync(Ct);

        // A surrender beside a doubled hand and an insurance-free dealer.
        var second = await world.OpenAsync(lease, cancellationToken: Ct);
        await world.BetAsync(second, player, 1_000, cancellationToken: Ct);
        await world.BetAsync(second, other, 1_000, cancellationToken: Ct);
        await world.DealAsync(lease, second, new Stacked(C(9), C(5), C(10), C(7), C(6), C(8)), cancellationToken: Ct);
        await world.MoveAsync(second, player, MoveKind.Surrender, cancellationToken: Ct);
        await world.EndCheckingAsync(lease, second, cancellationToken: Ct);
        await world.MoveAsync(second, other, MoveKind.DoubleDown, Stacked.After([C(9), C(5), C(10), C(7), C(6), C(8)], C(10, 1)), Ct);
        Assert.True(await world.Store.SettleAsync(lease, second, Room, new Stacked(), Ct));
        await db.Admin.CreateCommand($"UPDATE game.blackjack_round SET ends_at = clock_timestamp() - interval '1 second' WHERE id = {second}").ExecuteNonQueryAsync(Ct);

        var voided = await world.OpenAsync(lease, cancellationToken: Ct);
        await world.BetAsync(voided, other, 1_000, cancellationToken: Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided, Room, Ct));
        return new Played(world, lease, player, settled);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) Reconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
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
            await corrupt.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long roundId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)roundId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private sealed record Played(BlackjackWorld World, BlackjackLease Lease, TestPlayer Player, long Settled);
}
