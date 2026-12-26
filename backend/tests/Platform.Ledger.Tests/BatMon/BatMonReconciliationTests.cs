using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Reconciliation;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.BatMon;

/// <summary>
/// The reconciler's checks of Bát Môn's rounds (<see cref="BatMonReconciliation"/>), against rounds played through the real store. Each check
/// gets its own break — a ledger transaction no round would post, or a row rewritten as the OWNER — and must report it: the right check, the
/// right round. And the game's kinds of money (reference 39, account 77) are claimed: a run over its rounds is clean.
/// </summary>
public sealed class BatMonReconciliationTests(PostgresFixture fixture)
{
    /// <summary>Wheels 0 and 1 on gate 2, wheel 2 on 5, wheel 3 on 7.</summary>
    private static readonly int[] Gates = [2, 2, 5, 7];

    /// <summary>The X2 cells: wheel 0's under its ball (gate 2), the others' elsewhere.</summary>
    private static readonly int[] Bonus = [2, 0, 0, 0];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_reconcile_clean_their_kinds_claimed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.batmon_round"));
        Assert.Equal(1_000, await played.World.EscrowAsync(played.Live.Id, Ct));
        // The run read the game's money: transactions of reference 39 and escrows of kind 77 there are, and no check said a word.
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BatMonRound}") >= 5);
        Assert.Equal(3, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.BatMonRoundEscrow}"));
        // The winner: gate 2 counts wheel 0 on its X2 cell (2) and wheel 1 (1): 5,000 × (1 + 3) = 20,000, of 5,000 staked.
        Assert.Equal(100_000 - 5_000 + 20_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    /// <summary>
    /// V986: three wheels on a gate pay five times the stake (the client's own table), and the round keeps the table it was paid by. Both
    /// readers that settle it again — the reconciliation and the player's history — read that one: told the older table, they refuse it.
    /// </summary>
    [Fact]
    public async Task Three_wheels_pay_five_times_and_the_round_is_settled_again_by_the_table_it_keeps()
    {
        var world = await BatMonWorld.CreateAsync(await fixture.CreateDatabaseAsync(), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, player, Ct, (2, 5_000));
        // Wheels 0, 1 and 2 on gate 2, none of them on its X2 cell.
        await world.CloseAndSettleOnAsync(lease, round.Id, [2, 2, 2, 7], [0, 0, 0, 0], Ct);
        var history = new BatMonHistoryStore(world.Db.App);
        var (reconciler, log) = CreateReconciler(world.Db);

        Assert.Equal(100_000 - 5_000 + 25_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(2, await world.Db.ScalarAsync<short>($"SELECT rules_version FROM game.batmon_round WHERE id = {round.Id}"));
        var clean = await reconciler.RunAsync(Ct);
        Assert.True(clean.IsClean, string.Join("; ", clean.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal(25_000, Assert.Single((await history.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct)).Rounds).Returned);

        await RewriteAsync(world.Db, $"UPDATE game.batmon_round SET rules_version = 1 WHERE id = {round.Id}");
        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay, round.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => history.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct));

        // Paid by the older table, as every round until 2026-12-26: four times, and both readers take it as it stands.
        await RewriteAsync(world.Db, $"UPDATE game.batmon_round_player SET returned = 20000 WHERE round_id = {round.Id}");
        Assert.Equal(20_000, Assert.Single((await history.ReadPlayerHistoryAsync(player.Id, 0, 10, Ct)).Rounds).Returned);
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BatMonRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:batmon:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BatMonRoundEscrow, played.Live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:batmon:live", played.Winner.Main, escrow, 1_000), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonLiveRoundEscrowHoldsItsBets, played.Live.Id);
    }

    [Fact]
    public async Task A_bet_taken_away_behind_the_books_back_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"DELETE FROM game.batmon_bet WHERE round_id = {played.Live.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.BatMonPositionsEqualTheirBets && v.Subject == played.Live.Id);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.BatMonLiveRoundEscrowHoldsItsBets && v.Subject == played.Live.Id);
    }

    /// <summary>
    /// The wheels rewritten behind the books: the money agrees with the stored returns, and only settling again can tell. Every wheel off gate
    /// 2 — the winner's bet loses —, wheel 0 on 3 instead.
    /// </summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_wheels_give_is_reported_though_the_money_agrees_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.batmon_round SET result = ARRAY[3, 11, 21, 31]::smallint[] WHERE id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay, played.Settled.Id);
    }

    /// <summary>The X2 cells rewritten behind the books: the wheels are right, the return is not what they give under these X2 cells.</summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_x2_cells_give_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.batmon_round SET bonus = ARRAY[0, 8, 16, 24]::smallint[] WHERE id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay, played.Settled.Id);
    }

    /// <summary>A bet's gate rewritten behind the books: the wheels and X2 cells are right, the return is not what a bet on that gate gets.</summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_bets_gate_gives_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.batmon_bet SET gate = 6 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundGotWhatItsWheelsSay, played.Settled.Id);
    }

    [Fact]
    public async Task A_settled_round_whose_ledger_did_not_move_as_its_positions_say_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.batmon_round_player SET returned = returned + 1000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.BatMonRoundPaidEachPlayerItsReturn && v.Subject == played.Settled.Id);
    }

    [Fact]
    public async Task A_refunded_round_that_did_not_give_back_the_stake_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        // A transaction under the round's reference that takes 1,000 of the refund back from the loser: the round moved them as no void does.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:batmon:refund"), TransactionKind.Transfer,
                [new Posting(played.Loser.Main, -1_000), new Posting(house, 1_000)],
                new LedgerReference(LedgerReferenceKind.BatMonRound, played.Voided.Id)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundPaidEachPlayerItsReturn, played.Voided.Id);
    }

    /// <summary>
    /// A transaction under the settled round's reference that pays 1,000 of the house's capital to a player with no position in it: every
    /// player of the round was moved as its position says, and only the other way — every account a round's transaction moves — sees it.
    /// </summary>
    [Fact]
    public async Task A_round_transaction_paying_someone_with_no_position_in_the_round_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var outsider = await played.World.Players.PlayerAsync(100_000, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:batmon:outsider"), TransactionKind.Transfer,
                [new Posting(house, -1_000), new Posting(outsider.Main, 1_000)],
                new LedgerReference(LedgerReferenceKind.BatMonRound, played.Settled.Id)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    /// <summary>
    /// Another round's escrow moved under the settled round's reference: 1,000 of the house's capital into the refunded round's escrow
    /// under ITS reference (what a round may do), then out again to the house under the settled round's. Every escrow is back where it was.
    /// </summary>
    [Fact]
    public async Task A_round_transaction_moving_another_rounds_escrow_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BatMonRoundEscrow, played.Voided.Id, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:batmon:escrow:in"), TransactionKind.Transfer,
                [new Posting(house, -1_000), new Posting(escrow, 1_000)],
                new LedgerReference(LedgerReferenceKind.BatMonRound, played.Voided.Id)),
            Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:batmon:escrow:out"), TransactionKind.Transfer,
                [new Posting(escrow, -1_000), new Posting(house, 1_000)],
                new LedgerReference(LedgerReferenceKind.BatMonRound, played.Settled.Id)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    /// <summary>
    /// A transaction under the reference of a round that does not exist, parking 1,000 of the house's capital in that round's escrow: no
    /// round reads that escrow, and its entries are the house's and the escrow of the round it names — only the round missing says so.
    /// </summary>
    [Fact]
    public async Task A_round_transaction_naming_no_round_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var missing = played.Live.Id + 1_000;
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BatMonRoundEscrow, missing, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:batmon:missing", house, escrow, 1_000, missing), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundPaidEachPlayerItsReturn, missing);
    }

    /// <summary>
    /// A pops on gate 3 over A (30,000) and B (10,000); before the settlement pays them, the shares are rewritten: B's taken out, its part
    /// given to A. The shares still sum to the pop's amount, each is its stake's part of the shares' stakes, and the transfer pays them as
    /// they are: only the check that every bettor on the gate has its share sees B left out. Run once before the rewrite: clean, with the
    /// pop's two shares there to read.
    /// </summary>
    [Fact]
    public async Task A_pop_that_left_a_bettor_on_its_gate_out_of_its_shares_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, a, Ct, (3, 30_000));
        await world.TakeAsync(round.Id, b, Ct, (3, 10_000));
        var ask = await world.AskAsync(3, Ct);
        Assert.True(ask.Stands, ask.Refusal);
        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(close.Popped);
        var pop = close.Jackpot!;
        var (shared, _) = CreateReconciler(db);

        var before = await shared.RunAsync(Ct);

        Assert.True(before.IsClean, string.Join("; ", before.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal(2, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_share WHERE pop_id = {pop.Id} AND wallet"));

        await RewriteAsync(
            db,
            $"""
            UPDATE game.jackpot_share
               SET won = won + (SELECT x.won FROM game.jackpot_share AS x WHERE x.pop_id = {pop.Id} AND x.player_id = {b.Id})
             WHERE pop_id = {pop.Id} AND player_id = {a.Id};
            DELETE FROM game.jackpot_share WHERE pop_id = {pop.Id} AND player_id = {b.Id};
            """);
        await world.LayAsync(round.Id, [3, 3, 3, 3], [3, 0, 0, 0], Ct);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(100_000 - 30_000 + 180_000 + pop.Amount, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(100_000 - 10_000 + 60_000, await world.BalanceAsync(b.Main, Ct));
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonPopSharedEveryWalletOnItsGate, pop.Id);
    }

    /// <summary>
    /// The window: the settled round's settlement and all its transactions 3 hours old, the last run completed a minute ago — its window opens
    /// 2 hours and a minute back. The winner's stored return rewritten: not read, not reported. Then the round's money moves again, 1,000 of
    /// the house's capital into its escrow and back under its reference: the round is read again, and the rewrite reported.
    /// </summary>
    [Fact]
    public async Task A_round_that_ended_before_the_window_is_read_again_once_its_money_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(
            db,
            $"""
            UPDATE game.batmon_round SET settled_at = settled_at - interval '3 hours' WHERE id = {played.Settled.Id};
            UPDATE ledger.transaction SET created_at = created_at - interval '3 hours'
             WHERE reference_kind = {LedgerReferenceKind.BatMonRound} AND reference_id = {played.Settled.Id};
            UPDATE game.batmon_round_player SET returned = returned + 1000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id};
            """);
        await ReconcileRunRows.CompletedAsync(db, "1 minute");
        var (first, _) = CreateReconciler(db);

        var before = await first.RunAsync(Ct);

        Assert.True(before.IsClean, string.Join("; ", before.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BatMonRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:batmon:again:in", house, escrow, 1_000, played.Settled.Id), Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:batmon:again:out", escrow, house, 1_000, played.Settled.Id), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Live.Id, TimeSpan.FromHours(1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.BatMonGameKeepsItsSchedule, played.Live.Id);
    }

    private sealed record Played(
        BatMonWorld World, BatMonRoundRecord Settled, BatMonRoundRecord Voided, BatMonRoundRecord Live, TestPlayer Winner, TestPlayer Loser);

    /// <summary>A settled round, a refunded round and a round still taking bets.</summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(settled.Id, winner, Ct, (2, 5_000));
        await world.TakeAsync(settled.Id, loser, Ct, (0, 2_000));
        await world.CloseAndSettleOnAsync(lease, settled.Id, Gates, Bonus, Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(30), Ct);

        var voided = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(voided.Id, loser, Ct, (4, 4_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        var live = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(live.Id, loser, Ct, (1, 1_000));
        return new Played(world, settled, voided, live, winner, loser);
    }

    /// <summary>A transfer of <paramref name="amount"/> under the reference of round <paramref name="roundId"/>: one no round posts.</summary>
    private static LedgerCommand RoundTransfer(string key, AccountId from, AccountId to, long amount, long roundId) =>
        LedgerCommand.Create(
            IdempotencyKey.From(key), TransactionKind.Transfer, [new Posting(from, -amount), new Posting(to, amount)],
            new LedgerReference(LedgerReferenceKind.BatMonRound, roundId));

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
