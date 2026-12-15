using System.Globalization;
using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// RoundPaidEachPlayerItsOutcome, Tài Xỉu's check that each player was paid what its position says (docs/THIET-KE-VONG-DOI-DU-LIEU.md
/// §13.1): its paid side starts from the rounds' own settlements now, held there by a fence for the planner ("+ 0"). On real
/// PostgreSQL, through the runtime role: it reports exactly the rounds, and says exactly what, the statement before did
/// (<see cref="RoundPaidBeforeTheFence"/>) — every break below, seen by both — and it does not read the entries other games post to the
/// players' mains, where the statement before, planned as on production, read every one of them.
/// </summary>
public sealed class RoundPaidCheckTests(PostgresFixture fixture)
{
    private static readonly Dice Thirteen = new(2, 5, 6);

    // ---- The plan test's data: production's shape, smaller (2026-11-26: 468 player mains, 39,948 rounds, ~42 bets a round, ~42,000
    // accounts, 6.2 million entries). Rows written as the owner, triggers off; players by id alone — what the statements read. Ids in
    // the order things happened — a round's bets, its settlement, the other games' transactions between rounds — and entries written
    // in their transactions' order, as the ledger writes them.

    /// <summary>Player mains, every one of them on the rounds and on the other game.</summary>
    private const int Mains = 200;

    /// <summary>Settled rounds: ten bets (ids r·100 + 1…10) and one settlement (r·100 + 11) each, under reference kind 2 like the bets.</summary>
    private const int Rounds = 2_000;

    private const int BetsARound = 10;

    /// <summary>
    /// Accounts with a few entries each (other games' escrows), moved by other games' settlements (kind 21, ids r·100 + 60…65): what
    /// makes the planner think one account has few entries, and the round's settlements many — as production's statistics do.
    /// </summary>
    private const int OtherAccounts = 10_000;

    /// <summary>The other game's settlements (ids n·100 + 50), each crediting every player main: 40,000 entries on them, then ten times as many.</summary>
    private const int OtherGameTransactions = 200;

    /// <summary>A round's settlement pays its winner from its escrow: two entries, the round's own (what the check must read).</summary>
    private const int SettlementEntries = 2 * Rounds;

    /// <summary>Every entry on the player mains at first: the bets, the winners' settlements, the other game's.</summary>
    private const int OnTheMains = (Rounds * BetsARound) + Rounds + (OtherGameTransactions * Mains);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each break on a round of its own — a settlement that paid less or more than the position, a refund short or over the stake,
    /// one player's outcome paid to the other, a round paid AND refunded, a settlement that credited a player's safe — and two rounds
    /// untouched. The statement before reports exactly the broken ones, as the test knows it must; the check reports the same lines,
    /// word for word.
    /// </summary>
    [Fact]
    public async Task The_check_reports_every_break_and_says_what_the_statement_before_did()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(1_000_000, Ct);
        var xiu = await world.PlayerAsync(1_000_000, Ct);
        var first = Math.Min(tai.Id, xiu.Id);

        await SettledAsync(world, lease, tai, xiu);
        await VoidedAsync(world, lease, xiu);

