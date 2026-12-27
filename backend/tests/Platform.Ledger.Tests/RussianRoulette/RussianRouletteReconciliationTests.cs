using Games.RussianRoulette;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Reconciliation;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// The reconciler's checks of Russian Roulette's rounds (<see cref="RussianRouletteReconciliation"/>), against rounds played through the real store. Each check
/// gets its own break — a ledger transaction no round would post, or a row rewritten as the OWNER — and must report it: the right check, the
/// right round. And the game's kinds of money (reference 51, account 83) are claimed: a run over its rounds is clean — a steered round among
/// them, skipped by its mark alone (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7, §8.2).
/// </summary>
public sealed class RussianRouletteReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Clean, and the commitment check had something to read: the round of the draw shows the outcome its hash was made of; the steered round
    /// shows another one — only its mark keeps it out of the report.
    /// </summary>
    [Fact]
    public async Task Played_steered_and_refunded_rounds_reconcile_clean_their_kinds_claimed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.russianroulette_round"));
        Assert.Equal(
            $"{(short)ResultSource.Drawn},{(short)ResultSource.AdminSet}",
            await db.ScalarAsync<string>("SELECT string_agg(result_source::text, ',' ORDER BY id) FROM game.russianroulette_round WHERE status = 3"));
        Assert.True(await HashOfShownOutcomeAsync(db, played.Settled.Id));
        Assert.False(await HashOfShownOutcomeAsync(db, played.Steered.Id));
        Assert.Equal(1_000, await played.World.EscrowAsync(played.Live.Id, Ct));
        // The run read the game's money: transactions of reference 51 and escrows of kind 83 there are, and no check said a word.
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.RussianRouletteRound}") >= 7);
        Assert.Equal(4, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.RussianRouletteRoundEscrow}"));
        // The winner won both: 5,000 × 2 = 10,000 on the gunman the draw left standing, 3,000 × 2 = 6,000 on the set result's.
        Assert.Equal(100_000 - 5_000 + 10_000 - 3_000 + 6_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
        Assert.Equal(100_000 - 2_000 - 2_000 - 1_000, await played.World.BalanceAsync(played.Loser.Main, Ct));
    }

    /// <summary>
    /// 🔴 A steered round without its mark. V930's <c>ck_russianroulette_round_drawn_shown</c> refuses the row, so it is dropped first — what a
    /// migration or a hand could do —, and the steered round marked as the draw's: it shows the outcome the set result laid, its hash was made
    /// of the outcome drawn at its open. The money agrees with what it shows; only the commitment check sees it.
    /// </summary>
    [Fact]
    public async Task A_steered_round_without_its_mark_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(
            db,
            $"""
            ALTER TABLE game.russianroulette_round DROP CONSTRAINT ck_russianroulette_round_drawn_shown;
            UPDATE game.russianroulette_round SET result_source = {(short)ResultSource.Drawn} WHERE id = {played.Steered.Id};
            """);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundOfTheDrawKeepsItsCommitment, played.Steered.Id);
    }

    /// <summary>
    /// The hash rewritten behind the books: the round of the draw, its mark and its outcome right, publishes the hash of another outcome.
    /// V930's <c>ck_russianroulette_round_commitment</c> refuses the row, so it is dropped first. What it shows is not what its hash was made of.
    /// </summary>
    [Fact]
    public async Task A_round_of_the_draw_whose_hash_is_of_another_result_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var other = Outcome.Of(Entries.OtherColour(played.Drawn.Starter), played.Drawn.Chamber);
        await RewriteAsync(
            db,
            $"""
            ALTER TABLE game.russianroulette_round DROP CONSTRAINT ck_russianroulette_round_commitment;
            UPDATE game.russianroulette_round SET md5 = '{Commitment.Of(played.Settled.Counter, other, played.Key)}' WHERE id = {played.Settled.Id};
            """);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundOfTheDrawKeepsItsCommitment, played.Settled.Id);
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RussianRouletteRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:russianroulette:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RussianRouletteRoundEscrow, played.Live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:russianroulette:live", played.Winner.Main, escrow, 1_000), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteLiveRoundEscrowHoldsItsBets, played.Live.Id);
    }

    [Fact]
    public async Task A_bet_taken_away_behind_the_books_back_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"DELETE FROM game.russianroulette_bet WHERE round_id = {played.Live.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RussianRoulettePositionsEqualTheirBets && v.Subject == played.Live.Id);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RussianRouletteLiveRoundEscrowHoldsItsBets && v.Subject == played.Live.Id);
    }

    /// <summary>
    /// The outcome rewritten behind the books: the money agrees with the stored returns, and only settling again can tell. The steered round
    /// is the one rewritten — its mark keeps the commitment check out of it —, the hands swapped so the gunman the loser bet on is left
    /// standing. The cylinder's invariant holds, so no constraint is in the way.
    /// </summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_result_gives_is_reported_though_the_money_agrees_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(
            db,
            $"""
            UPDATE game.russianroulette_round
               SET starter = game.russianroulette_other_gunman(starter), winner = game.russianroulette_other_gunman(winner)
             WHERE id = {played.Steered.Id}
            """);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundGotWhatItsResultSays, played.Steered.Id);
    }

    /// <summary>A bet's gate rewritten behind the books: the outcome is right, the return is not what a bet on that gate gets.</summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_bets_gate_gives_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(
            db,
            $"UPDATE game.russianroulette_bet SET entry = {played.Drawn.Loser} WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundGotWhatItsResultSays, played.Settled.Id);
    }

    [Fact]
    public async Task A_settled_round_whose_ledger_did_not_move_as_its_positions_say_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.russianroulette_round_player SET returned = returned - 2000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.RussianRouletteRoundPaidEachPlayerItsReturn && v.Subject == played.Settled.Id);
    }

    [Fact]
    public async Task A_refunded_round_that_did_not_give_back_the_stake_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        // A transaction under the round's reference that takes 1,000 of the refund back from the loser: the round moved them as no void does.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:russianroulette:refund", played.Loser.Main, house, 1_000, played.Voided.Id), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundPaidEachPlayerItsReturn, played.Voided.Id);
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
        await db.Ledger.PostAsync(RoundTransfer("reconcile:russianroulette:outsider", house, outsider.Main, 1_000, played.Settled.Id), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    /// <summary>
    /// Another round's escrow moved under the settled round's reference: 1,000 of the house's capital into the refunded round's escrow under
    /// ITS reference (what a round may do), then out again to the house under the settled round's. Every escrow is back where it was.
    /// </summary>
    [Fact]
    public async Task A_round_transaction_moving_another_rounds_escrow_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RussianRouletteRoundEscrow, played.Voided.Id, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:russianroulette:escrow:in", house, escrow, 1_000, played.Voided.Id), Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:russianroulette:escrow:out", escrow, house, 1_000, played.Settled.Id), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    /// <summary>
    /// A transaction under the reference of a round that does not exist, parking 1,000 of the house's capital in that round's escrow: no round
    /// reads that escrow, and its entries are the house's and the escrow of the round it names — only the round missing says so.
    /// </summary>
    [Fact]
    public async Task A_round_transaction_naming_no_round_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var missing = played.Live.Id + 1_000;
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RussianRouletteRoundEscrow, missing, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:russianroulette:missing", house, escrow, 1_000, missing), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundPaidEachPlayerItsReturn, missing);
    }

    /// <summary>
    /// A pops on chamber 3 over A (30,000) and B (10,000); before the settlement pays them, the shares are rewritten: B's taken out, its part
    /// given to A. The shares still sum to the pop's amount, each is its stake's part of the shares' stakes, and the transfer pays them as
    /// they are: only the check that every bettor on the chamber has its share sees B left out. Run once before the rewrite: clean, with the
    /// pop's two shares there to read. The popped round is marked (result_source 4): the commitment check leaves it alone.
    /// </summary>
    [Fact]
    public async Task A_pop_that_left_a_bettor_on_its_chamber_out_of_its_shares_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.JackpotOn);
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
        Assert.Equal((3, (ResultSource?)ResultSource.Jackpot), (close.Outcome!.Chamber, close.Source));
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
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(100_000 - 30_000 + 180_000 + pop.Amount, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(100_000 - 10_000 + 60_000, await world.BalanceAsync(b.Main, Ct));
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRoulettePopSharedEveryWalletOnItsChamber, pop.Id);
    }

    /// <summary>
    /// The window: the round of the draw's settlement and all its transactions 3 hours old, the last run completed a minute ago — its window
    /// opens 2 hours and a minute back. The winner's stored return rewritten (2,000 less: V930 holds a return to whole 1,000s): not read, not
    /// reported. Then the round's money moves again, 1,000 of the house's capital into its escrow and back under its reference: the round is
    /// read again, and the rewrite reported.
    /// </summary>
    [Fact]
    public async Task A_round_that_ended_before_the_window_is_read_again_once_its_money_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(
            db,
            $"""
            UPDATE game.russianroulette_round SET settled_at = settled_at - interval '3 hours' WHERE id = {played.Settled.Id};
            UPDATE ledger.transaction SET created_at = created_at - interval '3 hours'
             WHERE reference_kind = {LedgerReferenceKind.RussianRouletteRound} AND reference_id = {played.Settled.Id};
            UPDATE game.russianroulette_round_player SET returned = returned - 2000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id};
            """);
        await ReconcileRunRows.CompletedAsync(db, "1 minute");
        var (first, _) = CreateReconciler(db);

        var before = await first.RunAsync(Ct);

        Assert.True(before.IsClean, string.Join("; ", before.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RussianRouletteRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:russianroulette:again:in", house, escrow, 1_000, played.Settled.Id), Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:russianroulette:again:out", escrow, house, 1_000, played.Settled.Id), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Live.Id, TimeSpan.FromHours(1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.RussianRouletteGameKeepsItsSchedule, played.Live.Id);
    }

    private sealed record Played(
        RussianRouletteWorld World,
        RussianRouletteRoundRecord Settled,
        Outcome Drawn,
        string Key,
        RussianRouletteRoundRecord Steered,
        RussianRouletteRoundRecord Voided,
        RussianRouletteRoundRecord Live,
        TestPlayer Winner,
        TestPlayer Loser);

    /// <summary>
    /// A round of the draw settled (the winner on the gunman it leaves standing, the loser on the other); a round the admin's set result
    /// steered to the other hand firing first (the winner on the gunman the set result leaves standing, the loser on the one the draw would
    /// have), marked; a refunded round; a round still taking bets. The store's levers are off (no configuration): a round closes on its draw
    /// unless a test lays another outcome as the OWNER.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.OpenAsync(lease, Ct);
        var (drawn, key) = await world.CommitmentAsync(settled.Id);
        await world.TakeAsync(settled.Id, winner, Ct, (drawn.Winner, 5_000));
        await world.TakeAsync(settled.Id, loser, Ct, (drawn.Loser, 2_000));
        var close = await world.CloseAsync(lease, settled.Id, Ct);
        Assert.Equal((drawn, (ResultSource?)ResultSource.Drawn), (close.Outcome!, close.Source));
        await world.SettleAsync(lease, settled.Id, Ct);
        await world.PastEndAsync(settled.Id, Ct);

        var steered = await world.OpenAsync(lease, Ct);
        var (steeredDrawn, _) = await world.CommitmentAsync(steered.Id);
        var laid = Outcome.Of(Entries.OtherColour(steeredDrawn.Starter), steeredDrawn.Chamber);
        await world.TakeAsync(steered.Id, winner, Ct, (laid.Winner, 3_000));
        await world.TakeAsync(steered.Id, loser, Ct, (laid.Loser, 2_000));
        await world.CloseAndSettleOnAsync(lease, steered.Id, laid.Starter, laid.Chamber, Ct);
        await world.PastEndAsync(steered.Id, Ct);

        var voided = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(voided.Id, loser, Ct, (2, 4_000));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        var live = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(live.Id, loser, Ct, (1, 1_000));
        return new Played(world, settled, drawn, key, steered, voided, live, winner, loser);
    }

    /// <summary>Whether the round's md5 is the hash of the outcome it shows — what its 8006 tells the player to hash.</summary>
    private static async Task<bool> HashOfShownOutcomeAsync(TestDatabase db, long roundId)
    {
        var counter = await db.ScalarAsync<long>($"SELECT counter FROM game.russianroulette_round WHERE id = {roundId}");
        var starter = await db.ScalarAsync<short>($"SELECT starter FROM game.russianroulette_round WHERE id = {roundId}");
        var chamber = await db.ScalarAsync<short>($"SELECT chamber FROM game.russianroulette_round WHERE id = {roundId}");
        var key = await db.ScalarAsync<string>($"SELECT result_key FROM game.russianroulette_round WHERE id = {roundId}");
        var md5 = await db.ScalarAsync<string>($"SELECT md5 FROM game.russianroulette_round WHERE id = {roundId}");
        return md5 == Commitment.Of(counter, Outcome.Of(starter, chamber), key);
    }

    /// <summary>A transfer of <paramref name="amount"/> under the reference of round <paramref name="roundId"/>: one no round posts.</summary>
    private static LedgerCommand RoundTransfer(string key, AccountId from, AccountId to, long amount, long roundId) =>
        LedgerCommand.Create(
            IdempotencyKey.From(key), TransactionKind.Transfer, [new Posting(from, -amount), new Posting(to, amount)],
            new LedgerReference(LedgerReferenceKind.RussianRouletteRound, roundId));

    /// <summary>Rewrites rows as the OWNER, the triggers off: damage no code path could do.</summary>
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
