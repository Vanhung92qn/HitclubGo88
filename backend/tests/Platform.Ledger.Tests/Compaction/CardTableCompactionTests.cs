using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// P7b by CLOSED card table (V506, docs/THIET-KE-P7B-BAN-BAI.md part (b)), on real PostgreSQL as the runtime role: a table closed over
/// 30 days ago goes whole — its rounds, its sittings and their buy-ins, and every ledger transaction naming them — once none of its
/// sittings is its player's last (and the sitting after each began a quarter of an hour ago), it has no report, and its rounds are in
/// the supplemented statistics; its money is what its rows say, or the batch is refused whole. Balances do not move a coin, and every
/// check of the reconciliation stays clean.
/// </summary>
public sealed class CardTableCompactionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The closed table of the table stack and the closed table of the hold model go, whole, in one batch after the hold model's round
    /// (kind 3): every row of theirs, every ledger transaction naming their sittings and rounds, recorded first — and nothing else. No
    /// balance moves; the open tables, the sittings there and the hold answers of the rounds stay; lifetimes stay what they were; and
    /// the whole reconciliation is clean — through the two checks that name a transaction left of a sitting or a round that is gone,
    /// which do name such a transaction afterwards.
    /// </summary>
    [Fact]
    public async Task A_closed_table_goes_whole_and_every_check_of_the_books_stays_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db);
        long[] sittings = [world.AnnAtClosed, world.BobAtClosed];
        long[] rounds = [world.Settled, world.Voided];
        Assert.Equal(6L, await world.TransactionsNamingAsync(sittings, rounds));
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Empty(await world.BooksViolationsAsync());
        await world.RollUpAsync();
        var candidates = await world.CandidatesAsync();
        Assert.Contains(world.Closed, candidates);
        Assert.DoesNotContain(world.HoldClosed, candidates);
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        var times = await db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT concat_ws(' ', (SELECT min(ended_at) FROM game.card_round WHERE id IN ({world.Settled}, {world.Voided})),
                             (SELECT max(ended_at) FROM game.card_round WHERE id IN ({world.Settled}, {world.Voided})),
                             (SELECT min(closed_at) FROM game.card_table WHERE id IN ({world.Closed}, {world.HoldClosed})),
                             (SELECT max(closed_at) FROM game.card_table WHERE id IN ({world.Closed}, {world.HoldClosed})))
            """));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.Equal(1L, summary.Compacted.Single(k => k.ReferenceKind == LedgerReferenceKind.TableRound).Rounds);
        var tables = Assert.IsType<CompactedTables>(summary.Tables);
        Assert.Null(tables.Failed);
        Assert.Equal((1, 2L, 2L, 6L, 13L), (tables.Batches, tables.Tables, tables.Rounds, tables.Transactions, tables.Entries));
        Assert.Equal(
            "game.card_buy_in=3 game.card_round=2 game.card_round_seat=4 game.card_seat=4 game.card_table=2",
            string.Join(' ', tables.RowsDeleted.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key}={r.Value}")));

        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.HoldClosed));
        Assert.Equal(0L, await world.TransactionsNamingAsync(sittings, rounds));
        Assert.Equal("1 2 0 0 0", await world.RowsOfAsync(world.Open));
        Assert.Equal("1 2 0 1 2", await world.RowsOfAsync(world.HoldOpen));
        Assert.Equal(2L, await world.CountAsync(string.Create(CultureInfo.InvariantCulture,
            $"game.card_hold_answer WHERE round_id IN ({world.Settled}, {world.Voided})")));
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // The record: the tables in their own columns, the rounds in the rounds' — what each account lost and gained, to the coin.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture,
                $"10 2 {Math.Min(world.Closed, world.HoldClosed)} {Math.Max(world.Closed, world.HoldClosed)} 2 {world.Settled} {world.Voided} 6 13 0 0"),
            await db.ScalarAsync<string>(
                """
                SELECT concat_ws(' ', b.reference_kind, b.tables, b.first_table_id, b.last_table_id, b.rounds, b.first_round_id, b.last_round_id,
                                 b.transactions, b.entries, b.escrow_entries, b.escrows)
                  FROM ledger.compaction_batch AS b WHERE b.reference_kind = 10
                """));
        Assert.Equal(times, await db.ScalarAsync<string>(
            "SELECT concat_ws(' ', b.ended_from, b.ended_until, b.closed_from, b.closed_until) FROM ledger.compaction_batch AS b WHERE b.reference_kind = 10"));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture,
                $"1/{world.Ann.Id}:60000/69800 1/{world.Bob.Id}:30000/20000 3/{world.Ann.Id}:69800/69800 3/{world.Bob.Id}:30000/30000 32:0/200"),
            await db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"""
                SELECT string_agg(a.kind || CASE WHEN a.kind = 32 THEN '' ELSE '/' || a.owner_id END || ':' || c.debited || '/' || c.credited,
                                  ' ' ORDER BY a.kind, a.owner_id)
                  FROM ledger.compaction_account AS c
                  JOIN ledger.compaction_batch AS b ON b.id = c.batch_id AND b.reference_kind = 10
                  JOIN ledger.account AS a ON a.id = c.account_id
                 WHERE c.game_id = {CardTableStackWorld.Game}
                """)));

        Assert.Empty(await world.BooksViolationsAsync());

        // Those two checks see what is left: a buy-in naming Ann's sitting that is gone, a settlement naming a round that is gone.
        var annStack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, world.Ann.Id, Ct);
        var bobStack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, world.Bob.Id, Ct);
        var buyIn = await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:a-buy-in-of-a-sitting-gone"), TransactionKind.TableBuyIn,
                [new Posting(world.Ann.Main, -100), new Posting(annStack, 100)], new LedgerReference(LedgerReferenceKind.CardSeat, world.AnnAtClosed)),
            Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:a-settlement-of-a-round-gone"), TransactionKind.Settle,
                [new Posting(annStack, -50), new Posting(bobStack, 50)], new LedgerReference(LedgerReferenceKind.TableStackRound, world.Settled)),
            Ct);
        var after = await world.BooksViolationsAsync();
        Assert.Contains($"{ReconciliationCheck.CardSittingMovesItsPlayersOwnChips} {buyIn.TransactionId}", after);
        Assert.Contains($"{ReconciliationCheck.CardRoundHasExactlyItsTransactions} {world.Settled}", after);
    }

    /// <summary>
    /// Rule 4: a table where a player sat for the LAST time stays — whole — and every check reading the last sitting (R1, the cash-out
    /// of an ended sitting) keeps it; the hold model's table goes.
    /// </summary>
    [Fact]
    public async Task A_table_holding_the_last_sitting_of_a_player_stays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, bobSitsAgain: false);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.Equal(1L, summary.Tables!.Tables);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.HoldClosed));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>Rule 5: a reported table stays whole — the report is evidence; the hold model's table goes.</summary>
    [Fact]
    public async Task A_reported_table_stays_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, age: false);
        Assert.IsType<StoreAnswer<long>.Done>(await world.Store.RecordReportAsync(new TableReport(world.Closed, null, world.Ann.Id, []), Ct));
        await TableStackDays.AgeAsync(db, ClosedCardTables.Age);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.Equal(1L, summary.Tables!.Tables);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.HoldClosed));
    }

    /// <summary>
    /// Rule 7: a table whose rounds ended on a day the statistics count without their table-stack rounds (no supplement) is not a
    /// candidate, and asked for, the batch is refused, naming it; once supplemented, it goes.
    /// </summary>
    [Fact]
    public async Task A_table_whose_rounds_the_statistics_do_not_count_yet_stays_until_they_do()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.RollUpAsync(supplement: false);

        Assert.DoesNotContain(world.Closed, await world.CandidatesAsync());
        var run = await world.StartRunAsync();
        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.CompactTablesAsync(run, world.Closed));
        Assert.Equal("LDG08", refused.SqlState);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"table(s) {world.Closed}:"), refused.MessageText, StringComparison.Ordinal);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));

        await StatisticsSupplement.RunAsync(db.App, "the tests", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, Ct);

        Assert.Contains(world.Closed, await world.CandidatesAsync());
        await world.CompactTablesAsync(run, world.Closed);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
    }

    /// <summary>
    /// Rule 7, its other half: rounds that ended before the FIRST day rolled up are in no day of the statistics — the release before
    /// V505 could start the roll-up after a table-stack round had ended, and report.supplement_day refuses that first day. Their table
    /// is not a candidate, whatever the days after it say.
    /// </summary>
    [Fact]
    public async Task A_table_whose_rounds_ended_before_the_first_day_rolled_up_stays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        var after = (await world.DayOfAsync("SELECT max(ended_at) FROM game.card_round")).AddDays(1);

        await world.RollUpAsync(supplement: false, from: after);

        Assert.Equal(after, await db.ScalarAsync<DateOnly>("SELECT min(business_day) FROM report.rollup_day"));
        Assert.DoesNotContain(world.Closed, await world.CandidatesAsync());
    }

    /// <summary>
    /// Rule 7 and the horizon: a round that ended after the newest day rolled up is in no day of the statistics yet — its table is
    /// no candidate even under a limit past the horizon (a caller's own: the candidates never reach beyond it). The newest days taken
    /// back, the horizon 35 days ago; the voided round ended 33 days ago, under its closed table.
    /// </summary>
    [Fact]
    public async Task A_table_whose_round_ended_after_the_statistics_horizon_stays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.RollUpAsync();
        var horizon = await world.DayOfAsync("SELECT now() - interval '35 days'");
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"""
            DELETE FROM report.rollup_supplement WHERE business_day > '{horizon:yyyy-MM-dd}';
            DELETE FROM report.player_day WHERE business_day > '{horizon:yyyy-MM-dd}';
            DELETE FROM report.rollup_day WHERE business_day > '{horizon:yyyy-MM-dd}';
            UPDATE game.card_round SET ended_at = now() - interval '33 days' WHERE id = {world.Voided};
            """));

        var candidates = await db.ScalarAsync<long[]>(
            "SELECT coalesce(array_agg(c.table_id), '{}') FROM ledger.compactable_card_tables(now() - interval '31 days') AS c");

        Assert.DoesNotContain(world.Closed, candidates);
    }

    /// <summary>
    /// The table of a table-stack game's newest round stays, as P7b keeps every game's newest round: the notice of a game closed by its
    /// switch for long looks for a round of it. The newest round taken away, the closed table holds it and stays; a newer one dealt at
    /// the open table, the closed table goes.
    /// </summary>
    [Fact]
    public async Task The_table_of_its_games_newest_round_stays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.RollUpAsync();
        Assert.Contains(world.Closed, await world.CandidatesAsync());

        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture,
            $"DELETE FROM game.card_round_seat WHERE round_id = {world.BusyRound}; DELETE FROM game.card_round WHERE id = {world.BusyRound};"));

        Assert.DoesNotContain(world.Closed, await world.CandidatesAsync());

        await world.NewestRoundAtBusyAsync();

        Assert.Contains(world.Closed, await world.CandidatesAsync());
    }

    /// <summary>
    /// A cash-out run long after its sitting ended — Eve's stack stranded, set right by the sweep of stacks nobody uses NOW, under her old
    /// sitting's key, before she sat down again — keeps its table WHOLE (sitting, buy-in, both transactions) for 30 days of detail, like
    /// every other transaction: the run compacts the rest, and the whole reconciliation is clean. Thirty-one days on, it goes.
    /// </summary>
    [Fact]
    public async Task A_late_cash_out_keeps_its_table_whole_for_thirty_days()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false, age: false);
        var eve = await world.Stack.PlayerAsync();
        var (stranded, rows) = await world.Stack.TableOfAsync(eve);
        var sitting = rows[0];
        await world.Stack.BuyAsync(stranded, sitting, 0, eve, 0, 20_000);
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"UPDATE game.card_seat SET left_at = clock_timestamp() WHERE id = {sitting}"));
        Assert.True(ClosedCardTables.Done(await world.Store.CloseTableAsync(stranded, Ct)));
        await TableStackDays.AgeAsync(db, ClosedCardTables.Age);

        Assert.Equal(new StackSweep(1, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);
        var (_, again) = await world.Stack.TableOfAsync(eve);
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"UPDATE game.card_seat SET seated_at = seated_at - interval '16 minutes' WHERE id = {again[0]}"));
        Assert.Empty(await world.BooksViolationsAsync());

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.Equal(1L, summary.Tables!.Tables);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
        Assert.Equal("1 1 1 0 0", await world.RowsOfAsync(stranded));
        Assert.Equal(2L, await world.TransactionsNamingAsync([sitting], []));
        Assert.Empty(await world.BooksViolationsAsync());

        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture,
            $"UPDATE ledger.transaction SET created_at = created_at - interval '31 days' WHERE reference_kind = 10 AND reference_id = {sitting}"));

        var later = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, later.Verdict);
        Assert.Equal(1L, later.Tables!.Tables);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(stranded));
        Assert.Equal(0L, await world.TransactionsNamingAsync([sitting], []));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>
    /// The brake (the lead): without the indexes every deleted table is checked through (V507, V508) — missing, or INVALID as a
    /// CONCURRENTLY build that gave way leaves it — no batch of card tables is asked: the run says so by name ("done, card tables
    /// FAILED", not ready), every kind of round is done, the table stays. Both there and valid, it goes.
    /// </summary>
    [Fact]
    public async Task Without_their_indexes_no_card_table_is_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.AsOwnerAsync("DROP INDEX game.ix_card_seat_table");

        var missing = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.DonePartly, missing.Verdict);
        var notReady = Assert.IsType<CardTablesFailure>(missing.Tables!.Failed);
        Assert.Equal(CardTablesFailureKind.NotReady, notReady.Kind);
        Assert.Contains("ix_card_seat_table", notReady.Why, StringComparison.Ordinal);
        Assert.DoesNotContain("ix_card_round_table", notReady.Why, StringComparison.Ordinal);
        Assert.Empty(notReady.Tables);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));

        await world.AsOwnerAsync(
            "CREATE INDEX ix_card_seat_table ON game.card_seat (table_id); UPDATE pg_catalog.pg_index SET indisvalid = false WHERE indexrelid = 'game.ix_card_round_table'::regclass;");

        var invalid = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.DonePartly, invalid.Verdict);
        Assert.Equal(CardTablesFailureKind.NotReady, invalid.Tables!.Failed!.Kind);
        Assert.Contains("ix_card_round_table", invalid.Tables.Failed.Why, StringComparison.Ordinal);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));

        await world.AsOwnerAsync("UPDATE pg_catalog.pg_index SET indisvalid = true WHERE indexrelid = 'game.ix_card_round_table'::regclass;");

        var ready = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, ready.Verdict);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
    }

    /// <summary>
    /// Rules 1 to 3, one by one, as the candidates read them: the table open, or closed after the limit; a round playing, or ended after
    /// the limit (voided under the closed table); a sitting open, or ended after the limit. Each keeps the table; put back, it goes.
    /// </summary>
    [Fact]
    public async Task A_table_with_anything_open_or_younger_than_the_limit_is_not_a_candidate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.RollUpAsync();
        Assert.Contains(world.Closed, await world.CandidatesAsync());

        var t = world.Closed.ToString(CultureInfo.InvariantCulture);
        var voided = world.Voided.ToString(CultureInfo.InvariantCulture);
        var ann = world.AnnAtClosed.ToString(CultureInfo.InvariantCulture);
        var annLater = world.AnnLater.ToString(CultureInfo.InvariantCulture);
        var closedAt = await db.ScalarAsync<string>($"SELECT closed_at::text FROM game.card_table WHERE id = {t}");
        var endedAt = await db.ScalarAsync<string>($"SELECT ended_at::text FROM game.card_round WHERE id = {voided}");
        var reason = await db.ScalarAsync<short>($"SELECT void_reason FROM game.card_round WHERE id = {voided}");
        var leftAt = await db.ScalarAsync<string>($"SELECT left_at::text FROM game.card_seat WHERE id = {ann}");
        (string Change, string Back)[] cases =
        [
            ($"UPDATE game.card_table SET status = 1, closed_at = NULL WHERE id = {t}",
             $"UPDATE game.card_table SET status = 2, closed_at = '{closedAt}' WHERE id = {t}"),
            ($"UPDATE game.card_table SET closed_at = now() - interval '29 days' WHERE id = {t}",
             $"UPDATE game.card_table SET closed_at = '{closedAt}' WHERE id = {t}"),
            ($"UPDATE game.card_round SET status = 1, ended_at = NULL, void_reason = NULL WHERE id = {voided}",
             $"UPDATE game.card_round SET status = 3, ended_at = '{endedAt}', void_reason = {reason} WHERE id = {voided}"),
            ($"UPDATE game.card_round SET ended_at = now() - interval '29 days' WHERE id = {voided}",
             $"UPDATE game.card_round SET ended_at = '{endedAt}' WHERE id = {voided}"),
            ($"UPDATE game.card_seat SET left_at = now() - interval '35 days' WHERE id = {annLater}; UPDATE game.card_seat SET left_at = NULL WHERE id = {ann}",
             $"UPDATE game.card_seat SET left_at = '{leftAt}' WHERE id = {ann}; UPDATE game.card_seat SET left_at = NULL WHERE id = {annLater}"),
            ($"UPDATE game.card_seat SET left_at = now() - interval '29 days' WHERE id = {ann}",
             $"UPDATE game.card_seat SET left_at = '{leftAt}' WHERE id = {ann}"),
        ];
        foreach (var (change, back) in cases)
        {
            await world.AsOwnerAsync(change);
            Assert.False((await world.CandidatesAsync()).Contains(world.Closed), change);
            await world.AsOwnerAsync(back);
            Assert.True((await world.CandidatesAsync()).Contains(world.Closed), back);
        }
    }

    /// <summary>
    /// The hard floor: a run whose limit is younger than 30 days — whatever started it — compacts no table closed since. Its cut-off
    /// one day back (a run the database never opens: ledger.start_compaction refuses it), the table closed two days ago, every other
    /// rule met: refused, naming it.
    /// </summary>
    [Fact]
    public async Task No_table_younger_than_thirty_days_goes_whatever_the_run_says()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false, age: false);
        await TableStackDays.AgeAsync(db, TimeSpan.FromDays(2));
        await world.RollUpAsync();
        var run = await db.ScalarAsync<long>(
            "INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('forged', now() - interval '1 day') RETURNING id");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.CompactTablesAsync(run, world.Closed));

        Assert.Equal("LDG08", refused.SqlState);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"table(s) {world.Closed}:"), refused.MessageText, StringComparison.Ordinal);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Empty(await db.ScalarAsync<long[]>(
            "SELECT coalesce(array_agg(c.table_id), '{}') FROM ledger.compactable_card_tables(now() - interval '1 day') AS c"));
    }

    /// <summary>
    /// The quarter of an hour of rule 4, at its edge: Ann's sitting after the closed table began 14 minutes ago — the table stays; 16
    /// minutes ago — it goes. Each time a whole run, clean.
    /// </summary>
    [Fact]
    public async Task A_table_goes_only_a_quarter_of_an_hour_after_its_players_sat_down_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        var annLater = world.AnnLater.ToString(CultureInfo.InvariantCulture);
        await world.AsOwnerAsync($"UPDATE game.card_seat SET seated_at = now() - interval '14 minutes' WHERE id = {annLater}");

        var early = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, early.Verdict);
        Assert.Equal(0L, early.Tables?.Tables ?? 0);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));

        await world.AsOwnerAsync($"UPDATE game.card_seat SET seated_at = now() - interval '16 minutes' WHERE id = {annLater}");

        var later = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, later.Verdict);
        Assert.Equal(1L, later.Tables!.Tables);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>
    /// The race rule 4's quarter of an hour closes. Eve's sitting is her last; it ended without its cash-out, her chips on her stack.
    /// The cash-out of stacks nobody uses begins — its own check (EndedSittingSql) reads her sitting as her last — and is held open
    /// before it commits. Meanwhile she sits down again: her sitting there is her last no more, yet the table is not a candidate and,
    /// asked for, refused — the sitting after it began less than a quarter of an hour ago. The cash-out commits; a quarter of an hour
    /// on, the table goes, and the books reconcile.
    /// </summary>
    [Fact]
    public async Task A_cash_out_in_flight_keeps_its_table_until_a_quarter_of_an_hour_after_the_next_sitting()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false, age: false);
        var eve = await world.Stack.PlayerAsync();
        var (stranded, rows) = await world.Stack.TableOfAsync(eve);
        var sitting = rows[0];
        await world.Stack.BuyAsync(stranded, sitting, 0, eve, 0, 20_000);
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"UPDATE game.card_seat SET left_at = clock_timestamp() WHERE id = {sitting}"));
        Assert.True(ClosedCardTables.Done(await world.Store.CloseTableAsync(stranded, Ct)));
        await TableStackDays.AgeAsync(db, ClosedCardTables.Age);
        await world.RollUpAsync();

        var stack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, eve.Id, Ct);
        var checkedIt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cashOut = db.Ledger.PostWithinLockedAsync(
            CardTableStore.CashOutKey(sitting),
            TransactionKind.TableCashOut,
            new LedgerReference(LedgerReferenceKind.CardSeat, sitting),
            string.Create(CultureInfo.InvariantCulture, $"card cashout {sitting}|player {eve.Id}"),
            [eve.Main, stack],
            async (context, balances, token) =>
            {
                await using (var check = context.CreateCommand(CardTableStore.EndedSittingSql))
                {
                    check.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sitting });
                    check.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = eve.Id });
                    await using var reader = await check.ExecuteReaderAsync(token);
                    Assert.True(await reader.ReadAsync(token));
                    Assert.Equal((true, false, false), (reader.GetBoolean(0), reader.GetBoolean(1), reader.GetBoolean(2)));
                }

                checkedIt.SetResult();
                await commit.Task.WaitAsync(token);
                return [new Posting(stack, -balances[stack]), new Posting(eve.Main, balances[stack])];
            },
            Ct);
        await checkedIt.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        var (_, again) = await world.Stack.TableOfAsync(eve);

        Assert.DoesNotContain(stranded, await world.CandidatesAsync());
        var run = await world.StartRunAsync();
        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.CompactTablesAsync(run, stranded));
        Assert.Equal("LDG08", refused.SqlState);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"table(s) {stranded}:"), refused.MessageText, StringComparison.Ordinal);
        Assert.Equal("1 1 1 0 0", await world.RowsOfAsync(stranded));

        commit.SetResult();
        Assert.Equal(PostingStatus.Applied, (await cashOut).Status);
        Assert.Equal(0L, await world.Stack.Cards.StackAsync(eve));

        // A quarter of an hour on, the cash-out is the sitting's transaction younger than the limit: the table stays whole for its 30
        // days of detail (A_late_cash_out_keeps_its_table_whole_for_thirty_days), and goes once they are over.
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"UPDATE game.card_seat SET seated_at = seated_at - interval '16 minutes' WHERE id = {again[0]}"));
        Assert.DoesNotContain(stranded, await world.CandidatesAsync());
        Assert.Empty(await world.BooksViolationsAsync());
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture,
            $"UPDATE ledger.transaction SET created_at = created_at - interval '31 days' WHERE reference_kind = 10 AND reference_id = {sitting}"));
        Assert.Contains(stranded, await world.CandidatesAsync());
        await world.CompactTablesAsync(run, stranded);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(stranded));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>
    /// A batch of card tables the database refuses stops the card tables alone. The run is held at its hold-model round (kind 3) —
    /// after the reconciliation before it was clean — while the runtime role loses EXECUTE on ledger.compact_card_tables: the batch
    /// of both closed tables fails, neither goes, the hold-model round is compacted all the same, the run finishes, the books
    /// reconcile — "done, card tables FAILED", exit 2, the tables named in the JSON line, on the error stream and in the log.
    /// </summary>
    [Fact]
    public async Task A_batch_of_tables_the_database_refuses_stops_the_tables_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db);
        var log = new RecordingLogger<LedgerCompactor>();
        var (output, errors) = (new StringWriter(), new StringWriter());

        int code;
        await using (var holder = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var hold = await holder.BeginTransactionAsync(Ct);
            await using (var lockIt = new NpgsqlCommand(string.Create(CultureInfo.InvariantCulture, $"SELECT 1 FROM game.card_round WHERE id = {world.HoldRound} FOR UPDATE"), holder, hold))
            {
                await lockIt.ExecuteScalarAsync(Ct);
            }

            var running = CompactionCommand.RunAsync(world.Compactor(log), ["--by", "the tests"], output, errors, Ct);
            await LockWaits.UntilOneAsync(db, Ct);
            await world.AsOwnerAsync("REVOKE EXECUTE ON FUNCTION ledger.compact_card_tables(bigint, bigint[]) FROM platform_app");
            await hold.CommitAsync(Ct);
            code = await running;
        }

        await world.AsOwnerAsync("GRANT EXECUTE ON FUNCTION ledger.compact_card_tables(bigint, bigint[]) TO platform_app");

        Assert.Equal(CompactionCommand.CardTablesFailed, code);
        var line = JsonNode.Parse(output.ToString())!;
        Assert.Equal("done, card tables FAILED", (string?)line["outcome"]);
        Assert.Equal(1, (int)line["compacted"]!.AsArray().Single(k => (short)k!["reference_kind"]! == LedgerReferenceKind.TableRound)!["rounds"]!);
        var failed = line["card_tables"]!["failed"]!;
        Assert.Equal(new[] { world.Closed, world.HoldClosed }.Order(), failed["tables"]!.AsArray().Select(t => (long)t!).Order());
        Assert.Contains("42501", (string?)failed["why"], StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{world.Closed}"), errors.ToString(), StringComparison.Ordinal);
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error
                                          && r.Message.Contains(string.Create(CultureInfo.InvariantCulture, $"{world.Closed}"), StringComparison.Ordinal)
                                          && r.Message.Contains(string.Create(CultureInfo.InvariantCulture, $"{world.HoldClosed}"), StringComparison.Ordinal));
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Equal("1 2 0 0 0", await world.RowsOfAsync(world.HoldClosed));
        Assert.Equal(0L, await world.CountAsync(string.Create(CultureInfo.InvariantCulture, $"game.card_round WHERE id = {world.HoldRound}")));
        Assert.Equal(1L, await world.CountAsync("ledger.compaction_run WHERE finished_at IS NOT NULL"));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>
    /// The card tables' candidates failing to answer — EXECUTE on ledger.compactable_card_tables taken away — hold back no round (the
    /// lead): a dry run plans the hold model's round and says the tables failed; a run compacts that round, says the tables failed
    /// ("refused", none named, the database's words), finishes and reconciles clean; with no round left, a run still starts and says it
    /// again. EXECUTE given back, both tables go.
    /// </summary>
    [Fact]
    public async Task The_card_tables_candidates_failing_hold_back_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db);
        await world.AsOwnerAsync("REVOKE EXECUTE ON FUNCTION ledger.compactable_card_tables(timestamptz) FROM PUBLIC");

        var planned = await world.Compactor().RunAsync("the tests", dryRun: true, Ct);

        Assert.Equal(CompactionVerdict.Planned, planned.Verdict);
        Assert.Equal(1L, planned.Compacted.Single(k => k.ReferenceKind == LedgerReferenceKind.TableRound).Rounds);
        Assert.Equal(CardTablesFailureKind.Refused, planned.Tables!.Failed!.Kind);
        Assert.Contains("42501", planned.Tables.Failed.Why, StringComparison.Ordinal);

        var first = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.DonePartly, first.Verdict);
        Assert.Equal(1L, first.Compacted.Single(k => k.ReferenceKind == LedgerReferenceKind.TableRound).Rounds);
        var failed = Assert.IsType<CardTablesFailure>(first.Tables!.Failed);
        Assert.Equal(CardTablesFailureKind.Refused, failed.Kind);
        Assert.Empty(failed.Tables);
        Assert.Contains("42501", failed.Why, StringComparison.Ordinal);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Equal("1 2 0 0 0", await world.RowsOfAsync(world.HoldClosed));
        Assert.Empty(await world.BooksViolationsAsync());

        var again = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.DonePartly, again.Verdict);
        Assert.NotNull(again.RunId);
        Assert.All(again.Compacted, k => Assert.Equal(0L, k.Rounds));
        Assert.Equal(CardTablesFailureKind.Refused, again.Tables!.Failed!.Kind);

        var (output, errors) = (new StringWriter(), new StringWriter());
        Assert.Equal(CompactionCommand.CardTablesFailed, await CompactionCommand.RunAsync(world.Compactor(), ["--by", "the tests"], output, errors, Ct));
        var said = JsonNode.Parse(output.ToString())!["card_tables"]!["failed"]!;
        Assert.Equal("refused", (string?)said["kind"]);
        Assert.Empty(said["tables"]!.AsArray());
        Assert.Contains("the closed card tables could not be read, and none was compacted: 42501", errors.ToString(), StringComparison.Ordinal);

        await world.AsOwnerAsync("GRANT EXECUTE ON FUNCTION ledger.compactable_card_tables(timestamptz) TO PUBLIC");

        var last = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, last.Verdict);
        Assert.Equal(2L, last.Tables!.Tables);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.HoldClosed));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>
    /// What a batch's COMMIT answers says what became of it (the lead): a deferred trigger on the batch's record fails its COMMIT. An
    /// ERROR there is a refusal — rolled back, the table stays. A session ended under its COMMIT (FATAL 57P01: the test terminates it
    /// while the COMMIT sleeps) is no clean answer — "unknown", the batch's tables named: it may have committed (here the database
    /// rolled it back, and the table stays). The trigger gone, the table goes.
    /// </summary>
    [Fact]
    public async Task What_a_batchs_commit_answers_says_what_became_of_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.AsOwnerAsync(
            """
            CREATE FUNCTION public.test_at_commit() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'the test fails this COMMIT'; END $$;
            CREATE CONSTRAINT TRIGGER test_at_commit AFTER INSERT ON ledger.compaction_batch DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW WHEN (NEW.reference_kind = 10) EXECUTE FUNCTION public.test_at_commit();
            """);

        var refused = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.DonePartly, refused.Verdict);
        Assert.Equal(CardTablesFailureKind.Refused, refused.Tables!.Failed!.Kind);
        Assert.Equal(new[] { world.Closed }, refused.Tables.Failed.Tables);
        Assert.Contains("P0001 the test fails this COMMIT", refused.Tables.Failed.Why, StringComparison.Ordinal);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));

        await world.AsOwnerAsync(
            "CREATE OR REPLACE FUNCTION public.test_at_commit() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN PERFORM pg_sleep(60); RETURN NULL; END $$;");
        var running = world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        await EndTheSessionSleepingInItsCommitAsync(db, running);
        var unknown = await running;

        Assert.Equal(CompactionVerdict.DonePartly, unknown.Verdict);
        Assert.Equal(CardTablesFailureKind.Unknown, unknown.Tables!.Failed!.Kind);
        Assert.Equal(new[] { world.Closed }, unknown.Tables.Failed.Tables);
        Assert.Contains("57P01", unknown.Tables.Failed.Why, StringComparison.Ordinal);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Empty(await world.BooksViolationsAsync());

        await world.AsOwnerAsync("DROP TRIGGER test_at_commit ON ledger.compaction_batch; DROP FUNCTION public.test_at_commit();");

        var done = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, done.Verdict);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>Waits for the session sleeping in its COMMIT (the test's deferred trigger), then ends it as an operator would.</summary>
    private static async Task EndTheSessionSleepingInItsCommitAsync(TestDatabase db, Task running)
    {
        await using var admin = await db.Admin.OpenConnectionAsync(Ct);
        for (var tries = 0; tries < 600; tries++)
        {
            Assert.False(running.IsCompleted, "the run ended before a COMMIT of its slept");
            await using var find = new NpgsqlCommand(
                """
                SELECT a.pid FROM pg_catalog.pg_stat_activity AS a
                 WHERE a.datname = current_database() AND a.state = 'active' AND a.wait_event = 'PgSleep' AND a.query = 'COMMIT'
                """,
                admin);
            if (await find.ExecuteScalarAsync(Ct) is int pid)
            {
                await using var end = new NpgsqlCommand(string.Create(CultureInfo.InvariantCulture, $"SELECT pg_catalog.pg_terminate_backend({pid})"), admin);
                Assert.True((bool)(await end.ExecuteScalarAsync(Ct))!);
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail("no COMMIT slept within 30 s");
    }

    /// <summary>
    /// A table whose sitting did not pay back what it bought and won, as the batch reads it — a buy-in of Bob's sitting there arrived
    /// after the reconciliation before the run (the run held at its hold-model round meanwhile) — refuses its batch with R3's words,
    /// naming the table and the sitting; neither table goes, the hold-model round does, the run finishes, and the reconciliation after
    /// it names the sitting.
    /// </summary>
    [Fact]
    public async Task A_table_whose_sitting_did_not_pay_back_refuses_its_batch_and_the_rest_of_the_run_is_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db);

        CompactionSummary summary;
        await using (var holder = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var hold = await holder.BeginTransactionAsync(Ct);
            await using (var lockIt = new NpgsqlCommand(string.Create(CultureInfo.InvariantCulture, $"SELECT 1 FROM game.card_round WHERE id = {world.HoldRound} FOR UPDATE"), holder, hold))
            {
                await lockIt.ExecuteScalarAsync(Ct);
            }

            var running = world.Compactor().RunAsync("the tests", dryRun: false, Ct);
            await LockWaits.UntilOneAsync(db, Ct);
            await BuyAgainAsync(world, world.BobAtClosed, world.Bob, 1_000);
            await hold.CommitAsync(Ct);
            summary = await running;
        }

        Assert.Equal(CompactionVerdict.DoneNotClean, summary.Verdict);
        Assert.Equal(1L, summary.Compacted.Single(k => k.ReferenceKind == LedgerReferenceKind.TableRound).Rounds);
        var failed = Assert.IsType<CardTablesFailure>(summary.Tables!.Failed);
        Assert.Equal(new[] { world.Closed, world.HoldClosed }.Order(), failed.Tables.Order());
        Assert.Contains(string.Create(CultureInfo.InvariantCulture,
            $"table {world.Closed}: sitting {world.BobAtClosed} of player {world.Bob.Id} bought 31000 and won -10000 in its rounds, and its cash-out paid back 20000"),
            failed.Why, StringComparison.Ordinal);
        Assert.NotNull(summary.CompactedUntil);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Equal("1 2 0 0 0", await world.RowsOfAsync(world.HoldClosed));
        Assert.Contains($"{ReconciliationCheck.CardSittingPaysBackItsChips} {world.BobAtClosed}", await world.BooksViolationsAsync());
    }

    /// <summary>
    /// What a batch refuses on its own, called directly — its checks of the money, each the one that speaks: a transaction of another
    /// kind naming a sitting (a transfer); a buy-in of Ann's sitting paid from Bob's main account (M1); a settlement whose entries are
    /// not its seats' nets (R2), a settled round that moved chips without its settlement (R2); a round dealt before its players sat
    /// down (outside every sitting); a sitting that did not pay back (R3). Each names the table; nothing goes.
    /// </summary>
    [Theory]
    [InlineData("kind")]
    [InlineData("m1")]
    [InlineData("r2")]
    [InlineData("settlements")]
    [InlineData("outside")]
    [InlineData("r3")]
    public async Task A_batch_whose_money_is_not_what_its_rows_say_is_refused_whole(string fault)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.RollUpAsync();
        var t = world.Closed;
        var expected = fault switch
        {
            "kind" => await TransferNamingAsync(world),
            "m1" => await PaidByAnotherAsync(world),
            "r2" => await SettledOtherwiseAsync(world),
            "settlements" => await UnsettledAsync(world),
            "outside" => await DealtOutsideAsync(world),
            _ => await BuyAgainAsync(world, world.BobAtClosed, world.Bob, 1_000),
        };
        var run = await world.StartRunAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.CompactTablesAsync(run, t));

        Assert.Equal("LDG08", refused.SqlState);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"table {t}: "), refused.MessageText, StringComparison.Ordinal);
        Assert.Contains(expected, refused.MessageText, StringComparison.Ordinal);
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(t));
        Assert.Equal(0L, await world.CountAsync("ledger.compaction_batch"));
    }

    /// <summary>
    /// After its table went, nothing of a sitting or a round can be written again — each answered without a coin or a row: a buy-in of
    /// the sitting is invalid (its answer's foreign key to the sitting fails, in the money transaction, which rolls back); its end finds
    /// no open sitting; the settlement of its round finds no round; the deal of its round's id finds the id answered "applied" and no
    /// seat to replay, and throws (a deal is sent again within seconds; a table goes 30 days after it closed). The sweep of stacks
    /// nobody uses finds nothing.
    /// </summary>
    [Fact]
    public async Task Nothing_of_a_compacted_table_is_written_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.Closed));
        var counts = await CountsAsync(world);

        var buyIn = Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Invalid>(
            await world.Store.BuyInAsync(world.Stack.BuyInOf(world.Closed, world.AnnAtClosed, 0, world.Ann, 2, 10_000), Ct));
        Assert.StartsWith("23503 card_buy_in_seat_row_id_fkey", buyIn.Detail, StringComparison.Ordinal);
        Assert.Equal(new StoreAnswer<bool>.Done(false), await world.Store.EndSeatAsync(world.AnnAtClosed, Ct));
        Assert.Equal(SettleRefusal.NoSuchRound, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(
            await world.Store.SettleAsync(world.Stack.Cards.SettlementOf(world.Settled, 10_000, 10_000, -10_000), Ct)).Why);
        var dealt = await Assert.ThrowsAsync<InvalidOperationException>(
            () => world.Store.HoldAsync(world.Stack.DealOf(world.Voided, world.Closed, world.Ann, world.Bob), Ct));
        Assert.Contains("is answered applied with this deal's intent and has no seat", dealt.Message, StringComparison.Ordinal);
        Assert.Equal(new StackSweep(0, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);

        Assert.Equal(counts, await CountsAsync(world));
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>A dry run counts the tables a run would compact, their rounds and their ledger transactions, and changes nothing.</summary>
    [Fact]
    public async Task A_dry_run_counts_the_tables_and_changes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.RollUpAsync();
        var balances = await world.BalancesAsync();

        var summary = await world.Compactor().RunAsync("the tests", dryRun: true, Ct);

        Assert.Equal(CompactionVerdict.Planned, summary.Verdict);
        Assert.Equal((0, 1L, 2L, 6L), (summary.Tables!.Batches, summary.Tables.Tables, summary.Tables.Rounds, summary.Tables.Transactions));
        Assert.Equal("1 2 3 2 4", await world.RowsOfAsync(world.Closed));
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(0L, await world.CountAsync("ledger.compaction_run"));
    }

    /// <summary>
    /// The quarter of an hour of rule 4 is ONE bound: ledger.runtime_transaction_bound() is report.roll_up_day's grace (its literal) and
    /// LedgerCompactor.RollUpGrace, and the runtime roles' timeouts are what it rests on — 30 s a statement, 30 s idle in a
    /// transaction.
    /// </summary>
    [Fact]
    public async Task The_quarter_of_an_hour_rests_on_the_runtime_roles_timeouts_and_is_the_roll_ups_grace()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(LedgerCompactor.RollUpGrace, await db.ScalarAsync<TimeSpan>("SELECT ledger.runtime_transaction_bound()"));
        Assert.Contains("clock_timestamp() - interval '15 minutes'",
            await db.ScalarAsync<string>("SELECT prosrc FROM pg_proc WHERE oid = 'report.roll_up_day'::regproc"), StringComparison.Ordinal);
        foreach (var role in new[] { "platform_app", "backoffice_app" })
        {
            var settings = await db.ScalarAsync<string[]>(string.Create(CultureInfo.InvariantCulture,
                $"SELECT setconfig FROM pg_db_role_setting WHERE setrole = '{role}'::regrole AND setdatabase = 0"));
            Assert.Contains("statement_timeout=30s", settings);
            Assert.Contains("idle_in_transaction_session_timeout=30s", settings);
        }
    }

    /// <summary>
    /// ledger.compact_card_tables is ledger_compactor's, SECURITY DEFINER with its search path pinned, executed by the runtime role
    /// alone; the candidates are read with the caller's own rights. A batch row of kind 10 must name its tables, one of rounds must not.
    /// </summary>
    [Fact]
    public async Task The_functions_and_the_record_are_what_they_must_be()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "ledger_compactor t search_path=pg_catalog, pg_temp;plan_cache_mode=force_custom_plan t f",
            await db.ScalarAsync<string>(
                """
                SELECT concat_ws(' ', p.proowner::regrole, p.prosecdef, array_to_string(p.proconfig, ';'),
                                 has_function_privilege('platform_app', p.oid, 'EXECUTE'),
                                 has_function_privilege('public', p.oid, 'EXECUTE'))
                  FROM pg_proc AS p WHERE p.oid = 'ledger.compact_card_tables(bigint, bigint[])'::regprocedure
                """));
        Assert.Equal("f s", await db.ScalarAsync<string>(
            "SELECT concat_ws(' ', prosecdef, provolatile) FROM pg_proc WHERE oid = 'ledger.compactable_card_tables(timestamptz)'::regprocedure"));

        var run = await db.ScalarAsync<long>("INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('the tests', now() - interval '31 days') RETURNING id");
        string[] wrong =
        [
            // a batch of tables that names none
            $"INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, transactions, entries, escrow_entries, escrows, rows_deleted) VALUES ({run}, 10, 0, 0, 0, 0, 0, '{{}}')",
            // a batch of tables whose rounds are counted but not named
            $"INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, transactions, entries, escrow_entries, escrows, rows_deleted, tables, first_table_id, last_table_id, closed_from, closed_until) VALUES ({run}, 10, 1, 0, 0, 0, 0, '{{}}', 1, 1, 1, now(), now())",
            // a batch of rounds that names tables
            $"INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until, transactions, entries, escrow_entries, escrows, rows_deleted, tables) VALUES ({run}, 3, 1, 1, 1, now(), now(), 0, 0, 0, 0, '{{}}', 1)",
            // a batch of rounds without its rounds
            $"INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, transactions, entries, escrow_entries, escrows, rows_deleted) VALUES ({run}, 3, 1, 0, 0, 0, 0, '{{}}')",
        ];
        foreach (var sql in wrong)
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<long>(sql + " RETURNING id"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        Assert.True(await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
            $"INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, transactions, entries, escrow_entries, escrows, rows_deleted, tables, first_table_id, last_table_id, closed_from, closed_until) VALUES ({run}, 10, 0, 0, 0, 0, 0, '{{}}', 1, 1, 1, now(), now()) RETURNING id")) > 0);
    }

    private static async Task<string> BuyAgainAsync(ClosedCardTables world, long sitting, TestPlayer player, long amount)
    {
        var stack = await world.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, player.Id, Ct);
        await PostOldAsync(world, LedgerCommand.Create(IdempotencyKey.From($"test:buy-again:{Guid.NewGuid():N}"), TransactionKind.TableBuyIn,
            [new Posting(player.Main, -amount), new Posting(stack, amount)], new LedgerReference(LedgerReferenceKind.CardSeat, sitting)));
        return string.Create(CultureInfo.InvariantCulture, $"sitting {sitting} of player {player.Id} bought");
    }

    /// <summary>
    /// A transaction posted as the ledger posts it, then moved back to when its table was played: a transaction of a sitting younger
    /// than the limit keeps its table back from the candidates — before any check of the money could speak.
    /// </summary>
    private static async Task PostOldAsync(ClosedCardTables world, LedgerCommand command)
    {
        var posted = await world.Db.Ledger.PostAsync(command, Ct);
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"""
            UPDATE ledger.transaction SET created_at = created_at - interval '40 days' WHERE id = {posted.TransactionId};
            UPDATE ledger.entry SET created_at = created_at - interval '40 days' WHERE transaction_id = {posted.TransactionId};
            """));
    }

    private static async Task<string> TransferNamingAsync(ClosedCardTables world)
    {
        var capital = await world.Db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var promo = await world.Db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct);
        await PostOldAsync(world, LedgerCommand.Create(IdempotencyKey.From("test:a-transfer-naming-a-sitting"), TransactionKind.Transfer,
            [new Posting(capital, -10), new Posting(promo, 10)], new LedgerReference(LedgerReferenceKind.CardSeat, world.AnnAtClosed)));
        return string.Create(CultureInfo.InvariantCulture, $"names its sitting {world.AnnAtClosed}");
    }

    private static async Task<string> PaidByAnotherAsync(ClosedCardTables world)
    {
        var annStack = await world.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, world.Ann.Id, Ct);
        await PostOldAsync(world, LedgerCommand.Create(IdempotencyKey.From("test:a-buy-in-paid-by-another"), TransactionKind.TableBuyIn,
            [new Posting(world.Bob.Main, -100), new Posting(annStack, 100)], new LedgerReference(LedgerReferenceKind.CardSeat, world.AnnAtClosed)));
        return "is not two entries moving that player's own main account and table stack";
    }

    private static async Task<string> SettledOtherwiseAsync(ClosedCardTables world)
    {
        var settlement = await world.Db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
            $"SELECT id FROM ledger.transaction WHERE reference_kind = 9 AND reference_id = {world.Settled}"));
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture, $"""
            UPDATE ledger.entry AS e SET amount = e.amount - 100
              FROM ledger.account AS a
             WHERE a.id = e.account_id AND e.transaction_id = {settlement} AND a.kind = 3 AND a.owner_id = {world.Ann.Id};
            UPDATE ledger.entry AS e SET amount = e.amount + 100
              FROM ledger.account AS a
             WHERE a.id = e.account_id AND e.transaction_id = {settlement} AND a.kind = 3 AND a.owner_id = {world.Bob.Id};
            """));
        return string.Create(CultureInfo.InvariantCulture, $"the settlement {settlement} of round {world.Settled} does not post");
    }

    private static async Task<string> UnsettledAsync(ClosedCardTables world)
    {
        var settlement = await world.Db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
            $"SELECT id FROM ledger.transaction WHERE reference_kind = 9 AND reference_id = {world.Settled}"));
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture,
            $"DELETE FROM ledger.entry WHERE transaction_id = {settlement}; DELETE FROM ledger.transaction WHERE id = {settlement};"));
        return string.Create(CultureInfo.InvariantCulture, $"round {world.Settled} (status 2) has 0 settlements");
    }

    private static async Task<string> DealtOutsideAsync(ClosedCardTables world)
    {
        await world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture,
            $"UPDATE game.card_round SET held_at = (SELECT min(seated_at) FROM game.card_seat WHERE table_id = {world.Closed}) - interval '1 second' WHERE id = {world.Settled}"));
        return string.Create(CultureInfo.InvariantCulture, $"round {world.Settled} dealt player");
    }

    private static Task<string> CountsAsync(ClosedCardTables world) =>
        world.Db.ScalarAsync<string>(
            """
            SELECT concat_ws(' ', (SELECT count(*) FROM ledger.transaction), (SELECT count(*) FROM ledger.entry), (SELECT count(*) FROM game.card_round),
                             (SELECT count(*) FROM game.card_buy_in), (SELECT count(*) FROM game.card_seat), (SELECT count(*) FROM game.card_table))
            """);
}