        var underpaid = await SettledAsync(world, lease, tai, xiu);
        await AsOwnerAsync(db, $"UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {underpaid.Id} AND player_id = {tai.Id}");
        var overpaid = await SettledAsync(world, lease, tai, xiu);
        await AsOwnerAsync(db, $"UPDATE game.round_player SET payout = payout - 1 WHERE round_id = {overpaid.Id} AND player_id = {tai.Id}");
        var refundedShort = await VoidedAsync(world, lease, xiu);
        await AsOwnerAsync(db, $"UPDATE game.round_player SET stake = stake + 1 WHERE round_id = {refundedShort.Id}");
        var refundedOver = await VoidedAsync(world, lease, xiu);
        await AsOwnerAsync(db, $"UPDATE game.round_player SET stake = stake - 1 WHERE round_id = {refundedOver.Id}");
        var swapped = await SettledAsync(world, lease, tai, xiu);
        await AsOwnerAsync(
            db,
            $"""
            UPDATE game.round_player AS p
               SET side = o.side, stake = o.stake, bets = o.bets, refund = o.refund, payout = o.payout, rake = o.rake
              FROM game.round_player AS o
             WHERE p.round_id = {swapped.Id} AND o.round_id = p.round_id AND o.player_id <> p.player_id
            """,
            rows: 2);
        var refundedToo = await SettledAsync(world, lease, tai, xiu);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:round-paid:refunded-too"),
                TransactionKind.VoidRefund,
                [new Posting(xiu.Main, -500), new Posting(tai.Main, 500)],
                new LedgerReference(LedgerReferenceKind.GameRound, refundedToo.Id)),
            Ct);
        var toTheSafe = await SettledAsync(world, lease, tai, xiu);
        var taiSafe = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, tai.Id, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:round-paid:to-the-safe"),
                TransactionKind.Settle,
                [new Posting(xiu.Main, -700), new Posting(taiSafe, 700)],
                new LedgerReference(LedgerReferenceKind.GameRound, toTheSafe.Id)),
            Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, Ct);
        var before = await LinesAsync(connection, transaction, RoundPaidBeforeTheFence.Sql);
        var now = await LinesAsync(connection, transaction, TaiXiuRoundsReconciliation.RoundPaidSql);

        // What the statement before reported, as the test knows it must: every break, and nothing else — the untouched rounds not, the
        // safe's credit not as a payment (its player was paid in full on its main), the debit that paid it yes.
        (long Round, string Detail, long Count)[] expected =
        [
            Line(underpaid, 3, players: 1, tai.Id),
            Line(overpaid, 3, players: 1, tai.Id),
            Line(refundedShort, 4, players: 1, xiu.Id),
            Line(refundedOver, 4, players: 1, xiu.Id),
            Line(swapped, 3, players: 2, first),
            Line(refundedToo, 3, players: 2, first),
            Line(toTheSafe, 3, players: 1, xiu.Id),
        ];
        Assert.Equal(expected, before);

        // Now: the same lines, word for word, and the same count on each.
        Assert.Equal(before, now);
    }

    /// <summary>
    /// Production's shape, smaller, under the settings a run plans with (<see cref="ExplainedPlan.ReconcilerSettings"/>): player mains
    /// carrying the rounds' bets and another game's settlements, thousands of other accounts with a few entries each. The statement
    /// before plans as on production — the mains, every entry on them, a transaction probe each — and reads more with every entry the
    /// other game posts; the check reads the rounds' settlements' entries alone, the same buffers whatever the other game posts, each
    /// part of it run once. Without the fence ("+ 0" written "= 2") the check is the statement before: this test turns red.
    /// </summary>
    [Fact]
    public async Task The_check_reads_the_rounds_own_entries_however_many_other_games_post_to_the_players_mains()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await AsOwnerAsync(db, Production, rows: -1);
        await AnalyzeAsync(db);
        var before = await ExplainedPlan.OfAsync(db.App, RoundPaidBeforeTheFence.Sql, [Most()], Ct);
        var now = await ExplainedPlan.OfAsync(db.App, TaiXiuRoundsReconciliation.RoundPaidSql, [Most()], Ct);

        await AsOwnerAsync(db, TenTimesTheOtherGame, rows: -1);
        await AnalyzeAsync(db);
        var beforeTenTimes = await ExplainedPlan.OfAsync(db.App, RoundPaidBeforeTheFence.Sql, [Most()], Ct);
        var nowTenTimes = await ExplainedPlan.OfAsync(db.App, TaiXiuRoundsReconciliation.RoundPaidSql, [Most()], Ct);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"before: {before.Buffers} buffers, {before.RowsRead("entry")} entries read ({before.Scans}); {beforeTenTimes.Buffers} buffers, {beforeTenTimes.RowsRead("entry")} entries read with the other game ten times over. Now: {now.Buffers} buffers, {now.RowsRead("entry")} entries read ({now.Scans}); {nowTenTimes.Buffers} buffers, {nowTenTimes.RowsRead("entry")} entries read."));

        // 1. The data leads the statement before as production's did (2026-11-26): the player mains by uq_account_owner, their entries
        // by uq_entry_account_seq, a transaction_pkey probe for each — every entry on the mains, the other game's with them. Planned any
        // other way, this test would measure nothing.
        Assert.True(
            before.ScansBy("account", "uq_account_owner") > 0 && before.ScansBy("entry", "uq_entry_account_seq") > 0
            && before.ScansBy("transaction", "transaction_pkey") >= OnTheMains,
            $"the data no longer reproduces production: the statement before scanned {before.Scans}, probing transaction_pkey {before.ScansBy("transaction", "transaction_pkey")} times for the {OnTheMains} entries on the mains");
        Assert.True(before.RowsRead("entry") >= OnTheMains, $"the data no longer reproduces production: the statement before read {before.RowsRead("entry")} entries, fewer than the {OnTheMains} on the mains");

        // 2. Its work grows with the other game's entries.
        Assert.True(
            beforeTenTimes.RowsRead("entry") >= 4 * before.RowsRead("entry"),
            $"the statement before read {before.RowsRead("entry")} entries, then {beforeTenTimes.RowsRead("entry")} with the other game ten times over: the data no longer reproduces production");

        // 3 and 4 together: a fence that breaks shows in every one of them it breaks.
        List<string> broken = [];

        // 3. It costs four times the check's buffers and more, at either size.
        if (before.Buffers < 4 * now.Buffers)
        {
            broken.Add(Words($"3: the statement before touched {before.Buffers} buffers, the check {now.Buffers}"));
        }

        if (beforeTenTimes.Buffers < 4 * nowTenTimes.Buffers)
        {
            broken.Add(Words($"3: with the other game ten times over, the statement before touched {beforeTenTimes.Buffers} buffers, the check {nowTenTimes.Buffers}"));
        }

        // 4. The check: the rounds' settlements' entries alone, the same buffers whatever the other game posts, each part of it run once
        // (a fence that made the planner take the paid side for one row must not leave it rescanned under a nested loop).
        if (now.RowsRead("entry") > SettlementEntries || nowTenTimes.RowsRead("entry") > SettlementEntries)
        {
            broken.Add(Words($"4: the check read {now.RowsRead("entry")} entries, then {nowTenTimes.RowsRead("entry")} with the other game ten times over; the rounds' settlements have {SettlementEntries}"));
        }

        if (4 * nowTenTimes.Buffers > 5 * now.Buffers)
        {
            broken.Add(Words($"4: the check touched {now.Buffers} buffers, then {nowTenTimes.Buffers} with the other game ten times over (at most a quarter more)"));
        }

        if (now.MostLoops("Aggregate", "Materialize") != 1 || nowTenTimes.MostLoops("Aggregate", "Materialize") != 1)
        {
            broken.Add(Words($"4: an aggregate or a materialized part of the check ran {now.MostLoops("Aggregate", "Materialize")} times, then {nowTenTimes.MostLoops("Aggregate", "Materialize")}"));
        }

        Assert.Empty(broken);
    }

    /// <summary>
    /// 1×: the player mains, the rounds with their positions, bets and settlements, the other game's settlements, the other games'
    /// settlements of the other accounts. Ids set by hand: the database is new, and every row's place is known.
    /// </summary>
    private static readonly string Production = $"""
        INSERT INTO ledger.account (id, kind, allow_negative, singleton, owner_id) OVERRIDING SYSTEM VALUE
        SELECT 1000000 + p, 1, false, false, p FROM generate_series(1, {Mains}) AS p
        UNION ALL SELECT 2000000 + r, 20, false, false, r FROM generate_series(1, {Rounds}) AS r
        UNION ALL SELECT 3000000 + n, 20, false, false, 5000000 + n FROM generate_series(1, {OtherAccounts}) AS n
        UNION ALL SELECT 4000001, 20, false, false, 9000000;

        INSERT INTO game.round (id, game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at, closed_at, settled_at,
                                die1, die2, die3, matched) OVERRIDING SYSTEM VALUE
        SELECT r, {TaiXiuClassicGame.GameId}, r, 3, 15000, 10000, 200, 1000, o, o + interval '15 seconds', o + interval '15 seconds',
               o + interval '25 seconds', 2, 5, 6, 5000
          FROM generate_series(1, {Rounds}) AS r, LATERAL (SELECT now() - ({Rounds} + 1 - r) * interval '75 seconds' AS o) AS x;

        INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake)
        SELECT r, ((r * 2) % {Mains}) + 1, 1, 5000, 5, 0, 9800, 200 FROM generate_series(1, {Rounds}) AS r
        UNION ALL SELECT r, ((r * 2 + 1) % {Mains}) + 1, 2, 5000, 5, 0, 0, 0 FROM generate_series(1, {Rounds}) AS r;

        INSERT INTO ledger.transaction (id, idempotency_key, kind, intent_hash, reference_kind, reference_id) OVERRIDING SYSTEM VALUE
        SELECT id, key, kind, decode(repeat('00', 32), 'hex'), reference_kind, reference_id
          FROM (SELECT r * 100 + b AS id, 'plan:bet:' || (r * 100 + b) AS key, 20 AS kind, 2 AS reference_kind, r AS reference_id
                  FROM generate_series(1, {Rounds}) AS r, generate_series(1, {BetsARound}) AS b
                UNION ALL SELECT r * 100 + 11, 'plan:settle:' || r, 21, 2, r FROM generate_series(1, {Rounds}) AS r
                UNION ALL SELECT n * 100 + 50, 'plan:other:' || n, 21, 9, n FROM generate_series(1, {OtherGameTransactions}) AS n
                UNION ALL SELECT ((n % {Rounds}) + 1) * 100 + 60 + n / {Rounds}, 'plan:others:' || n, 21, 15, n
                  FROM generate_series(1, {OtherAccounts}) AS n) AS t
         ORDER BY id;

        INSERT INTO ledger.entry (transaction_id, account_id, amount, balance_after, account_seq)
        SELECT transaction_id, account_id, amount, 0, seq
          FROM (SELECT transaction_id, account_id, amount, row_number() OVER (PARTITION BY account_id ORDER BY transaction_id) AS seq
                  FROM (SELECT r * 100 + b AS transaction_id,
                               1000000 + CASE WHEN b <= {BetsARound / 2} THEN ((r * 2) % {Mains}) + 1 ELSE ((r * 2 + 1) % {Mains}) + 1 END AS account_id,
                               -1000 AS amount
                          FROM generate_series(1, {Rounds}) AS r, generate_series(1, {BetsARound}) AS b
                        UNION ALL SELECT r * 100 + b, 2000000 + r, 1000 FROM generate_series(1, {Rounds}) AS r, generate_series(1, {BetsARound}) AS b
                        UNION ALL SELECT r * 100 + 11, 2000000 + r, -9800 FROM generate_series(1, {Rounds}) AS r
                        UNION ALL SELECT r * 100 + 11, 1000000 + ((r * 2) % {Mains}) + 1, 9800 FROM generate_series(1, {Rounds}) AS r
                        UNION ALL SELECT n * 100 + 50, 1000000 + p, 1 FROM generate_series(1, {OtherGameTransactions}) AS n, generate_series(1, {Mains}) AS p
                        UNION ALL SELECT n * 100 + 50, 4000001, -{Mains} FROM generate_series(1, {OtherGameTransactions}) AS n
                        UNION ALL SELECT ((n % {Rounds}) + 1) * 100 + 60 + n / {Rounds}, 3000000 + n, 2 FROM generate_series(1, {OtherAccounts}) AS n
                        UNION ALL SELECT ((n % {Rounds}) + 1) * 100 + 60 + n / {Rounds}, 3000000 + (n % {OtherAccounts}) + 1, -1 FROM generate_series(1, {OtherAccounts}) AS n
                        UNION ALL SELECT ((n % {Rounds}) + 1) * 100 + 60 + n / {Rounds}, 3000000 + ((n + 1) % {OtherAccounts}) + 1, -1 FROM generate_series(1, {OtherAccounts}) AS n) AS x) AS y
         ORDER BY transaction_id;
        """;

    /// <summary>10×: the other game's settlements on the same player mains, nine times as many again — and nothing else.</summary>
    private static readonly string TenTimesTheOtherGame = $"""
        INSERT INTO ledger.transaction (id, idempotency_key, kind, intent_hash, reference_kind, reference_id) OVERRIDING SYSTEM VALUE
        SELECT n * 100 + 50, 'plan:other:' || n, 21, decode(repeat('00', 32), 'hex'), 9, n
          FROM generate_series({OtherGameTransactions + 1}, {10 * OtherGameTransactions}) AS n
         ORDER BY 1;

        INSERT INTO ledger.entry (transaction_id, account_id, amount, balance_after, account_seq)
        SELECT transaction_id, account_id, amount, 0, seq
          FROM (SELECT transaction_id, account_id, amount, 1000000 + row_number() OVER (PARTITION BY account_id ORDER BY transaction_id) AS seq
                  FROM (SELECT n * 100 + 50 AS transaction_id, 1000000 + p AS account_id, 1 AS amount
                          FROM generate_series({OtherGameTransactions + 1}, {10 * OtherGameTransactions}) AS n, generate_series(1, {Mains}) AS p
                        UNION ALL SELECT n * 100 + 50, 4000001, -{Mains}
                          FROM generate_series({OtherGameTransactions + 1}, {10 * OtherGameTransactions}) AS n) AS x) AS y
         ORDER BY transaction_id;
        """;

    /// <summary>A round Tài 5,000 against Xỉu 3,000, Tài wins: settled.</summary>
    private static async Task<RoundRecord> SettledAsync(TaiXiuWorld world, TaiXiuLease lease, TestPlayer tai, TestPlayer xiu)
    {
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 3_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        return round;
    }

    /// <summary>A round with one bet of 1,000 on Xỉu: refunded.</summary>
    private static async Task<RoundRecord> VoidedAsync(TaiXiuWorld world, TaiXiuLease lease, TestPlayer xiu)
    {
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(xiu, Side.Xiu, 1_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        return round;
    }

    private static (long Round, string Detail, long Count) Line(RoundRecord round, int status, int players, long firstPlayer) =>
        (round.Id,
         string.Create(
             CultureInfo.InvariantCulture,
             $"round {round.Id} (session {round.Sid}, status {status}): {players} players were not paid what their position says, the first is player {firstPlayer}"),
         7);

    /// <summary>A check's lines, as the reconciler reads them: subject, detail, and the count on each.</summary>
    private static async Task<List<(long Round, string Detail, long Count)>> LinesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(Most());
        var lines = new List<(long Round, string Detail, long Count)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return lines;
    }

    private static string Words(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    // $1: the most lines a check lists, as the reconciler binds it.
    private static NpgsqlParameter Most() => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = LedgerReconciler.MaxListedPerCheck };

    private static async Task AnalyzeAsync(TestDatabase db)
    {
        await using var analyze = db.Admin.CreateCommand("ANALYZE ledger.account, ledger.transaction, ledger.entry, game.round, game.round_player");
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
