using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// The reconciler's checks of Keno's rounds (docs/THIET-KE-KENO.md §4.11), against rounds played through the real store — side bets and
/// tickets in each, so what a ticket writes is reconciled too. Each check gets its own break — a ledger transaction no round would post,
/// or a row rewritten as the OWNER — and must report it: the right check, the right round.
/// </summary>
public sealed class KenoReconciliationTests(PostgresFixture fixture)
{
    private static readonly int[] Total205 = [3, 7, 11, 15, 19, 22, 26, 30, 34, 38];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Mutation ⑩: a live round's escrow holds its tickets as well as its side bets — a check that forgot them would call it broken.</summary>
    [Fact]
    public async Task Played_and_refunded_rounds_with_tickets_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.keno_round"));
        Assert.Equal(11_000, await played.World.EscrowAsync(played.Live.Id, Ct));
        // The winner: Lẻ 5,000 × 1.95 = 9,750 and [3, 7] two of two: 10,000 × 16.50 = 165,000, of 15,000 staked.
        Assert.Equal(100_000 - 15_000 + 174_750, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.KenoRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:keno:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_side_bets_and_tickets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.KenoRoundEscrow, played.Live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:keno:live", played.Winner.Main, escrow, 1_000), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoLiveRoundEscrowHoldsItsStakes && v.Subject == played.Live.Id);
    }

    [Fact]
    public async Task A_ticket_taken_away_behind_the_books_back_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"DELETE FROM game.keno_ticket WHERE round_id = {played.Live.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoPositionsEqualTheirBetsAndTickets && v.Subject == played.Live.Id);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoLiveRoundEscrowHoldsItsStakes && v.Subject == played.Live.Id);
    }

    [Fact]
    public async Task A_gate_total_that_is_not_its_side_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.keno_round_gate SET stake = stake + 1000 WHERE round_id = {played.Settled.Id} AND gate = {KenoWorld.Odd}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoGateTotalsEqualTheBets, played.Settled.Id);
    }

    /// <summary>Balls rewritten behind the books: the money agrees with the stored returns, and only settling again can tell. Total 68 pays neither Lẻ nor [3, 7].</summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_balls_give_is_reported_though_the_money_agrees_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.keno_round SET balls = ARRAY[1,2,4,5,6,8,9,10,11,12]::smallint[] WHERE id = {played.Settled.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var violation = Assert.Single(report.Violations);
        Assert.Equal(ReconciliationCheck.KenoRoundGotWhatItsBallsSay, violation.Check);
        Assert.Equal(played.Settled.Id, violation.Subject);
    }

    /// <summary>
    /// Balls rewritten behind the books to hit a six-number ticket in full: the rules pay such a ticket nothing and its stored return (0)
    /// agrees — only the check that the balls hit no jackpot ticket can tell (the adversarial review of step C).
    /// </summary>
    [Fact]
    public async Task A_settled_round_whose_balls_hit_a_jackpot_ticket_in_full_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2, 3, 4, 5, 6));
        await world.CloseAndSettleOnAsync(lease, round.Id, [21, 22, 23, 24, 25, 26, 27, 28, 29, 30], Ct);
        await RewriteAsync(db, $"UPDATE game.keno_round SET balls = ARRAY[1,2,3,4,5,6,31,32,33,34]::smallint[] WHERE id = {round.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoRoundGotWhatItsBallsSay, round.Id);
    }

    [Fact]
    public async Task A_settled_round_whose_ledger_did_not_move_as_its_positions_say_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.keno_round_player SET returned = returned + 1000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoRoundPaidEachPlayerItsReturn && v.Subject == played.Settled.Id);
    }

    [Fact]
    public async Task A_ticket_bought_after_its_close_time_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.keno_ticket AS t SET bought_at = r.closes_at + interval '1 second' FROM game.keno_round AS r WHERE r.id = t.round_id AND t.round_id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTicketsBoughtWhileOpen, played.Settled.Id);
    }

    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Live.Id, TimeSpan.FromHours(1), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoGameKeepsItsSchedule && v.Subject == played.Live.Id);
    }

    private sealed record Played(KenoWorld World, KenoRoundRecord Settled, KenoRoundRecord Voided, KenoRoundRecord Live, TestPlayer Winner);

    /// <summary>A settled round, a refunded round and a round still taking bets — side bets and tickets in each.</summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.BettingAsync(lease, Ct);
        await world.BetAsync(settled.Id, Ct, KenoWorld.Request(winner, 1, (KenoWorld.Odd, 5_000)), KenoWorld.Request(loser, 1, (KenoWorld.Tai, 2_000)));
        await world.BuyAsync(settled.Id, winner, Ct, KenoWorld.Line(1, 10_000, 3, 7));
        await world.BuyAsync(settled.Id, loser, Ct, KenoWorld.Line(1, 10_000, 1, 2));
        await world.CloseAndSettleOnAsync(lease, settled.Id, Total205, Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);

        var voided = await world.BettingAsync(lease, Ct);
        await world.BetAsync(voided.Id, Ct, KenoWorld.Request(loser, 1, (KenoWorld.Xiu, 4_000)));
        await world.BuyAsync(voided.Id, loser, Ct, KenoWorld.Line(1, 20_000, 5, 6, 7));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        var live = await world.BettingAsync(lease, Ct);
        await world.BetAsync(live.Id, Ct, KenoWorld.Request(loser, 1, (KenoWorld.Xiu, 1_000)));
        await world.BuyAsync(live.Id, loser, Ct, KenoWorld.Line(1, 10_000, 8, 9));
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
