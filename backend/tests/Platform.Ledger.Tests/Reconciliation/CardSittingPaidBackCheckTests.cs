using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// CardSittingPaysBackItsChips (R3: an ended sitting of the table stack paid back what it bought and won), whose buy-ins and
/// cash-outs read their entries one transaction at a time now — a fence for the planner (docs/THIET-KE-VONG-DOI-DU-LIEU.md §13.2). On
/// real PostgreSQL, through the runtime role: it reports exactly the sittings, and says exactly what, the statement before did
/// (<see cref="CardSittingPaidBackBeforeTheFence"/>) — every break below, seen by both — and it reads the entries of the sittings' own
/// buy-ins and cash-outs, however many entries the rounds post to the stacks, where the statement before, planned as on production,
/// read every one of them.
/// </summary>
public sealed class CardSittingPaidBackCheckTests(PostgresFixture fixture)
{
    // ---- The plan test's data: production's shape, smaller (2026-11-26: 454 table stacks, 487,500 buy-ins and cash-outs, ~42,000
    // accounts, 6.2 million entries). Rows written as the owner, triggers off; players by id alone — what the statement reads. Ids
    // roughly in the order things happened — the rounds' settlements and other games' transactions between sittings — and entries
    // written in their transactions' order, as the ledger writes them. A sitting's buy-in and cash-out stand side by side (on
    // production rounds come between them): the check's buffers here are fewer than production's would be; no assertion leans on it.

    /// <summary>Players with a table stack and a main account.</summary>
    private const int Players = 200;

    /// <summary>Ended sittings at the tables of a table-stack game: a buy-in (ids s·100 + 1) and a cash-out (s·100 + 2) each, of 40,000.</summary>
    private const int Sittings = 4_000;

    private const int Tables = 100;

    /// <summary>
    /// Accounts with a few entries each (other games' escrows), moved by other games' settlements (kind 21, ids s·100 + 60…62): what
    /// makes the planner think one account has few entries — as production's statistics do.
    /// </summary>
    private const int OtherAccounts = 10_000;

    /// <summary>The rounds' settlements (ids n·200 + 50), each crediting every stack: 40,000 entries on the stacks, then ten times as many.</summary>
    private const int RoundTransactions = 200;

    /// <summary>A buy-in and a cash-out move a main account and a stack: what the check must read.</summary>
    private const int SittingEntries = 2 * 2 * Sittings;

