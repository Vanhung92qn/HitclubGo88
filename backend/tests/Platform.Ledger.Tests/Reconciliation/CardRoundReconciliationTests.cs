using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// THE RECONCILIATION OF CARD ROUNDS (docs/THIET-KE-P6.md §5.17; V27; step P6.2b), against rounds played through the real
/// store. Rounds of every kind reconcile clean; then each break — a ledger transaction no table would post, or a row
/// rewritten as the OWNER — is reported by the check it breaks, naming the round (or the player, or the transaction),
/// and by nothing else.
/// </summary>
public sealed class CardRoundReconciliationTests(PostgresFixture fixture)
{
    private const long Hold = CardTableWorld.Hold;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Four rounds: one settled with a rake, one settled with a seat that lost exactly its hold (no entry on its main
    /// account), one voided, one playing.
    /// </summary>
    private sealed record Played(
        CardTableWorld World, long Settled, long ExactHold, long Voided, long Playing,
        TestPlayer Ann, TestPlayer Bob, TestPlayer Cho, TestPlayer Dan, TestPlayer Eve, TestPlayer Fay, TestPlayer Gus, TestPlayer Hal);

    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await CardTableWorld.CreateAsync(db);
        var p = new TestPlayer[8];
        for (var i = 0; i < p.Length; i++)
        {
            p[i] = await world.PlayerAsync();
        }

        var (_, settled) = await world.HeldAsync(p[0], p[1]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settled, 7_000, -7_000, 7_000), Ct));
        var (_, exactHold) = await world.HeldAsync(p[2], p[3]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(exactHold, Hold, -Hold, Hold), Ct));
        var (_, voided) = await world.HeldAsync(p[4], p[5]);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        var (_, playing) = await world.HeldAsync(p[6], p[7]);
        return new Played(world, settled, exactHold, voided, playing, p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7]);
    }

    [Fact]
    public async Task Card_rounds_held_settled_voided_and_collected_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, log) = CreateReconciler(db);

        var before = await reconciler.RunAsync(Ct);
        var collected = Assert.IsType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied>(await played.World.Store.CollectPendingRakeAsync(Ct));
        var after = await reconciler.RunAsync(Ct);

        Assert.True(before.IsClean, Describe(before));
        Assert.True(after.IsClean, Describe(after));
        Assert.Equal(140 + 2_000, collected.Value.Amount);
        Assert.DoesNotContain(log.Records, record => record.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task A_table_stack_that_holds_money_no_round_explains_is_reported_with_its_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.StrandAsync(played.Ann, 5);

        // And the transfer that put it there is no card table's: only the tables move a table stack.
        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardTableStackHoldsItsLiveHolds, played.Ann.Id),
            (ReconciliationCheck.CardStackMovesOnlyAtTheTables, await StrandedByAsync(db)));
    }

    /// <summary>The other way: a stack drained below the hold of the round its player plays — the hold is no longer there to return.</summary>
    [Fact]
    public async Task A_table_stack_drained_below_the_hold_of_a_round_playing_is_reported_with_its_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.StrandAsync(played.Hal, -1);

        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardTableStackHoldsItsLiveHolds, played.Hal.Id),
            (ReconciliationCheck.CardStackMovesOnlyAtTheTables, await StrandedByAsync(db)));
    }

    /// <summary>V27's own case: a hold that took A's main account twice and B's not at all — every total still right.</summary>
    [Fact]
    public async Task A_hold_that_took_one_seats_main_account_twice_and_the_others_not_at_all_is_reported_with_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var hold = await TransactionOfAsync(db, played.Playing, TransactionKind.TableHold);
        await CorruptAsync(
            db,
            $"UPDATE ledger.entry SET amount = amount * 2 WHERE transaction_id = {hold} AND account_id = {played.Gus.Main.Value}",
            $"DELETE FROM ledger.entry WHERE transaction_id = {hold} AND account_id = {played.Hal.Main.Value}",
            $"UPDATE ledger.account SET balance = balance - {Hold} WHERE id = {played.Gus.Main.Value}",
            $"UPDATE ledger.account SET balance = balance + {Hold} WHERE id = {played.Hal.Main.Value}");

        await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundPostsWhatItsRowsSay, played.Playing));
    }

    /// <summary>The right total paid to the wrong seats: the two seats' main entries swapped (the balances moved with them).</summary>
    [Fact]
    public async Task A_settlement_that_paid_the_right_total_to_the_wrong_seats_is_reported_with_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var settle = await TransactionOfAsync(db, played.Settled, TransactionKind.Settle);
        const long Swing = (Hold + 6_860) - (Hold - 7_000);
        await CorruptAsync(
            db,
            $"UPDATE ledger.entry SET amount = CASE account_id WHEN {played.Ann.Main.Value} THEN {Hold + 6_860} ELSE {Hold - 7_000} END WHERE transaction_id = {settle} AND account_id IN ({played.Ann.Main.Value}, {played.Bob.Main.Value})",
            $"UPDATE ledger.account SET balance = balance + {Swing} WHERE id = {played.Ann.Main.Value}",
            $"UPDATE ledger.account SET balance = balance - {Swing} WHERE id = {played.Bob.Main.Value}");

        await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundPostsWhatItsRowsSay, played.Settled));
    }

    [Fact]
    public async Task A_seats_result_rewritten_is_reported_by_the_rows_and_by_the_postings()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.card_round_seat SET net = net - 1000 WHERE round_id = {played.Settled} AND seat = 0");

        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardRoundRowsAddUp, played.Settled),
            (ReconciliationCheck.CardRoundPostsWhatItsRowsSay, played.Settled));
    }

    [Fact]
    public async Task A_seats_balance_after_that_is_not_where_its_main_account_was_left_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.card_round_seat SET balance_after = balance_after + 1 WHERE round_id = {played.Settled} AND seat = 1");

        var report = await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundRowsAddUp, played.Settled));
        Assert.Contains("1 seats' balance after is not where the settlement left their main account", report.Violations[0].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_round_with_a_ledger_transaction_it_should_not_have_and_one_that_refers_to_no_round_are_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:stray:1"), TransactionKind.Transfer,
                [new Posting(played.Ann.Main, -1), new Posting(played.Bob.Main, 1)], new LedgerReference(LedgerReferenceKind.TableRound, played.Voided)),
            Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:stray:2"), TransactionKind.Transfer,
                [new Posting(played.Bob.Main, -1), new Posting(played.Ann.Main, 1)], new LedgerReference(LedgerReferenceKind.TableRound, 999_999)),
            Ct);

        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardRoundHasExactlyItsTransactions, played.Voided),
            (ReconciliationCheck.CardRoundHasExactlyItsTransactions, 999_999));
    }

    [Fact]
    public async Task A_rake_booked_on_another_pending_account_than_its_round_names_is_reported_with_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var settle = await TransactionOfAsync(db, played.Settled, TransactionKind.Settle);
        var shard = CardTableStore.RakeShardOf(played.Settled);
        var other = (shard + 2) % CardTableStore.RakeShards;
        await CorruptAsync(
            db,
            $"UPDATE ledger.entry SET account_id = (SELECT id FROM ledger.account WHERE kind = 32 AND owner_id = {other}) WHERE transaction_id = {settle} AND account_id = (SELECT id FROM ledger.account WHERE kind = 32 AND owner_id = {shard})",
            $"UPDATE ledger.account SET balance = balance - 140 WHERE kind = 32 AND owner_id = {shard}",
            $"UPDATE ledger.account SET balance = balance + 140 WHERE kind = 32 AND owner_id = {other}");

        await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundPostsWhatItsRowsSay, played.Settled));
    }

    /// <summary>Coins put on a pending rake account by something that is no settlement: the entry is reported, and the total no longer adds up.</summary>
    [Fact]
    public async Task A_pending_rake_account_credited_by_anything_but_a_settlement_is_reported_and_the_rake_no_longer_adds_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var shard = await db.ScalarAsync<long>("SELECT id FROM ledger.account WHERE kind = 32 AND owner_id = 5");
        var issued = await db.Ledger.PostAsync(Platform.Ledger.Tests.Correctness.Commands.Issue("test:pending:1", issuance, new AccountId(shard), 50), Ct);

        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardRakeIsAccountedFor, issued.TransactionId),
            (ReconciliationCheck.CardRakeIsAccountedFor, null));
    }

    /// <summary>A "collection" that pays a player out of the pending rake: the entry is reported, and what left the pending accounts reached no house_rake.</summary>
    [Fact]
    public async Task A_collection_that_pays_anything_but_house_rake_is_reported_and_the_rake_no_longer_adds_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var shard = new AccountId(await db.ScalarAsync<long>($"SELECT id FROM ledger.account WHERE kind = 32 AND owner_id = {CardTableStore.RakeShardOf(played.Settled)}"));
        var stolen = await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:collect:1"), TransactionKind.Transfer,
                [new Posting(shard, -100), new Posting(played.Ann.Main, 100)], new LedgerReference(LedgerReferenceKind.CardRakeCollection, 1)),
            Ct);

        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardRakeIsAccountedFor, stolen.TransactionId),
            (ReconciliationCheck.CardRakeIsAccountedFor, null));
    }

    [Fact]
    public async Task A_quarantined_round_is_reported_until_an_operator_voids_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await played.World.Store.QuarantineAsync(played.Playing, CardTableWorld.UnderReview, Ct)).Value);

        await AssertBrokenAsync(db, (ReconciliationCheck.NoQuarantinedCardRound, played.Playing));
        Assert.IsType<MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Applied>(await played.World.Store.OperatorVoidAsync(played.Playing, SlotCommands.OperatorVoidNotice, "hung", "examined", Ct));
        var (reconciler, _) = CreateReconciler(db);
        var after = await reconciler.RunAsync(Ct);
        Assert.True(after.IsClean, Describe(after));
    }

    /// <summary>A round playing under its CLOSED table: nothing to say inside the resolver's grace and two of its passes; past them, it is in doubt.</summary>
    [Fact]
    public async Task A_round_playing_under_a_table_closed_longer_than_the_resolvers_grace_is_reported_in_doubt()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var table = await db.ScalarAsync<long>($"SELECT table_id FROM game.card_round WHERE id = {played.Playing}");
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await played.World.Store.CloseTableAsync(table, Ct)).Value);
        var (reconciler, _) = CreateReconciler(db);

        var justClosed = await reconciler.RunAsync(Ct);
        await CorruptAsync(db, $"UPDATE game.card_table SET closed_at = closed_at - interval '{(long)LedgerReconciler.CardRoundInDoubtAfter.TotalSeconds + 1} seconds' WHERE id = {table}");

        Assert.True(justClosed.IsClean, Describe(justClosed));
        await AssertBrokenAsync(db, (ReconciliationCheck.NoCardRoundLeftInDoubt, played.Playing));
    }

    /// <summary>
    /// A round that outlives its host: one left playing under an epoch its slot has left (the slot's next start missed it),
    /// and one playing for longer than any round lasts (its host hangs) — each reported with its round.
    /// </summary>
    [Fact]
    public async Task A_round_that_plays_under_an_epoch_its_slot_left_or_for_longer_than_any_round_lasts_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (_, old) = await played.World.HeldAsync(await played.World.PlayerAsync(), await played.World.PlayerAsync());
        await CorruptAsync(
            db,
            $"UPDATE game.card_round SET held_at = now() - interval '{(long)LedgerReconciler.CardRoundOutlivesItsHostAfter.TotalMinutes + 1} minutes' WHERE id = {old}");
        var (reconciler, _) = CreateReconciler(db);
        var youngEnough = await reconciler.RunAsync(Ct);
        await CorruptAsync(db, $"UPDATE game.card_round SET held_at = now() WHERE id = {old}", "UPDATE game.card_host SET epoch = epoch + 1 WHERE slot = 1");

        Assert.Equal([$"{ReconciliationCheck.NoCardRoundOutlivesItsHost} {old}"], youngEnough.Violations.Select(v => $"{v.Check} {v.Subject}"));
        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.NoCardRoundOutlivesItsHost, played.Playing),
            (ReconciliationCheck.NoCardRoundOutlivesItsHost, old));
    }

    // ---------------------------------------------------------------------------------------------------------------------

    private static async Task<ReconciliationReport> AssertBrokenAsync(TestDatabase db, params (ReconciliationCheck Check, long? Subject)[] expected)
    {
        var (reconciler, log) = CreateReconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.False(report.IsClean);
        Assert.Equal(
            expected.Select(e => $"{e.Check} {e.Subject}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));
        foreach (var violation in report.Violations)
        {
            Assert.Contains(log.Records, record => record.Level == LogLevel.Error && record.Message.Contains(violation.Detail, StringComparison.Ordinal));
        }

        return report;
    }

    /// <summary>The ledger transaction the last <see cref="CardTableWorld.StrandAsync"/> posted.</summary>
    private static Task<long> StrandedByAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT id FROM ledger.transaction WHERE idempotency_key LIKE 'test:strand:%' ORDER BY id DESC LIMIT 1");

    private static async Task<long> TransactionOfAsync(TestDatabase db, long roundId, TransactionKind kind) =>
        await db.ScalarAsync<long>(
            $"SELECT id FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TableRound} AND reference_id = {roundId} AND kind = {(short)kind}");

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>Rewrites rows as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, params string[] statements)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            Assert.True(await command.ExecuteNonQueryAsync(Ct) >= 1, sql);
        }

        await transaction.CommitAsync(Ct);
    }

    private static string Describe(ReconciliationReport report) =>
        string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}"));
}
