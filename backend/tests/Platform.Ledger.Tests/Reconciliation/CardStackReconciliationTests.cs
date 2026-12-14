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
/// THE RECONCILIATION OF THE TABLE STACK (docs/THIET-KE-VI-BAN.md §9 R1–R4), against sittings and rounds played through the
/// real store: a world of every kind reconciles clean; then each break — a cash-out skipped, chips put in a stack after its
/// cash-out, a cash-out short by a coin, a settlement paid to the wrong stacks, a row rewritten, a transaction no table would
/// post — is reported by the check it breaks, naming the player, the sitting or the round, and by nothing else.
/// </summary>
public sealed class CardStackReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Table A: Ann and Bob buy in (50,000 and 30,000); a round settled moving chips (Ann +9,800 after a rake of 200, Bob
    /// −10,000), one settled that moved none, one voided; then Ann's sitting ends — its 59,800 cashed out — and Bob stays.
    /// Table B: Cho and Dan buy in (40,000 each); a round settled moving chips (Cho +4,900 after a rake of 100, Dan −5,000),
    /// and one still playing.
    /// </summary>
    private sealed record Played(
        CardTableStackWorld World, long Moved, long Still, long Voided, long OtherMoved, long Playing,
        TestPlayer Ann, TestPlayer Bob, TestPlayer Cho, TestPlayer Dan, long AnnRow, long BobRow);

    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (a, aRows) = await world.TableOfAsync(ann, bob);
        var (b, bRows) = await world.TableOfAsync(cho, dan);
        await world.BuyAsync(a, aRows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(a, aRows[1], 1, bob, 0, 30_000);
        await world.BuyAsync(b, bRows[0], 0, cho, 0, 40_000);
        await world.BuyAsync(b, bRows[1], 1, dan, 0, 40_000);

        var (moved, _) = await world.DealtAsync(a, ann, bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(moved, 10_000, 10_000, -10_000), Ct));
        var (still, _) = await world.DealtAsync(a, ann, bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(still, 0, 0, 0), Ct));
        var (voided, _) = await world.DealtAsync(a, ann, bob);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(aRows[0], Ct)).Value);

        var (otherMoved, _) = await world.DealtAsync(b, cho, dan);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(otherMoved, 5_000, 5_000, -5_000), Ct));
        var (playing, _) = await world.DealtAsync(b, cho, dan);

        Assert.Equal((0L, 20_000L, 44_900L, 35_000L), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob), await world.Cards.StackAsync(cho), await world.Cards.StackAsync(dan)));
        return new Played(world, moved, still, voided, otherMoved, playing, ann, bob, cho, dan, aRows[0], aRows[1]);
    }

    [Fact]
    public async Task Sittings_and_rounds_of_the_table_stack_reconcile_clean_long_after_too_and_after_their_rake_is_collected()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, log) = CreateReconciler(db);

        var now = await reconciler.RunAsync(Ct);
        await AgeAsync(db, LedgerReconciler.CardStackStrandedAfter + TimeSpan.FromMinutes(1));
        var later = await reconciler.RunAsync(Ct);
        Assert.IsType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied>(await played.World.Store.CollectPendingRakeAsync(Ct));
        var collected = await reconciler.RunAsync(Ct);

        Assert.True(now.IsClean, Describe(now));
        Assert.True(later.IsClean, Describe(later));
        Assert.True(collected.IsClean, Describe(collected));
        Assert.DoesNotContain(log.Records, record => record.Level >= LogLevel.Warning);
    }

    /// <summary>R1 and R3, the lead's own case (§10): a sitting ended by a hand that skipped its cash-out.</summary>
    [Fact]
    public async Task A_sitting_ended_without_its_cash_out_is_reported_by_its_stranded_stack_and_by_what_it_never_paid_back_once_its_time_has_passed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.Cards.AsOwnerAsync($"UPDATE game.card_seat SET left_at = clock_timestamp() WHERE id = {played.BobRow}");

        var (reconciler, _) = CreateReconciler(db);
        Assert.True((await reconciler.RunAsync(Ct)).IsClean, "Within its time, the cash-out of stacks nobody uses is on its way.");
        await AgeAsync(db, LedgerReconciler.CardStackStrandedAfter + TimeSpan.FromSeconds(1));

        var report = await AssertBrokenAsync(db, (ReconciliationCheck.CardStackIsExplained, played.Bob.Id), (ReconciliationCheck.CardSittingPaysBackItsChips, played.BobRow));
        Assert.Contains("the table stack holds 20000", report.Violations[0].Detail + report.Violations[1].Detail, StringComparison.Ordinal);
        Assert.Contains($"sitting {played.BobRow} of player {played.Bob.Id} bought 30000 and won -10000 in its rounds, and nothing was paid back", Describe(report), StringComparison.Ordinal);
    }

    /// <summary>R1: chips that something else put in a stack after its sitting's cash-out ran.</summary>
    [Fact]
    public async Task Chips_put_in_a_stack_after_its_sittings_cash_out_are_reported_with_their_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.Cards.StrandAsync(played.Ann, 7_000);
        await AgeAsync(db, LedgerReconciler.CardStackStrandedAfter + TimeSpan.FromSeconds(1));

        var report = await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardStackIsExplained, played.Ann.Id),
            (ReconciliationCheck.CardStackMovesOnlyAtTheTables, await StrandedByAsync(db)));
        Assert.Contains($"its cash-out (tx:card-cashout:{played.AnnRow}) is applied", Describe(report), StringComparison.Ordinal);
    }

    /// <summary>R1 on an OPEN sitting, at once, no grace: its stack is exactly what it bought and won (review round 2, L5).</summary>
    [Fact]
    public async Task Chips_put_in_the_stack_of_an_open_sitting_are_reported_at_once_with_their_player_and_their_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.Cards.StrandAsync(played.Bob, 7_000);

        var report = await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardStackIsExplained, played.Bob.Id),
            (ReconciliationCheck.CardStackMovesOnlyAtTheTables, await StrandedByAsync(db)));
        Assert.Contains(
            $"player {played.Bob.Id}: the table stack holds 27000, and its open sitting {played.BobRow} bought 30000 and won -10000 in its rounds: 7000 is not accounted for",
            Describe(report),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// M1 (review round 2): a transaction referenced as a sitting that moves somebody else's money — here a "buy-in" of
    /// Ann's sitting from Cho's main account to Cho's stack. Reported with its transaction; and Cho's open sitting does not
    /// account for the chip. Ann's sitting is not blamed: what it bought is read on Ann's own stack only.
    /// </summary>
    [Fact]
    public async Task A_transaction_referenced_as_a_sitting_that_moves_another_players_money_is_reported_with_its_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var choStack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, played.Cho.Id, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:sitting:foreign"),
                TransactionKind.TableBuyIn,
                [new Posting(played.Cho.Main, -1), new Posting(choStack, 1)],
                new LedgerReference(LedgerReferenceKind.CardSeat, played.AnnRow)),
            Ct);
        var foreign = await db.ScalarAsync<long>("SELECT id FROM ledger.transaction WHERE idempotency_key = 'test:sitting:foreign'");

        var report = await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardSittingMovesItsPlayersOwnChips, foreign),
            (ReconciliationCheck.CardStackIsExplained, played.Cho.Id));
        Assert.Contains($"is referenced as sitting {played.AnnRow}, of player {played.Ann.Id}", Describe(report), StringComparison.Ordinal);
    }

    /// <summary>R3: a cash-out a coin short — the stack keeps the coin, the sitting does not account for it.</summary>
    [Fact]
    public async Task A_cash_out_short_of_what_its_sitting_bought_and_won_is_reported_with_its_sitting()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var cashOut = await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-cashout:{played.AnnRow}'");
        var stack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, played.Ann.Id, Ct);
        await CorruptAsync(
            db,
            $"UPDATE ledger.entry SET amount = amount + 1 WHERE transaction_id = {cashOut} AND account_id = {stack.Value}",
            $"UPDATE ledger.entry SET amount = amount - 1 WHERE transaction_id = {cashOut} AND account_id = {played.Ann.Main.Value}",
            $"UPDATE ledger.account SET balance = balance + 1 WHERE id = {stack.Value}",
            $"UPDATE ledger.account SET balance = balance - 1 WHERE id = {played.Ann.Main.Value}");

        var report = await AssertBrokenAsync(db, (ReconciliationCheck.CardSittingPaysBackItsChips, played.AnnRow));
        Assert.Contains("its cash-out paid back 59799: 1 is not accounted for", report.Violations[0].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// R2: the right total moved between the wrong stacks — the two seats' entries swapped (the balances moved with them).
    /// And R1 sees it on both stacks at once: their sittings are open, and neither stack is what its sitting bought and won.
    /// </summary>
    [Fact]
    public async Task A_settlement_between_the_stacks_that_paid_the_wrong_seats_is_reported_with_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var settle = await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TableStackRound} AND reference_id = {played.OtherMoved}");
        var (cho, dan) = (await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, played.Cho.Id, Ct), await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, played.Dan.Id, Ct));
        await CorruptAsync(
            db,
            $"UPDATE ledger.entry SET amount = CASE account_id WHEN {cho.Value} THEN -5000 ELSE 4900 END WHERE transaction_id = {settle} AND account_id IN ({cho.Value}, {dan.Value})",
            $"UPDATE ledger.account SET balance = balance - 9900 WHERE id = {cho.Value}",
            $"UPDATE ledger.account SET balance = balance + 9900 WHERE id = {dan.Value}");

        await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardRoundPostsWhatItsRowsSay, played.OtherMoved),
            (ReconciliationCheck.CardStackIsExplained, played.Cho.Id),
            (ReconciliationCheck.CardStackIsExplained, played.Dan.Id));
    }

    /// <summary>R2: a seat's chips after that are not its chips and its net — and a seat holding chips above the round's largest.</summary>
    [Fact]
    public async Task A_round_of_the_table_stack_whose_rows_do_not_add_up_is_reported_with_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(
            db,
            $"UPDATE game.card_round_seat SET chips_after = chips_after + 1 WHERE round_id = {played.Moved} AND seat = 0",
            $"UPDATE game.card_round_seat AS s SET hold = r.hold + 1 FROM game.card_round AS r WHERE r.id = s.round_id AND s.round_id = {played.Playing} AND s.seat = 1");

        var report = await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundRowsAddUp, played.Moved), (ReconciliationCheck.CardRoundRowsAddUp, played.Playing));
        Assert.Contains("1 seats' chips after are not their chips and their net where the settlement left their stack", Describe(report), StringComparison.Ordinal);
        Assert.Contains("1 seats hold chips above the round's largest", Describe(report), StringComparison.Ordinal);
    }

    /// <summary>
    /// R2, the other half: a seat's chips after that ARE its chips and its net, but not where the settlement's entry left its
    /// stack. Only the entry tells — the check finds it among the settlement's own entries, by its account's kind and player
    /// (CardRoundRowsSql, 2026-12-14); the chips-and-net half above does not need it.
    /// </summary>
    [Fact]
    public async Task A_seats_chips_after_that_are_not_where_the_settlement_left_its_stack_are_reported_with_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var settle = await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TableStackRound} AND reference_id = {played.Moved}");
        var annStack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, played.Ann.Id, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.entry WHERE transaction_id = {settle} AND account_id = {annStack.Value}"));
        await CorruptAsync(db, $"UPDATE ledger.entry SET balance_after = balance_after + 1 WHERE transaction_id = {settle} AND account_id = {annStack.Value}");

        var report = await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundRowsAddUp, played.Moved));
        Assert.Contains("1 seats' chips after are not their chips and their net where the settlement left their stack", Describe(report), StringComparison.Ordinal);
    }

    /// <summary>
    /// R2: a round of the table stack has no hold and no void — a transaction of the hold model's reference that names one
    /// is found; and so is a transaction of the table stack's reference that names no round.
    /// </summary>
    [Fact]
    public async Task A_ledger_transaction_that_names_a_round_of_the_table_stack_it_should_not_and_one_that_names_no_round_are_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"test:stray:{played.Voided}"),
                TransactionKind.Transfer,
                [new Posting(played.Cho.Main, -1), new Posting(played.Dan.Main, 1)],
                new LedgerReference(LedgerReferenceKind.TableRound, played.Voided)),
            Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:stray:stack"),
                TransactionKind.Transfer,
                [new Posting(played.Dan.Main, -1), new Posting(played.Cho.Main, 1)],
                new LedgerReference(LedgerReferenceKind.TableStackRound, 999_999)),
            Ct);

        var report = await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardRoundHasExactlyItsTransactions, played.Voided),
            (ReconciliationCheck.CardRoundHasExactlyItsTransactions, 999_999));
        Assert.Contains(
            $"round {played.Voided} (status 3, the table stack) has 0 settlements between its stacks and 1 other ledger transactions: it must have no settlement and nothing else",
            Describe(report),
            StringComparison.Ordinal);
    }

    /// <summary>The ledger transaction the last <see cref="CardTableWorld.StrandAsync"/> posted.</summary>
    private static Task<long> StrandedByAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT id FROM ledger.transaction WHERE idempotency_key LIKE 'test:strand:%' ORDER BY id DESC LIMIT 1");

    /// <summary>The ledger's clock moved back: every sitting and every round of the world ended, or began, that much earlier.</summary>
    private static Task AgeAsync(TestDatabase db, TimeSpan by)
    {
        var interval = $"interval '{(long)by.TotalMilliseconds} milliseconds'";
        return CorruptAsync(
            db,
            $"UPDATE game.card_seat SET seated_at = seated_at - {interval}, left_at = left_at - {interval}",
            $"UPDATE game.card_round SET held_at = held_at - {interval}, ended_at = ended_at - {interval}");
    }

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

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the sittings' balance changes.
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
        string.Join(Environment.NewLine, report.Violations.Select(v => $"{v.Check} ({v.Subject}): {v.Detail}"));
}
