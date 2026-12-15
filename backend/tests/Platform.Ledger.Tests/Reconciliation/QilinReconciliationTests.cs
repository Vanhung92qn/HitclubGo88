using Games.Qilin;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Qilin;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Kỳ Lân's rounds (LedgerReconciler.Qilin.cs), against rounds played through the real store — a
/// settled round with a winner and a loser, and a refunded one. Each check gets its own break — a ledger transaction no round
/// would post, or a row rewritten as the OWNER — and must report exactly it: the right check, the right round, nothing spurious.
/// </summary>
public sealed class QilinReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.qilin_round"));
        // The winner: 2,000 on Lam back 6,000 (tile 10), 1,000 on Vàng lost.
        Assert.Equal(97_000 + 6_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.QilinRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:qilin:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, Ct);
        Assert.True((await played.World.Store.PlaceBetAsync(QilinWorld.Bet(played.Loser, live, (Gate.Blue, 2_000)), Ct)).Taken);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.QilinRoundEscrow, live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:qilin:live", escrow, played.Loser.Main, 1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinLiveRoundEscrowHoldsItsBets, live.Id);
    }

    [Theory]
    [InlineData("UPDATE game.qilin_round_player SET stake = stake + 1 WHERE round_id = {0} AND player_id = {1}")]
    [InlineData("UPDATE game.qilin_round_gate SET stake = stake + 1 WHERE round_id = {0} AND gate = 2")]
    public async Task A_position_or_a_gate_total_that_is_not_the_sum_of_its_bets_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, rewrite, played.Settled.Id, played.Winner.Id));
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinPositionsEqualTheirBets, played.Settled.Id);
    }

    /// <summary>
    /// One coin more credited to a player under the round's reference, as its settlement or its refund: the ledger no longer says
    /// what the round's positions say (the stored returns themselves are untouched — another check holds them to the paytable).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_round_that_did_not_pay_each_player_its_return_or_its_stake_is_reported(bool settled)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (round, player, kind) = settled
            ? (played.Settled.Id, played.Winner, TransactionKind.Settle)
            : (played.Refunded.Id, played.Loser, TransactionKind.VoidRefund);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"reconcile:qilin:paid:{round}"),
                kind,
                [new Posting(house, -1), new Posting(player.Main, 1)],
                new LedgerReference(LedgerReferenceKind.QilinRound, round)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinRoundPaidEachPlayerItsReturn, round);
    }

    /// <summary>A settled round with a player's result never written: unpaid as far as its position says, and its return unexplained.</summary>
    [Fact]
    public async Task A_settled_round_with_a_result_missing_is_reported_by_both_checks_that_hold_its_returns()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.qilin_round_player SET returned = NULL WHERE round_id = {played.Settled.Id} AND player_id = {played.Loser.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Equal(
            [(ReconciliationCheck.QilinRoundPaidEachPlayerItsReturn, (long?)played.Settled.Id), (ReconciliationCheck.QilinRoundReturnedWhatItsGatesPay, played.Settled.Id)],
            report.Violations.Select(v => (v.Check, v.Subject)).OrderBy(v => v.Check.Name, StringComparer.Ordinal));
    }

    /// <summary>
    /// The round's stored throw rewritten after its settlement to 3-3-3 — the same stop, tile 10, but a triple: what the winner was
    /// returned no longer is what its bets on the stored stop's gates pay (x1.5) — the check holds every settlement to the throw the
    /// client was shown.
    /// </summary>
    [Fact]
    public async Task A_settled_round_whose_returns_are_not_what_its_stored_stop_pays_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.qilin_round SET d1 = 3, d2 = 3, d3 = 3 WHERE id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinRoundReturnedWhatItsGatesPay, played.Settled.Id);
    }

    /// <summary>A bet placed exactly as betting closed — before the driver's close: held to the deadline, it is reported.</summary>
    [Fact]
    public async Task A_bet_placed_once_betting_closed_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(
            db,
            $"""
            UPDATE game.qilin_bet
               SET placed_at = (SELECT r.closes_at FROM game.qilin_round AS r WHERE r.id = {played.Settled.Id})
             WHERE id = (SELECT min(b.id) FROM game.qilin_bet AS b WHERE b.round_id = {played.Settled.Id})
            """);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinNoBetAfterTheClose, played.Settled.Id);
    }

    /// <summary>A settlement that keeps failing leaves the round closed past its time: the game stands still.</summary>
    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.OpenAsync(played.Lease, Ct);
        Assert.True((await played.World.Store.PlaceBetAsync(QilinWorld.Bet(played.Loser, live, (Gate.Blue, 2_000)), Ct)).Taken);
        await played.World.CloseAsync(played.Lease, live.Id, QilinWorld.DiceWinning(live.StartPosition, Gate.Blue), Ct);
        await played.World.ShiftAsync(live.Id, TimeSpan.FromMinutes(3), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinGameKeepsItsSchedule, live.Id);
    }

    /// <summary>
    /// 🔴 The board's chain broken: the refunded round rewritten to start on tile 2, where the round before it left the qilin on tile 10.
    /// </summary>
    [Fact]
    public async Task A_round_that_does_not_start_where_the_last_left_the_qilin_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.qilin_round SET start_position = 2 WHERE id = {played.Refunded.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.QilinRoundStartsWhereTheLastLeftTheQilin, played.Refunded.Id);
    }

    /// <summary>
    /// One round settled on tile 10 (Lam, even) — the winner 2,000 on Lam (6,000 back) and 1,000 on Vàng, the loser 5,000 on Vàng —
    /// and one refunded (the loser's 1,000 back): what every check above breaks from.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(winner, settled, (Gate.Blue, 2_000), (Gate.Yellow, 1_000)), Ct)).Taken);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(loser, settled, (Gate.Yellow, 5_000)), Ct)).Taken);
        await world.CloseAndSettleAsync(lease, settled.Id, new Dice(2, 3, 4), Ct);
        await world.ShiftAsync(settled.Id, QilinWorld.Schedule.Rest, Ct);

        var refunded = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(loser, refunded, (Gate.Yellow, 1_000)), Ct)).Taken);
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

    private sealed record Played(QilinWorld World, QilinLease Lease, QilinRoundRecord Settled, QilinRoundRecord Refunded, TestPlayer Winner, TestPlayer Loser);
}
