using System.Reflection;
using Games.BanCa;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// V605 and V606 (step P4b) on a database with rows (CLAUDE.md §4: a backfill or a CHECK over an empty template proves nothing): at the
/// migration before them, Bắn Cá rows of every state — Thiềm Thừ's rooms 3 and 4 and Hải Thần's room 3: pops of the dragon and of the frog,
/// awards, pop orders pending, taken and cancelled, the virtual boards — and rows each of the four changed checks of the reconciliation
/// names. After them every row is as it was, of pot 0; the keys of three columns are validated, the award CHECK too, the items' index is
/// valid; the room's two jackpots are in; the admin's levers of V591 act as before. And the portal lead's D3 (d): the four queries the
/// reconciliation changed give, on the same rows, row for row what they gave before V605.
/// </summary>
public sealed class BanCaGodsMigrationTests(PostgresFixture fixture)
{
    private const string BeforeV605 = "20261215105000_LiengThreeBettingRounds";

    private const string V606 = "20261215107000_BanCaGodsValidate";

    private const long Funds = 1_000_000;

    private const long Bullet = 1_000;

    /// <summary>The dragon's fish id in these desks' worlds.</summary>
    private const long Dragon = 900;

    /// <summary>The rows V605 adds: Hải Thần's room 4.</summary>
    private const string NotTheGods = "NOT (t.game_id = 2400 AND t.room_kind = 4)";

    /// <summary>Every table whose rows V605 must leave, each row as JSON without the new columns, in a fixed order; the rows it adds aside.</summary>
    private static readonly (string Table, string Order, string Where)[] Tables =
    [
        ("banca_room", "t.game_id, t.room_kind", NotTheGods),
        ("banca_jackpot", "t.game_id, t.room_kind", NotTheGods),
        ("banca_virtual_board", "t.game_id, t.room_kind", NotTheGods),
        ("banca_pop_order", "t.id", "true"),
        ("banca_pop", "t.id", "true"),
        ("banca_award", "t.session_id, t.bullet_id", "true"),
        ("banca_desk", "t.id", "true"),
        ("banca_session", "t.id", "true"),
        ("banca_batch", "t.session_id, t.seq", "true"),
    ];

