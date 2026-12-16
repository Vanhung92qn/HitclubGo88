using Games.XiDach;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// The reconciler's checks of Xì Dách's rounds (docs/THIET-KE-XI-HOANG-GIA.md §9), against rounds played through the real store — a settlement
/// whose double loss took a wallet to zero (its leg a debit), a refund, a round nobody staked, a round still taking bets. Each check gets its own
/// break — money moved behind the rounds' back, or a row rewritten as the OWNER — and must report it.
/// </summary>
public sealed class XiDachReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Played(XiDachWorld World, long Settled, long Voided, long Live, TestPlayer Short, TestPlayer Rich);

    /// <summary>
    /// Table 1: a dealer's Xì Bàng takes 9♥ 7♦ and 10♣ 8♦ twice — one wallet held only 3,000 of the 10,000 it owed on top. Then a refunded round, a
    /// round nobody staked, and table 2's round still taking a bet.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var other = await world.PublicTableAsync(2, Ct);
        var shortOne = await world.SeatedAsync(table, 25_000, Ct);
        var rich = await world.SeatedAsync(table, 100_000, Ct);
        var elsewhere = await world.Players.PlayerAsync(1, Ct);

        var settled = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(settled, table, shortOne, "s", MainBet(10_000));
        await world.BetAsync(settled, table, rich, "r", MainBet(10_000), DealerPair(1_000));
        await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From("test:xidach:spent"), TransactionKind.Transfer, [new Posting(shortOne.Main, -12_000), new Posting(elsewhere.Main, 12_000)]), Ct);
        var deck = new ScriptedDeck("9C", "MH", "AB", "7R", "8R", "AR");
        await world.DealAsync(lease, settled, deck, Ct);
        await world.PlanAsync(lease, settled, deck, Ct);
        await world.SettleAsync(lease, settled, Ct);
        await world.ShiftAsync(settled, TimeSpan.FromMinutes(5), Ct);

        var voided = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(voided, table, rich, "v", MainBet(5_000));
        Assert.True(await world.Store.VoidAsync(lease, voided, Ct));

        var empty = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachDealOutcome.Empty, await world.DealAsync(lease, empty, new ScriptedDeck(), Ct));

        var bettor = await world.SeatedAsync(other, 1_000_000, Ct);
        var live = await world.BettingAsync(lease, other, Ct);
        await world.BetAsync(live, other, bettor, "l", MainBet(100_000));
        return new Played(world, settled, voided, live, shortOne, rich);
    }

    [Fact]
    public async Task A_double_loss_a_refund_an_empty_round_and_a_live_one_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("4,6,5,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.xidach_round"));
        Assert.Equal(0, await played.World.BalanceAsync(played.Short.Main, Ct));
        // The rich one: 11,000 staked, the dealer's pair of aces paid 16 × 1,000, the double loss took 10,000 more — and the refund gave its 5,000 back.
        Assert.Equal(100_000 - 11_000 + 16_000 - 10_000, await played.World.BalanceAsync(played.Rich.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.XiDachRoundEscrow, played.Settled, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:xidach:ended", played.Rich.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.XiDachEndedRoundEscrowIsEmpty, played.Settled);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.XiDachRoundEscrow, played.Live, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:xidach:live", played.Rich.Main, escrow, 1_000), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XiDachLiveRoundEscrowHoldsItsStakes && v.Subject == played.Live);
    }

    [Fact]
    public async Task A_return_rewritten_behind_the_books_back_is_reported_by_the_money_and_by_the_cards()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.xidach_round_player SET returned = 20000 WHERE round_id = {played.Settled} AND player_id = {played.Rich.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XiDachRoundPaidEachPlayerItsNet && v.Subject == played.Settled);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XiDachRoundGotWhatItsCardsSay && v.Subject == played.Settled);
    }

    [Fact]
    public async Task A_bet_taken_away_behind_the_books_back_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"DELETE FROM game.xidach_bet WHERE round_id = {played.Live}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XiDachPositionsEqualTheirBets && v.Subject == played.Live);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XiDachLiveRoundEscrowHoldsItsStakes && v.Subject == played.Live);
    }

    [Fact]
    public async Task A_round_stuck_past_its_next_step_is_reported_as_the_running_of_the_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Live, TimeSpan.FromMinutes(10), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var stuck = Assert.Single(report.Violations);
        Assert.Equal((ReconciliationCheck.XiDachGameKeepsItsSchedule, (long?)played.Live), (stuck.Check, stuck.Subject));
        Assert.True(ReconciliationChecks.IsOperational(stuck.Check));
    }

    /// <summary>
    /// A double loss paid short must have left the wallet at 0 (review 2026-11-06, L1): the short wallet's settlement leg rewritten to end above 0 is
    /// told — the legitimate one of the played rounds, at 0, is not (the clean test above).
    /// </summary>
    [Fact]
    public async Task A_double_loss_paid_short_that_left_money_in_the_wallet_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"""
            UPDATE ledger.entry AS e SET balance_after = 500
              FROM ledger.transaction AS t, ledger.account AS a
             WHERE e.transaction_id = t.id AND e.account_id = a.id AND t.reference_kind = {LedgerReferenceKind.XiDachRound} AND t.reference_id = {played.Settled}
               AND t.kind = {(short)TransactionKind.Settle} AND a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = {played.Short.Id}
            """);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XiDachShortDoubleLossLeftTheWalletEmpty && v.Subject == played.Settled);
    }

    /// <summary>
    /// Xì Dách's forgotten pause is told like any game's: its rounds are rows of game.xidach_round. Game 2422 is closed by its migration
    /// and has never played: no line. Once it has had a round and is closed for a day, every run says so.
    /// </summary>
    [Fact]
    public async Task Xi_dach_closed_by_its_switch_is_told_once_it_has_had_a_round_and_not_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const string ClosedADayAgo = "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 2422 AND NOT open";
        await RewriteAsync(db, ClosedADayAgo);
        var (reconciler, log) = CreateReconciler(db);

        var neverPlayed = await reconciler.RunAsync(Ct);

        // A round nobody staked on, two days ago: no money, so nothing else of the reconciler has a word to say about it.
        await RewriteAsync(
            db,
            """
            INSERT INTO game.xidach_round (game_id, table_id, gn, status, rules_version, solo, stake, main_most, side_least, side_most,
                                           opens_at, betting_at, closes_at, ends_at)
            SELECT 2422, t.id, nextval('game.xidach_round_gn'), 5, 1, false, t.stake, t.main_most, t.side_least, t.side_most,
                   v.at, v.at + interval '2 s', v.at + interval '17 s', v.at + interval '18 s'
              FROM game.xidach_table AS t, (SELECT now() - interval '2 days' AS at) AS v
             WHERE t.game_id = 2422 AND t.kind = 1
             ORDER BY t.id
             LIMIT 1
            """);
        var played = await reconciler.RunAsync(Ct);

        Assert.True(neverPlayed.IsClean && played.IsClean, string.Join("; ", neverPlayed.Violations.Concat(played.Violations).Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(neverPlayed.Notices);
        var notice = Assert.Single(played.Notices);
        Assert.Equal(2422L, notice.Subject);
        Assert.StartsWith("game 2422 has been closed by its switch for 1 day", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("; it opens no round until it is opened again (game-switch 2422 open)", notice.Detail, StringComparison.Ordinal);
        Assert.Single(log.Records, r => r.Level == LogLevel.Warning);
    }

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
            Assert.True(await command.ExecuteNonQueryAsync(Ct) > 0);
        }

        await transaction.CommitAsync(Ct);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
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