    /// <summary>Every entry on the stacks at first: the buy-ins', the cash-outs', the rounds'.</summary>
    private const int OnTheStacks = Sittings + Sittings + (RoundTransactions * Players);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Table A: Ann and Bob buy in 50,000 and 30,000, a round moves 10,000 from Bob to Ann; table B: Cho and Dan, table C: Eve and Fay,
    /// 40,000 each; table D: Gil, 40,000. Every sitting but Gil's ends with its cash-out. Then the breaks R3 is for: Bob's cash-out paid
    /// back a coin short, Dan's a coin over, Eve's paid out Fay's chips — its entry on a stack is on Fay's — and Gil's sitting ended by a
    /// hand that skipped its cash-out; time passes for every sitting. The statement before reports exactly Bob, Dan, Eve and Gil, as the
    /// test knows it must; the check reports the same lines, word for word.
    /// </summary>
    [Fact]
    public async Task The_check_reports_every_sitting_that_did_not_pay_back_its_chips_and_says_what_the_statement_before_did()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (eve, fay, gil) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());

        var (a, aRows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(a, aRows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(a, aRows[1], 1, bob, 0, 30_000);
        var (moved, _) = await world.DealtAsync(a, ann, bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(moved, 10_000, 10_000, -10_000), Ct));
        var (b, bRows) = await world.TableOfAsync(cho, dan);
        await world.BuyAsync(b, bRows[0], 0, cho, 0, 40_000);
        await world.BuyAsync(b, bRows[1], 1, dan, 0, 40_000);
        var (c, cRows) = await world.TableOfAsync(eve, fay);
        await world.BuyAsync(c, cRows[0], 0, eve, 0, 40_000);
        await world.BuyAsync(c, cRows[1], 1, fay, 0, 40_000);
        var (d, dRows) = await world.TableOfAsync(gil);
        await world.BuyAsync(d, dRows[0], 0, gil, 0, 40_000);
        foreach (var row in new[] { aRows[0], aRows[1], bRows[0], bRows[1], cRows[0], cRows[1] })
        {
            Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(row, Ct)).Value);
        }

        // The cash-outs' entries rewritten — R3 reads entries; the balances are left as they were (a stack below zero breaks its CHECK).
        await ShiftCashOutAsync(db, bob, aRows[1], by: 1);
        await ShiftCashOutAsync(db, dan, bRows[1], by: -1);
        var eveCashOut = await CashOutOfAsync(db, cRows[0]);
        var eveStack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, eve.Id, Ct);
        var fayStack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, fay.Id, Ct);
        await AsOwnerAsync(
            db,
            $"UPDATE ledger.entry SET account_id = {fayStack.Value}, account_seq = 1000000 WHERE transaction_id = {eveCashOut} AND account_id = {eveStack.Value}");
        await AsOwnerAsync(db, $"UPDATE game.card_seat SET left_at = clock_timestamp() WHERE id = {dRows[0]}");
        await AgeAsync(db, LedgerReconciler.CardStackStrandedAfter + TimeSpan.FromSeconds(1));

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, Ct);
        var before = await LinesAsync(connection, transaction, CardSittingPaidBackBeforeTheFence.Sql);
        var now = await LinesAsync(connection, transaction, LedgerReconciler.CardSittingPaidBackSql);

        // What the statement before reported, as the test knows it must: the four breaks, and nothing else. How long a sitting waited
        // for a cash-out that never came is the snapshot's own time — the same for both statements, not known to the test.
        Assert.Equal(new[] { aRows[1], bRows[1], cRows[0], dRows[0] }, before.Select(line => line.Sitting));
        Assert.All(before, line => Assert.Equal(4, line.Count));
        Assert.Equal(Words($"sitting {aRows[1]} of player {bob.Id} bought 30000 and won -10000 in its rounds, and its cash-out paid back 19999: 1 is not accounted for"), before[0].Detail);
        Assert.Equal(Words($"sitting {bRows[1]} of player {dan.Id} bought 40000 and won 0 in its rounds, and its cash-out paid back 40001: -1 is not accounted for"), before[1].Detail);
        Assert.StartsWith(Words($"sitting {cRows[0]} of player {eve.Id} bought 40000 and won 0 in its rounds, and nothing was paid back "), before[2].Detail, StringComparison.Ordinal);
        Assert.StartsWith(Words($"sitting {dRows[0]} of player {gil.Id} bought 40000 and won 0 in its rounds, and nothing was paid back "), before[3].Detail, StringComparison.Ordinal);

        // Now: the same lines, word for word, and the same count on each.
        Assert.Equal(before, now);
    }

    /// <summary>
    /// Production's shape, smaller, under the settings a run plans with (<see cref="ExplainedPlan.ReconcilerSettings"/>): table stacks
    /// carrying the sittings' buy-ins and cash-outs and the rounds' settlements, thousands of other accounts with a few entries each. The
    /// statement before plans as on production — the stacks, every entry on them, a transaction probe each — and reads more with every
    /// entry the rounds post; the check reads the buy-ins' and cash-outs' own entries, the same buffers whatever the rounds post, each
    /// part of it run once. Without the fence (the entries joined plainly) the check is the statement before: this test turns red.
    /// </summary>
    [Fact]
    public async Task The_check_reads_the_sittings_own_entries_however_many_the_rounds_post_to_the_stacks()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await AsOwnerAsync(db, Production, rows: -1);
        await AnalyzeAsync(db);
        var before = await ExplainedPlan.OfAsync(db.App, CardSittingPaidBackBeforeTheFence.Sql, [Most()], Ct);
        var now = await ExplainedPlan.OfAsync(db.App, LedgerReconciler.CardSittingPaidBackSql, [Most()], Ct);

        await AsOwnerAsync(db, TenTimesTheRounds, rows: -1);
        await AnalyzeAsync(db);
        var beforeTenTimes = await ExplainedPlan.OfAsync(db.App, CardSittingPaidBackBeforeTheFence.Sql, [Most()], Ct);
        var nowTenTimes = await ExplainedPlan.OfAsync(db.App, LedgerReconciler.CardSittingPaidBackSql, [Most()], Ct);
        TestContext.Current.TestOutputHelper?.WriteLine(Words(
            $"before: {before.Buffers} buffers, {before.RowsRead("entry")} entries read ({before.Scans}); {beforeTenTimes.Buffers} buffers, {beforeTenTimes.RowsRead("entry")} entries read with the rounds ten times over. Now: {now.Buffers} buffers, {now.RowsRead("entry")} entries read ({now.Scans}); {nowTenTimes.Buffers} buffers, {nowTenTimes.RowsRead("entry")} entries read."));

        // 1. The data leads the statement before as production's did (2026-11-26): the stacks by uq_account_owner, their entries by
        // uq_entry_account_seq, a transaction_pkey probe for each — every entry on the stacks, the rounds' with them. Planned any other
        // way, this test would measure nothing.
        Assert.True(
            before.ScansBy("account", "uq_account_owner") > 0 && before.ScansBy("entry", "uq_entry_account_seq") > 0
            && before.ScansBy("transaction", "transaction_pkey") >= OnTheStacks,
            $"the data no longer reproduces production: the statement before scanned {before.Scans}, probing transaction_pkey {before.ScansBy("transaction", "transaction_pkey")} times for the {OnTheStacks} entries on the stacks");
        Assert.True(before.RowsRead("entry") >= OnTheStacks, $"the data no longer reproduces production: the statement before read {before.RowsRead("entry")} entries, fewer than the {OnTheStacks} on the stacks");

        // 2. Its work grows with the rounds' entries.
        Assert.True(
            beforeTenTimes.RowsRead("entry") >= 4 * before.RowsRead("entry"),
            $"the statement before read {before.RowsRead("entry")} entries, then {beforeTenTimes.RowsRead("entry")} with the rounds ten times over: the data no longer reproduces production");

        // 3 and 4 together: a fence that breaks shows in every one of them it breaks.
        List<string> broken = [];

        // 3. It costs four times the check's buffers and more, at either size.
        if (before.Buffers < 4 * now.Buffers)
        {
            broken.Add(Words($"3: the statement before touched {before.Buffers} buffers, the check {now.Buffers}"));
        }

        if (beforeTenTimes.Buffers < 4 * nowTenTimes.Buffers)
        {
            broken.Add(Words($"3: with the rounds ten times over, the statement before touched {beforeTenTimes.Buffers} buffers, the check {nowTenTimes.Buffers}"));
        }

        // 4. The check: the buy-ins' and cash-outs' entries alone, the same buffers whatever the rounds post, each part of it run once.
        if (now.RowsRead("entry") > SittingEntries || nowTenTimes.RowsRead("entry") > SittingEntries)
        {
            broken.Add(Words($"4: the check read {now.RowsRead("entry")} entries, then {nowTenTimes.RowsRead("entry")} with the rounds ten times over; the buy-ins and cash-outs have {SittingEntries}"));
        }

        if (4 * nowTenTimes.Buffers > 5 * now.Buffers)
        {
            broken.Add(Words($"4: the check touched {now.Buffers} buffers, then {nowTenTimes.Buffers} with the rounds ten times over (at most a quarter more)"));
        }

        if (now.MostLoops("Aggregate", "Materialize") != 1 || nowTenTimes.MostLoops("Aggregate", "Materialize") != 1)
        {
            broken.Add(Words($"4: an aggregate or a materialized part of the check ran {now.MostLoops("Aggregate", "Materialize")} times, then {nowTenTimes.MostLoops("Aggregate", "Materialize")}"));
        }

        Assert.Empty(broken);
    }

    /// <summary>
    /// 1×: a table-stack game, its tables, the ended sittings, the players' stacks and mains, the sittings' buy-ins and cash-outs (each
    /// pays back what it bought: no round, nothing won), the rounds' settlements on the stacks, other games' settlements of the other
    /// accounts. Ids set by hand: the database is new, and every row's place is known.
    /// </summary>
    private static readonly string Production = $"""
        INSERT INTO game.card_game (game_id, money_model) VALUES (905, {(short)CardMoneyModel.TableStack});
        INSERT INTO game.card_table (id, game_id, host_slot, host_epoch, stake, seats, status) OVERRIDING SYSTEM VALUE
        SELECT n, 905, 1, 1, 1000, 9, 1 FROM generate_series(1, {Tables}) AS n;
        INSERT INTO game.card_seat (id, table_id, seat, player_id, seated_at, left_at) OVERRIDING SYSTEM VALUE
        SELECT s, (s % {Tables}) + 1, s % 9, 900001 + (s % {Players}), o, o + interval '5 minutes'
          FROM generate_series(1, {Sittings}) AS s, LATERAL (SELECT now() - ({Sittings} + 1 - s) * interval '1 minute' - interval '1 hour' AS o) AS x;

        INSERT INTO ledger.account (id, kind, allow_negative, singleton, owner_id) OVERRIDING SYSTEM VALUE
        SELECT 5000000 + p, 3, false, false, 900000 + p FROM generate_series(1, {Players}) AS p
        UNION ALL SELECT 5100000 + p, 1, false, false, 900000 + p FROM generate_series(1, {Players}) AS p
        UNION ALL SELECT 7000000 + n, 20, false, false, 6000000 + n FROM generate_series(1, {OtherAccounts}) AS n
        UNION ALL SELECT 8000001, 20, false, false, 8000001;

        INSERT INTO ledger.transaction (id, idempotency_key, kind, intent_hash, reference_kind, reference_id) OVERRIDING SYSTEM VALUE
        SELECT id, key, kind, decode(repeat('00', 32), 'hex'), reference_kind, reference_id
          FROM (SELECT s * 100 + 1 AS id, 'plan:buy-in:' || s AS key, 24 AS kind, 10 AS reference_kind, s AS reference_id
                  FROM generate_series(1, {Sittings}) AS s
                UNION ALL SELECT s * 100 + 2, 'plan:cash-out:' || s, 25, 10, s FROM generate_series(1, {Sittings}) AS s
                UNION ALL SELECT n * 200 + 50, 'plan:round:' || n, 21, 9, n FROM generate_series(1, {RoundTransactions}) AS n
                UNION ALL SELECT ((n % {Sittings}) + 1) * 100 + 60 + n / {Sittings}, 'plan:others:' || n, 21, 15, n
                  FROM generate_series(1, {OtherAccounts}) AS n) AS t
         ORDER BY id;

        INSERT INTO ledger.entry (transaction_id, account_id, amount, balance_after, account_seq)
        SELECT transaction_id, account_id, amount, 0, seq
          FROM (SELECT transaction_id, account_id, amount, row_number() OVER (PARTITION BY account_id ORDER BY transaction_id) AS seq
                  FROM (SELECT s * 100 + 1 AS transaction_id, 5100001 + (s % {Players}) AS account_id, -40000 AS amount FROM generate_series(1, {Sittings}) AS s
                        UNION ALL SELECT s * 100 + 1, 5000001 + (s % {Players}), 40000 FROM generate_series(1, {Sittings}) AS s
                        UNION ALL SELECT s * 100 + 2, 5000001 + (s % {Players}), -40000 FROM generate_series(1, {Sittings}) AS s
                        UNION ALL SELECT s * 100 + 2, 5100001 + (s % {Players}), 40000 FROM generate_series(1, {Sittings}) AS s
                        UNION ALL SELECT n * 200 + 50, 5000000 + p, 1 FROM generate_series(1, {RoundTransactions}) AS n, generate_series(1, {Players}) AS p
                        UNION ALL SELECT n * 200 + 50, 8000001, -{Players} FROM generate_series(1, {RoundTransactions}) AS n
                        UNION ALL SELECT ((n % {Sittings}) + 1) * 100 + 60 + n / {Sittings}, 7000000 + n, 2 FROM generate_series(1, {OtherAccounts}) AS n
                        UNION ALL SELECT ((n % {Sittings}) + 1) * 100 + 60 + n / {Sittings}, 7000000 + (n % {OtherAccounts}) + 1, -1 FROM generate_series(1, {OtherAccounts}) AS n
                        UNION ALL SELECT ((n % {Sittings}) + 1) * 100 + 60 + n / {Sittings}, 7000000 + ((n + 1) % {OtherAccounts}) + 1, -1 FROM generate_series(1, {OtherAccounts}) AS n) AS x) AS y
         ORDER BY transaction_id;
        """;

    /// <summary>10×: the rounds' settlements on the same stacks, nine times as many again — and nothing else.</summary>
    private static readonly string TenTimesTheRounds = $"""
        INSERT INTO ledger.transaction (id, idempotency_key, kind, intent_hash, reference_kind, reference_id) OVERRIDING SYSTEM VALUE
        SELECT n * 200 + 50, 'plan:round:' || n, 21, decode(repeat('00', 32), 'hex'), 9, n
          FROM generate_series({RoundTransactions + 1}, {10 * RoundTransactions}) AS n
         ORDER BY 1;

        INSERT INTO ledger.entry (transaction_id, account_id, amount, balance_after, account_seq)
        SELECT transaction_id, account_id, amount, 0, seq
          FROM (SELECT transaction_id, account_id, amount, 1000000 + row_number() OVER (PARTITION BY account_id ORDER BY transaction_id) AS seq
                  FROM (SELECT n * 200 + 50 AS transaction_id, 5000000 + p AS account_id, 1 AS amount
                          FROM generate_series({RoundTransactions + 1}, {10 * RoundTransactions}) AS n, generate_series(1, {Players}) AS p
                        UNION ALL SELECT n * 200 + 50, 8000001, -{Players}
                          FROM generate_series({RoundTransactions + 1}, {10 * RoundTransactions}) AS n) AS x) AS y
         ORDER BY transaction_id;
        """;

    /// <summary>A cash-out's entries moved by a coin: the stack's by <paramref name="by"/>, the main's back. 1: a coin short; −1: a coin over.</summary>
    private static async Task ShiftCashOutAsync(TestDatabase db, TestPlayer player, long sitting, int by)
    {
        var cashOut = await CashOutOfAsync(db, sitting);
        var stack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, player.Id, Ct);
        await AsOwnerAsync(db, $"UPDATE ledger.entry SET amount = amount + ({by}) WHERE transaction_id = {cashOut} AND account_id = {stack.Value}");
        await AsOwnerAsync(db, $"UPDATE ledger.entry SET amount = amount - ({by}) WHERE transaction_id = {cashOut} AND account_id = {player.Main.Value}");
    }

    private static Task<long> CashOutOfAsync(TestDatabase db, long sitting) =>
        db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-cashout:{sitting}'");

    /// <summary>The ledger's clock moved back: every sitting and every round of the world ended, or began, that much earlier.</summary>
    private static async Task AgeAsync(TestDatabase db, TimeSpan by)
    {
        var interval = $"interval '{(long)by.TotalMilliseconds} milliseconds'";
        await AsOwnerAsync(db, $"UPDATE game.card_seat SET seated_at = seated_at - {interval}, left_at = left_at - {interval}", rows: -1);
        await AsOwnerAsync(db, $"UPDATE game.card_round SET held_at = held_at - {interval}, ended_at = ended_at - {interval}", rows: -1);
    }

    private static string Words(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    /// <summary>A check's lines, as the reconciler reads them: subject, detail, and the count on each.</summary>
    private static async Task<List<(long Sitting, string Detail, long Count)>> LinesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(Most());
        var lines = new List<(long Sitting, string Detail, long Count)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return lines;
    }

    // $1: the most lines a check lists, as the reconciler binds it.
    private static NpgsqlParameter Most() => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = LedgerReconciler.MaxListedPerCheck };

    private static async Task AnalyzeAsync(TestDatabase db)
    {
        await using var analyze = db.Admin.CreateCommand("ANALYZE ledger.account, ledger.transaction, ledger.entry, game.card_seat, game.card_table, game.card_game");
        await analyze.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Writes rows as the database owner, triggers off — the only way such a state can arise. <paramref name="rows"/> −1: any.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql, int rows = 1)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            var changed = await command.ExecuteNonQueryAsync(Ct);
            if (rows >= 0)
            {
                Assert.Equal(rows, changed);
            }
        }

        await transaction.CommitAsync(Ct);
    }
}
