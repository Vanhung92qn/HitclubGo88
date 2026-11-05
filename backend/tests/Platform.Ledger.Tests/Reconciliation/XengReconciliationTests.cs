using Games.Xeng;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Xeng;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.Xeng;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Xèng's rounds (docs/THIET-KE-XENG.md §4.9), against rounds played through the real store — a LUCKY
/// round, a refunded one and one still taking bets. Each check gets its own break — a ledger transaction no round would post, or a
/// row rewritten as the OWNER — and must report exactly it: the right check, the right round, nothing spurious.
/// </summary>
public sealed class XengReconciliationTests(PostgresFixture fixture)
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
        Assert.Equal("3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.xeng_round"));
        // The winner: BAR 1,000 × (100 + 25) and Tai 2,000 × 2 back of 3,000.
        Assert.Equal(100_000 - 3_000 + 129_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.XengRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:xeng:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.XengEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.XengRoundEscrow, played.Live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:xeng:live", played.Winner.Main, escrow, 1_000), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XengLiveRoundEscrowHoldsItsBets && v.Subject == played.Live.Id);
    }

    [Fact]
    public async Task A_position_that_is_not_the_sum_of_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.xeng_round_player SET stake = stake + 1000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XengPositionsEqualTheirBets && v.Subject == played.Settled.Id);
    }

    [Fact]
    public async Task A_gate_total_that_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.xeng_round_gate SET stake = stake + 1000 WHERE round_id = {played.Settled.Id} AND gate = {(int)Gate.Bar}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.XengGateTotalsEqualTheBets, played.Settled.Id);
    }

    /// <summary>A result rewritten behind the books: the money agrees with the stored returns, and only settling again can tell.</summary>
    [Theory]
    [InlineData("score = 3")]                   // Tai's 2,000 would have lost
    [InlineData("cells = '{11,6,5}'")]          // BAR x50, not x25: another return on BAR
    [InlineData("cells = '{11,6,23}'")]         // a pick on JACKPOT: no round the rules can read
    public async Task A_return_that_is_not_what_the_result_gives_is_reported_though_the_money_agrees_with_it(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.xeng_round SET {rewrite} WHERE id = {played.Settled.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var violation = Assert.Single(report.Violations);
        Assert.Equal(ReconciliationCheck.XengRoundGotWhatItsResultSays, violation.Check);
        Assert.Equal(played.Settled.Id, violation.Subject);
    }

    [Theory]
    [InlineData("returned = returned + 1000")]
    [InlineData("returned = NULL")]
    public async Task A_settled_round_whose_ledger_did_not_move_as_its_positions_say_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.xeng_round_player SET {rewrite} WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XengRoundPaidEachPlayerItsReturn && v.Subject == played.Settled.Id);
    }

    /// <summary>A transaction of the round credits somebody who never bet in it: no position names the player, the money moved all the same.</summary>
    [Fact]
    public async Task A_main_account_the_round_moved_without_a_position_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var stranger = await played.World.Players.PlayerAsync(100_000, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:xeng:stranger"),
                TransactionKind.Settle,
                [new Posting(house, -5_000), new Posting(stranger.Main, 5_000)],
                new LedgerReference(LedgerReferenceKind.XengRound, played.Settled.Id)),
            Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XengRoundPaidEachPlayerItsReturn && v.Subject == played.Settled.Id);
    }

    [Fact]
    public async Task A_refund_the_ledger_did_not_make_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        // The refund's transaction says it gave back 1,000 less: the house kept it, against every rule of a void.
        await RewriteAsync(
            db,
            $"""
            UPDATE ledger.entry AS e SET amount = e.amount - 1000
              FROM ledger.transaction AS t, ledger.account AS a
             WHERE e.transaction_id = t.id AND a.id = e.account_id AND t.reference_kind = {LedgerReferenceKind.XengRound}
               AND t.reference_id = {played.Voided.Id} AND t.kind = {(short)TransactionKind.VoidRefund} AND a.kind = {(short)AccountKind.PlayerMain}
            """);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XengRoundPaidEachPlayerItsReturn && v.Subject == played.Voided.Id);
    }

    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Live.Id, TimeSpan.FromHours(1), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XengGameKeepsItsSchedule && v.Subject == played.Live.Id);
        Assert.True(ReconciliationChecks.IsOperational(ReconciliationCheck.XengGameKeepsItsSchedule));
    }

    private sealed record Played(XengWorld World, XengRoundRecord Settled, XengRoundRecord Voided, XengRoundRecord Live, TestPlayer Winner);

    /// <summary>A settled LUCKY round (BAR x100 and x25 on score 9), a refunded round, and a round still taking bets.</summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.BettingAsync(lease, Ct);
        await world.BetAsync(settled.Id, Ct, XengWorld.Request(winner, "c-1", (Gate.Bar, 1_000)), XengWorld.Request(loser, "c-1", (Gate.Small, 2_000)));
        await world.BetAsync(settled.Id, Ct, XengWorld.Request(winner, "c-2", (Gate.Bar, 1_000), (Gate.Big, 2_000)));
        await world.CloseAndSettleOnAsync(lease, settled.Id, RoundResult.Of(9, [Ring.LuckyCell, 6, 4]), Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);

        var voided = await world.BettingAsync(lease, Ct);
        await world.BetAsync(voided.Id, Ct, XengWorld.Request(loser, "c-1", (Gate.Apple, 2_000)));
        await world.BetAsync(voided.Id, Ct, XengWorld.Request(loser, "c-2", (Gate.Apple, 4_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        var live = await world.BettingAsync(lease, Ct);
        await world.BetAsync(live.Id, Ct, XengWorld.Request(loser, "c-1", (Gate.Star, 1_000)));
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
