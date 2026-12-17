using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Reconciliation;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Keno.TwentyOfEighty;

/// <summary>
/// The reconciler's checks of Keno 2415's rounds (<see cref="KenoTwentyOfEightyReconciliation"/>), against rounds played through the real
/// store. Each check gets its own break — a ledger transaction no round would post, or a row rewritten as the OWNER — and must report it: the
/// right check, the right round. And the version's kinds of money (reference 38, account 76) are claimed: a run over its rounds is clean.
/// </summary>
public sealed class KenoTwentyOfEightyReconciliationTests(PostgresFixture fixture)
{
    /// <summary>The first twenty balls: total 210 — Xỉu wins, Tài loses.</summary>
    private static readonly int[] Total210 = [.. Enumerable.Range(1, 20)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_reconcile_clean_their_kinds_claimed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.keno_twenty_of_eighty_round"));
        Assert.Equal(1_000, await played.World.EscrowAsync(played.Live.Id, Ct));
        // The run read the version's money: transactions of reference 38 and escrows of kind 76 there are, and no check said a word.
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.KenoTwentyOfEightyRound}") >= 5);
        Assert.Equal(3, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.KenoTwentyOfEightyRoundEscrow}"));
        // The winner: Xỉu 5,000 × 1.92 = 9,600, of 5,000 staked.
        Assert.Equal(100_000 - 5_000 + 9_600, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.KenoTwentyOfEightyRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:keno2415:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.KenoTwentyOfEightyRoundEscrow, played.Live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:keno2415:live", played.Winner.Main, escrow, 1_000), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyLiveRoundEscrowHoldsItsBets, played.Live.Id);
    }

    [Fact]
    public async Task A_bet_taken_away_behind_the_books_back_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"DELETE FROM game.keno_twenty_of_eighty_bet WHERE round_id = {played.Live.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoTwentyOfEightyPositionsEqualTheirBets && v.Subject == played.Live.Id);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoTwentyOfEightyLiveRoundEscrowHoldsItsBets && v.Subject == played.Live.Id);
    }

    /// <summary>
    /// Balls rewritten behind the books: the money agrees with the stored returns, and only settling again can tell. The last twenty balls,
    /// total 1,410: Tài wins, Xỉu loses.
    /// </summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_balls_give_is_reported_though_the_money_agrees_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round SET balls = ARRAY[{string.Join(',', Enumerable.Range(61, 20))}]::smallint[] WHERE id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyRoundGotWhatItsBallsSay, played.Settled.Id);
    }

    /// <summary>A rate rewritten behind the books: the balls are right, the return is not what a bet at that rate gives.</summary>
    [Fact]
    public async Task A_return_that_is_not_what_the_bets_rate_gives_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.keno_twenty_of_eighty_bet SET rate = 200 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyRoundGotWhatItsBallsSay, played.Settled.Id);
    }

    [Fact]
    public async Task A_settled_round_whose_ledger_did_not_move_as_its_positions_say_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await RewriteAsync(db, $"UPDATE game.keno_twenty_of_eighty_round_player SET returned = returned + 1000 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.KenoTwentyOfEightyRoundPaidEachPlayerItsReturn && v.Subject == played.Settled.Id);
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
                IdempotencyKey.From("reconcile:keno2415:refund"), TransactionKind.Transfer,
                [new Posting(played.Loser.Main, -1_000), new Posting(house, 1_000)],
                new LedgerReference(LedgerReferenceKind.KenoTwentyOfEightyRound, played.Voided.Id)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyRoundPaidEachPlayerItsReturn, played.Voided.Id);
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
        await db.Ledger.PostAsync(RoundTransfer("reconcile:keno2415:outsider", house, outsider.Main, 1_000, played.Settled.Id), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyRoundPaidEachPlayerItsReturn, played.Settled.Id);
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
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.KenoTwentyOfEightyRoundEscrow, played.Voided.Id, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:keno2415:escrow:in", house, escrow, 1_000, played.Voided.Id), Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:keno2415:escrow:out", escrow, house, 1_000, played.Settled.Id), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyRoundPaidEachPlayerItsReturn, played.Settled.Id);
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
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.KenoTwentyOfEightyRoundEscrow, missing, Ct);
        await db.Ledger.PostAsync(RoundTransfer("reconcile:keno2415:missing", house, escrow, 1_000, missing), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyRoundPaidEachPlayerItsReturn, missing);
    }

    /// <summary>
    /// The other way reads the window alone: the same payment to an outsider, made 3 hours ago, the last run completed a minute ago — its
    /// window opens 2 hours and a minute back. Not reported: a run 3 hours ago read it.
    /// </summary>
    [Fact]
    public async Task A_round_transaction_older_than_the_window_is_not_read_the_other_way()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var outsider = await played.World.Players.PlayerAsync(100_000, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var posted = await db.Ledger.PostAsync(RoundTransfer("reconcile:keno2415:old", house, outsider.Main, 1_000, played.Settled.Id), Ct);
        await RewriteAsync(db, $"UPDATE ledger.transaction SET created_at = created_at - interval '3 hours' WHERE id = {posted.TransactionId}");
        await ReconcileRunRows.CompletedAsync(db, "1 minute");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Live.Id, TimeSpan.FromHours(1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.KenoTwentyOfEightyGameKeepsItsSchedule, played.Live.Id);
    }

    private sealed record Played(
        KenoTwentyOfEightyWorld World, KenoTwentyOfEightyRoundRecord Settled, KenoTwentyOfEightyRoundRecord Voided, KenoTwentyOfEightyRoundRecord Live,
        TestPlayer Winner, TestPlayer Loser);

    /// <summary>A settled round, a refunded round and a round still taking bets.</summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(settled.Id, winner, TwentyOfEightyBetType.Small, 5_000, Ct);
        await world.TakeAsync(settled.Id, loser, TwentyOfEightyBetType.Big, 2_000, Ct);
        await world.CloseAndSettleOnAsync(lease, settled.Id, Total210, Ct);
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(30), Ct);

        var voided = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(voided.Id, loser, TwentyOfEightyBetType.Water, 4_000, Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        var live = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(live.Id, loser, TwentyOfEightyBetType.Gold, 1_000, Ct);
        return new Played(world, settled, voided, live, winner, loser);
    }

    /// <summary>A transfer of <paramref name="amount"/> under the reference of round <paramref name="roundId"/>: one no round posts.</summary>
    private static LedgerCommand RoundTransfer(string key, AccountId from, AccountId to, long amount, long roundId) =>
        LedgerCommand.Create(
            IdempotencyKey.From(key), TransactionKind.Transfer, [new Posting(from, -amount), new Posting(to, amount)],
            new LedgerReference(LedgerReferenceKind.KenoTwentyOfEightyRound, roundId));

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