    /// <summary>
    /// The four queries of the reconciliation V605 changes (LedgerReconciler.BanCa.cs) as they were before it, word for word: dumped from
    /// the reconciler of 423c0530 by reflection, its interpolations resolved. Frozen here, so that the comparison is with what ran.
    /// </summary>
    private static readonly (string Name, string Before)[] Queries =
    [
        ("BanCaBatchSql", BatchSqlBeforeV605),
        ("BanCaPopSql", PopSqlBeforeV605),
        ("BanCaJackpotMovesSql", JackpotMovesSqlBeforeV605),
        ("BanCaJackpotSeedSql", JackpotSeedSqlBeforeV605),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rows_of_every_state_stay_of_pot_0_the_keys_are_valid_and_the_four_checks_name_what_they_named()
    {
        var rows = new Dictionary<string, string>();
        var named = new Dictionary<string, string[]>();
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV605,
            async db =>
            {
                Assert.Equal(0L, await db.ScalarAsync<long>(
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'banca_jackpot' AND column_name = 'pot_kind'"));
                await SeedAsync(db);
                foreach (var (table, order, where) in Tables)
                {
                    rows[table] = await RowsAsync(db, table, order, where);
                }

                foreach (var (name, sql) in Queries)
                {
                    named[name] = await NamedAsync(db, sql);
                }

                // Each names what was broken for it: two batches (a won moved; the frog's pop's amount moved its jackpot's share), that pop,
                // three stray coins (room 1 and Hải Thần's room 4: no row; Thiềm Thừ's room 3), Hải Thần's room 3 under its raised seed.
                Assert.Equal([2, 1, 3, 1], Queries.Select(query => named[query.Name].Length));

                Assert.Equal("1:2400:3,2:400:3,3:400:4", await db.ScalarAsync<string>(
                    "SELECT string_agg(status || ':' || game_id || ':' || room_kind, ',' ORDER BY status, game_id) FROM game.banca_pop_order"));
                Assert.Equal("1:400:3,1:400:3,1:2400:3,3:400:4", await db.ScalarAsync<string>(
                    "SELECT string_agg(cause || ':' || game_id || ':' || room_kind, ',' ORDER BY cause, game_id) FROM game.banca_pop"));
            },
            async db =>
            {
                foreach (var (table, order, where) in Tables)
                {
                    Assert.True(rows[table].Length > 2, $"{table}: no rows seeded before V605");
                    Assert.Equal(rows[table], await RowsAsync(db, table, order, where));
                }

                // D3 (d): each query names, row for row, what it named before — and named something. All four are read.
                Assert.Equal(4, Queries.Length);
                foreach (var (name, _) in Queries)
                {
                    Assert.True(named[name].Length > 0, $"{name}: named nothing before V605 — the comparison would be empty");
                    Assert.Equal(named[name], await NamedAsync(db, ReconcilerSql(name)));
                }

                // Every row before V605 is of pot 0, with no ceiling; the room's gods' two are 2400's room 4 alone.
                Assert.Equal(
                    "banca_jackpot:0:3|banca_pop:0:4|banca_pop_order:0:3|banca_virtual_board:0:3",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(t.name || ':' || t.pots || ':' || t.n, '|' ORDER BY t.name)
                          FROM (SELECT 'banca_jackpot' AS name, string_agg(DISTINCT pot_kind::text, ',') AS pots, count(*) AS n FROM game.banca_jackpot WHERE full_at IS NULL
                                UNION ALL SELECT 'banca_virtual_board', string_agg(DISTINCT pot_kind::text, ','), count(*) FROM game.banca_virtual_board WHERE NOT (game_id = 2400 AND room_kind = 4)
                                UNION ALL SELECT 'banca_pop_order', string_agg(DISTINCT pot_kind::text, ','), count(*) FROM game.banca_pop_order
                                UNION ALL SELECT 'banca_pop', string_agg(DISTINCT pot_kind::text, ','), count(*) FROM game.banca_pop) AS t
                        """));
                Assert.Equal(
                    "2400:4:39:2000000:100:10000000|2400:4:79:10000000:100:80000000",
                    await db.ScalarAsync<string>(
                        "SELECT string_agg(concat_ws(':', game_id, room_kind, pot_kind, seed, contribute_bp, full_at), '|' ORDER BY pot_kind) FROM game.banca_jackpot WHERE full_at IS NOT NULL"));
                Assert.Equal("2400:4:39:f|2400:4:79:f", await db.ScalarAsync<string>(
                    "SELECT string_agg(concat_ws(':', game_id, room_kind, pot_kind, enabled), '|' ORDER BY pot_kind) FROM game.banca_virtual_board WHERE game_id = 2400 AND room_kind = 4"));

                // The keys, the CHECKs, the indexes: built, validated, of the columns they name.
                Assert.Equal(
                    "banca_jackpot_pkey:true:3,banca_virtual_board_pkey:true:3,ck_banca_award_kind:true:0,ck_banca_jackpot_pot:true:0,ck_banca_pop_cause:true:0,"
                    + "fk_banca_pop_jackpot:true:3,fk_banca_pop_order:true:4,fk_banca_pop_order_jackpot:true:3,fk_banca_virtual_board_jackpot:true:3,uq_banca_pop_order_room:true:4",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(conname || ':' || convalidated || ':' || CASE WHEN contype = 'c' THEN 0 ELSE array_length(conkey, 1) END, ',' ORDER BY conname)
                          FROM pg_constraint
                         WHERE connamespace = 'game'::regnamespace
                           AND conname IN ('banca_jackpot_pkey', 'banca_virtual_board_pkey', 'ck_banca_award_kind', 'ck_banca_jackpot_pot', 'ck_banca_pop_cause',
                                           'fk_banca_pop_jackpot', 'fk_banca_pop_order', 'fk_banca_pop_order_jackpot', 'fk_banca_virtual_board_jackpot', 'uq_banca_pop_order_room')
                        """));
                Assert.Equal(
                    "ix_banca_award_god_item:true:false:1,uq_banca_pop_god:true:true:2,uq_banca_pop_order_pending:true:true:3",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(c.relname || ':' || i.indisvalid || ':' || i.indisunique || ':' || i.indnatts, ',' ORDER BY c.relname)
                          FROM pg_index AS i JOIN pg_class AS c ON c.oid = i.indexrelid
                         WHERE c.relname IN ('ix_banca_award_god_item', 'uq_banca_pop_god', 'uq_banca_pop_order_pending') AND c.relnamespace = 'game'::regnamespace
                        """));

                // The admin's levers under V591's signatures act on pot 0 as before: the pending order is cancelled, Hải Thần's room 3 board set.
                await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
                await using (var cancel = backoffice.CreateCommand("SELECT game.admin_cancel_banca_pop(2400::smallint, 3::smallint)"))
                {
                    Assert.IsType<long>(await cancel.ExecuteScalarAsync(Ct));
                }

                await using (var board = backoffice.CreateCommand("SELECT game.admin_set_banca_virtual_board(2400::smallint, 3::smallint, false, 'tests')"))
                {
                    Assert.Equal(true, await board.ExecuteScalarAsync(Ct));
                }

                Assert.Equal("2:1,3:2", await db.ScalarAsync<string>(
                    "SELECT string_agg(status || ':' || n, ',' ORDER BY status) FROM (SELECT status, count(*) AS n FROM game.banca_pop_order GROUP BY status) AS t"));
            },
            end: V606);
    }

    /// <summary>V605's own guard: a god's jackpot that holds an entry before its row stops it — nothing applied, the database as it was.</summary>
    [Fact]
    public async Task A_gods_jackpot_holding_an_entry_before_its_row_stops_V605()
    {
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughWithStoresAsync(
            BeforeV605,
            async db =>
            {
                var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
                var golden = await db.Ledger.EnsureAccountAsync(AccountKind.JackpotReal, 2_400_000_079_004, Ct);
                Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
                    LedgerCommand.Create(IdempotencyKey.From("test:banca-gods:early"), TransactionKind.Transfer, [new Posting(house, -1), new Posting(golden, 1)]), Ct)).Status);
            },
            _ => Task.CompletedTask,
            end: V606));
        Assert.Equal("P0001", stopped.SqlState);
        Assert.Contains("holds entries before its row", stopped.MessageText, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the hosts before P4b write, through the stores of today on the schema before V605 (their pot-0 paths read no column of V605):
    /// each version's dragon pop of room 3, Thiềm Thừ's frog with its roar, a coin and its critical pop, an order of each state, a board
    /// switched — then the rows each changed check names: a batch's won moved, a pop's amount moved, stray coins on jackpots of rooms with
    /// and without a row, a seed raised over what its jackpot holds.
    /// </summary>
    private static async Task SeedAsync(TestDatabase db)
    {
        var world = await BanCaWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BanCaVersions.HaiThanGameId, open: true, "the tests", "open for the tests", Ct));
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

        await BanCaHaiThanTests.DragonPopAsync(world, BanCaVersions.ThiemThuGameId);
        var (haiThanPlayer, _) = await BanCaHaiThanTests.DragonPopAsync(world, BanCaVersions.HaiThanGameId);

        // An order of Thiềm Thừ's room 3, taken by its player's pop.
        var lair = await world.DeskAsync(RoomKind.Dragon, Ct);
        var (player, hunter) = await world.OpenAsync(Funds, lair.Id, 0, Ct);
        var order = (long)(await ScalarAsync(backoffice, $"SELECT game.admin_order_banca_pop(400::smallint, 3::smallint, {player.Id}, 'tests', NULL)"))!;
        await world.WriteAsync(BanCaWorld.Batch(hunter, lair, 1, shots: [.. Enumerable.Range(1, 7).Select(id => new BanCaShot(id, Bullet))]), Ct);
        await world.WriteAsync(BanCaWorld.Batch(hunter, lair, 2, hits: [.. Enumerable.Range(1, 6).Select(n => Ball(n, n))]), Ct);
        Assert.Single((await world.WriteAsync(BanCaWorld.Batch(hunter, lair, 3, hits: [
            new BanCaHit(7, Dragon, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null) { OrderId = order } }]), Ct)).Pops);

        // The frog: its roar and a coin, then a critical shot.
        var pond = await world.DeskAsync(RoomKind.Frog, Ct);
        var (_, tamer) = await world.OpenAsync(Funds, pond.Id, 0, Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 1, shots: [new(1, Bullet), new(2, Bullet), new(3, Bullet)]), Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 2, hits: [
            new BanCaHit(1, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.FrogStage, 1, null, null, 60) { FromStage = 0 } },
            new BanCaHit(2, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.Coin, 1, null, null, 5) }]), Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 3, hits: [
            new BanCaHit(3, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Pop = new BanCaPopAsk(4, BanCaPopCause.FrogCritical, 1) }]), Ct);

        // An order cancelled (Thiềm Thừ's room 4), one pending (Hải Thần's room 3); Hải Thần's room 3 board switched on.
        Assert.NotNull(await ScalarAsync(backoffice, $"SELECT game.admin_order_banca_pop(400::smallint, 4::smallint, {player.Id}, 'tests', NULL)"));
        Assert.NotNull(await ScalarAsync(backoffice, "SELECT game.admin_cancel_banca_pop(400::smallint, 4::smallint)"));
        Assert.NotNull(await ScalarAsync(backoffice, $"SELECT game.admin_order_banca_pop(2400::smallint, 3::smallint, {haiThanPlayer.Id}, 'tests', 'pending')"));
        Assert.Equal(true, await ScalarAsync(backoffice, "SELECT game.admin_set_banca_virtual_board(2400::smallint, 3::smallint, true, 'tests')"));

        // What each changed check names: a batch's won and a pop's amount moved, stray coins, a seed over its jackpot.
        await db.ScalarAsync<object>($"UPDATE game.banca_batch SET won = won + 1 WHERE session_id = {hunter.SessionId} AND seq = 2 RETURNING seq");
        await db.ScalarAsync<object>($"UPDATE game.banca_pop SET amount = amount + 1 WHERE cause = {(short)BanCaPopCause.FrogCritical} RETURNING id");
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        foreach (var owner in new[] { 400_000_000_001L, 400_000_000_003L, 2_400_000_000_004L })
        {
            var jackpot = await db.Ledger.EnsureAccountAsync(AccountKind.JackpotReal, owner, Ct);
            Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(
                LedgerCommand.Create(IdempotencyKey.From($"test:banca-gods-stray:{owner}"), TransactionKind.Transfer, [new Posting(house, -1), new Posting(jackpot, 1)]), Ct)).Status);
        }

        await db.ScalarAsync<object>("UPDATE game.banca_jackpot SET seed = seed * 100 WHERE game_id = 2400 AND room_kind = 3 RETURNING seed");
    }

    private static BanCaHit Ball(long bulletId, int ordinal) =>
        new(bulletId, Dragon, FishKinds.Dragon, 0) { Award = new BanCaAward(BanCaAwardKind.Ball, ordinal, 200, 9_600, null) };

    private static async Task<object?> ScalarAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        var value = await command.ExecuteScalarAsync(Ct);
        return value is DBNull ? null : value;
    }

    private static Task<string> RowsAsync(TestDatabase db, string table, string order, string where) => db.ScalarAsync<string>(
        $"SELECT coalesce(string_agg((to_jsonb(t) - 'pot_kind' - 'full_at')::text, ';' ORDER BY {order}), '') FROM game.{table} AS t WHERE {where}");

    /// <summary>What a check's query names, as the reconciler reads it (the runtime role, its limit): subject, detail, total — each row.</summary>
    private static async Task<string[]> NamedAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = 1_000 });
        var named = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            named.Add($"{(reader.IsDBNull(0) ? "null" : reader.GetInt64(0))}|{reader.GetString(1)}|{reader.GetInt64(2)}");
        }

        return [.. named];
    }

    /// <summary>A query of the reconciler as it is now: Bắn Cá's set holds it. A name it does not hold is a failure, never an empty query.</summary>
    private static string ReconcilerSql(string name)
    {
        var field = typeof(BanCaReconciliation).GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
        Assert.True(field is not null, $"{name}: BanCaReconciliation holds no such query — the comparison would read nothing");
        return Assert.IsType<string>(field.GetValue(null));
    }

    private const string BatchSqlBeforeV605 = """
        SELECT b.session_id,
               format('Bắn Cá session %s batch %s: it says %s to the escrow and %s to its room''s jackpot; its transaction %s moved the escrow %s, the jackpot %s and the house %s (%s entries on other accounts)',
                      b.session_id, b.seq, v.net, v.pool, coalesce(x.id::text, 'none'), coalesce(m.escrow, 0), coalesce(m.pool, 0), coalesce(m.house, 0), coalesce(m.strangers, 0)),
               count(*) OVER ()
          FROM game.banca_batch AS b
          JOIN game.banca_session AS s ON s.id = b.session_id
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          LEFT JOIN (SELECT u.session_id, u.resolved_seq, sum(u.bet * 100 / 10000) AS share
                       FROM game.banca_bullet AS u
                       JOIN game.banca_session AS us ON us.id = u.session_id
                       JOIN game.banca_desk AS ud ON ud.id = us.desk_id
                      WHERE u.outcome IN (1, 2, 4, 5) AND ud.room_kind IN (3, 4)
                      GROUP BY u.session_id, u.resolved_seq) AS c ON c.session_id = b.session_id AND c.resolved_seq = b.seq
          LEFT JOIN (SELECT p.session_id, p.seq, sum(p.amount) AS paid, sum(p.reseed) AS reseeded
                       FROM game.banca_pop AS p
                      GROUP BY p.session_id, p.seq) AS j ON j.session_id = b.session_id AND j.seq = b.seq
         CROSS JOIN LATERAL (SELECT b.won + b.refunded - b.staked AS net,
                                    coalesce(c.share, 0) - coalesce(j.paid, 0) + coalesce(j.reseeded, 0) AS pool,
                                    (b.won + b.refunded - b.staked <> 0 OR coalesce(c.share, 0) <> 0 OR j.session_id IS NOT NULL) AS moves,
                                    b.intent_hash = sha256(convert_to(format('banca:out:%s', b.session_id), 'UTF8')) AS closing) AS v
          LEFT JOIN ledger.transaction AS x ON x.idempotency_key = format('banca:b:%s:%s', b.session_id, b.seq)
          LEFT JOIN LATERAL (SELECT coalesce(sum(e.amount) FILTER (WHERE a.kind = 72 AND a.owner_id = b.session_id), 0) AS escrow,
                                    coalesce(sum(e.amount) FILTER (WHERE a.kind = 40 AND a.owner_id = (d.game_id::bigint * 1000000000 + d.room_kind)), 0) AS pool,
                                    coalesce(sum(e.amount) FILTER (WHERE a.kind = 31), 0) AS house,
                                    count(*) FILTER (WHERE NOT ((a.kind = 72 AND a.owner_id = b.session_id)
                                                                OR (a.kind = 40 AND a.owner_id = (d.game_id::bigint * 1000000000 + d.room_kind))
                                                                OR a.kind = 31)) AS strangers
                               FROM ledger.entry AS e
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE e.transaction_id = x.id) AS m ON true
         WHERE NOT v.closing
           AND ((v.moves AND (x.id IS NULL OR x.reference_kind IS DISTINCT FROM 30
                              OR x.reference_id IS DISTINCT FROM b.session_id OR m.escrow <> v.net OR m.pool <> v.pool
                              OR m.house <> -v.net - v.pool OR m.strangers > 0))
                OR (NOT v.moves AND x.id IS NOT NULL))
         ORDER BY b.session_id, b.seq
         LIMIT $1
        """;

    private const string PopSqlBeforeV605 = """
        SELECT p.session_id,
               format('Bắn Cá pop %s (room %s, session %s batch %s, cause %s) paid %s at a desk of room %s; its jackpot held %s before the batch; its session holds %s balls of the visit',
                      p.id, p.room_kind, p.session_id, p.seq, p.cause, p.amount, d.room_kind, coalesce((e.balance_after - e.amount)::text, 'unknown'), coalesce(n.balls, 0)),
               count(*) OVER ()
          FROM game.banca_pop AS p
          JOIN game.banca_session AS s ON s.id = p.session_id
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          LEFT JOIN ledger.transaction AS x ON x.idempotency_key = format('banca:b:%s:%s', p.session_id, p.seq)
          LEFT JOIN ledger.account AS a ON a.kind = 40 AND a.owner_id = (d.game_id::bigint * 1000000000 + p.room_kind)
          LEFT JOIN ledger.entry AS e ON e.transaction_id = x.id AND e.account_id = a.id
          LEFT JOIN LATERAL (SELECT count(*) AS balls
                               FROM game.banca_award AS w
                              WHERE w.session_id = p.session_id AND w.desk_id = p.desk_id AND w.boss_fish_id = p.boss_fish_id
                                AND w.kind = 1) AS n ON p.cause = 1
         WHERE p.room_kind <> d.room_kind
            OR (e.id IS NOT NULL AND e.balance_after - e.amount <> p.amount)
            OR (p.cause = 1 AND coalesce(n.balls, 0) <> 6)
         ORDER BY p.session_id, p.id
         LIMIT $1
        """;

    private const string JackpotMovesSqlBeforeV605 = """
        SELECT a.owner_id,
               format('Bắn Cá jackpot of game %s room %s (account %s%s): ledger transaction %s (key %s) moved it %s, and is neither its seed nor a batch of a session in its room',
                      g.game_id, a.owner_id - g.first_owner, a.id, CASE WHEN j.game_id IS NULL THEN ', a room without a jackpot of the game' ELSE '' END,
                      x.id, x.idempotency_key, e.amount),
               count(*) OVER ()
          FROM (VALUES (400::smallint, 400000000000::bigint, 401000000000::bigint), (2400::smallint, 2400000000000::bigint, 2401000000000::bigint)) AS g(game_id, first_owner, next_owner)
          JOIN ledger.account AS a ON a.kind = 40 AND a.owner_id >= g.first_owner AND a.owner_id < g.next_owner
          LEFT JOIN game.banca_jackpot AS j ON j.game_id = g.game_id AND j.room_kind = a.owner_id - g.first_owner
          JOIN ledger.entry AS e ON e.account_id = a.id
          JOIN ledger.transaction AS x ON x.id = e.transaction_id
          LEFT JOIN game.banca_session AS s ON x.reference_kind = 30 AND s.id = x.reference_id
          LEFT JOIN game.banca_desk AS d ON d.id = s.desk_id
         WHERE j.game_id IS NULL
            OR (x.idempotency_key <> (CASE WHEN j.game_id = 400 THEN format('banca:seed:%s', j.room_kind) ELSE format('banca:seed:%s:%s', j.game_id, j.room_kind) END)
                AND NOT ((d.game_id, d.room_kind) IS NOT DISTINCT FROM (j.game_id, j.room_kind) AND x.idempotency_key LIKE format('banca:b:%s:%%', s.id)))
         ORDER BY 1, x.id
         LIMIT $1
        """;

    private const string JackpotSeedSqlBeforeV605 = """
        SELECT a.owner_id,
               format('Bắn Cá jackpot of game %s room %s holds %s, under its seed %s', j.game_id, j.room_kind, a.balance, j.seed),
               count(*) OVER ()
          FROM game.banca_jackpot AS j
          JOIN ledger.account AS a ON a.kind = 40 AND a.owner_id = (j.game_id::bigint * 1000000000 + j.room_kind)
         WHERE a.balance < j.seed AND a.entry_seq > 0
         ORDER BY 1
         LIMIT $1
        """;
}
