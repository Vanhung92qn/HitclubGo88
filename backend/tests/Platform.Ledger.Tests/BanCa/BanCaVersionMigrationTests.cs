using System.Globalization;
using Games.BanCa;
using Npgsql;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// V590 (step B2a) on what it finds and what it leaves: Thiềm Thừ's (400) rows of every state before it — desks open and closed, sessions
/// open and closed, pops with and without an operator's order, orders pending, taken and cancelled, the operator's return, virtual board
/// and guests changed — are the same rows after it, now of game 400; each Hải Thần (2400) row is a copy of 400's in every column a host
/// reads, its marks of who changed it and when the migration's (CLAUDE.md §4: a migration tried on an empty template proves nothing).
/// The admin's functions it replaces each pin 400 and filter by no other version, keep their rights, and nothing else reads a room-keyed
/// table but them and the compaction; its ledger.compact_rounds is V581's but for one edit. What V590 leaves is read on a database
/// migrated through V590 alone: V591 (step B2b) gives the admin's functions the version and drops what V590 kept for its window
/// (BanCaAdminVersionsMigrationTests).
/// </summary>
public sealed class BanCaVersionMigrationTests(PostgresFixture fixture)
{
    /// <summary>The last migration before V590.</summary>
    private const string BeforeV590 = "20261214055000_PhomRisingEats";

    private const string V581 = "20261214053000_TaiXiuMd5";

    private const string V590 = "20261214060000_BanCaHaiThan";

    /// <summary>Where Hải Thần's rows are still Thiềm Thừ's copies: V600 gives it its own levels and seed.</summary>
    private const string V591 = "20261214061000_BanCaAdminVersions";

    /// <summary>The tables V590 keys by game, with the order their rows are listed in.</summary>
    private static readonly (string Table, string Order)[] Tables =
    [
        ("banca_room", "room_kind"),
        ("banca_jackpot", "room_kind"),
        ("banca_virtual_board", "room_kind"),
        ("banca_bot_settings", "id"),
        ("banca_pop_order", "id"),
        ("banca_pop", "id"),
        ("banca_desk", "id"),
        ("banca_session", "id"),
    ];

    /// <summary>The admin's functions of V346–V349, which V590 replaces with 400 pinned.</summary>
    private static readonly string[] AdminFunctions =
    [
        "admin_banca_bots", "admin_banca_virtual_board", "admin_cancel_banca_pop", "admin_order_banca_pop", "admin_set_banca_bots",
        "admin_set_banca_rtp", "admin_set_banca_virtual_board", "banca_admin_board", "banca_admin_day", "banca_admin_players",
        "banca_admin_session", "banca_admin_sessions", "banca_admin_stats",
    ];

    /// <summary>
    /// The forms of V590's pin on 400 in the admin's functions (PostgreSQL's regular expressions): a filter on a game_id column, the
    /// version of a row an order or a virtual board's write inserts, and 400's jackpot owner (BanCaGame.JackpotOwnerOf).
    /// </summary>
    private const string Pin = @"(\w+\.)?game_id = 400\M|VALUES \(400, |SELECT 400, |\m400000000000 \+ ";

    /// <summary>The tables V590 keys by game, as a function's source names them.</summary>
    private const string RoomKeyed = @"banca_(room|jackpot|virtual_board|bot_settings|pop_order|pop|pop_kept)\M";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rows_of_every_state_before_V590_are_400_s_after_it_and_2400_s_copies_read_the_operators_last_word()
    {
        var before = new Dictionary<string, string>();
        string? rightsBefore = null;
        long first = 0;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV590,
            async db =>
            {
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'banca_room' AND column_name = 'game_id'"));
                var players = new TaiXiuWorld(db);
                first = (await players.PlayerAsync(1_000_000, Ct)).Id;
                var second = (await players.PlayerAsync(1_000_000, Ct)).Id;
                await SeedBeforeAsync(db, first, second);
                foreach (var (table, order) in Tables)
                {
                    before[table] = await RowsAsync(db, table, order, "true");
                }

                rightsBefore = await RightsAsync(db);
            },
            async db =>
            {
                // Every row it found: the same, of game 400 — none lost, none of another game.
                foreach (var (table, order) in Tables)
                {
                    Assert.True(before[table].Length > 2, $"{table}: no rows seeded before V590");
                    Assert.Equal(before[table], await RowsAsync(db, table, order, "t.game_id = 400"));
                }

                Assert.Equal(
                    "banca_desk:3:0|banca_pop:2:0|banca_pop_order:4:0|banca_session:2:0",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(x, '|' ORDER BY x) FROM (
                            SELECT 'banca_desk:' || count(*) || ':' || count(*) FILTER (WHERE game_id <> 400) AS x FROM game.banca_desk
                            UNION ALL SELECT 'banca_pop:' || count(*) || ':' || count(*) FILTER (WHERE game_id <> 400) FROM game.banca_pop
                            UNION ALL SELECT 'banca_pop_order:' || count(*) || ':' || count(*) FILTER (WHERE game_id <> 400) FROM game.banca_pop_order
                            UNION ALL SELECT 'banca_session:' || count(*) || ':' || count(*) FILTER (WHERE game_id <> 400) FROM game.banca_session) AS t
                        """));

                // 2400's rows: copies of 400's as the operator last set them, not of V340's values; who changed them, the migration.
                Assert.Equal(TwinsExpected, await TwinsAsync(db));
                Assert.Equal(MarksExpected, await MarksAsync(db));
                Assert.Equal(
                    "1:9400,3:9500|3:false:migration V590|false:2:null",
                    await db.ScalarAsync<string>(
                        """
                        SELECT (SELECT string_agg(room_kind || ':' || rtp_bp, ',' ORDER BY room_kind) FROM game.banca_room WHERE game_id = 2400)
                               || '|' || (SELECT string_agg(room_kind || ':' || enabled || ':' || changed_by, ',') FROM game.banca_virtual_board WHERE game_id = 2400)
                               || '|' || (SELECT enabled || ':' || most_per_desk || ':' || coalesce(id::text, 'null') FROM game.banca_bot_settings WHERE game_id = 2400)
                        """));

                // The taken order still names its pop, now by game and room too; the pending one still holds its room's one place.
                Assert.Equal(1L, await db.ScalarAsync<long>(
                    """
                    SELECT count(*) FROM game.banca_pop AS p
                      JOIN game.banca_pop_order AS o ON (o.id, o.game_id, o.room_kind) = (p.pop_order, p.game_id, p.room_kind)
                     WHERE o.status = 2 AND o.session_id = p.session_id
                    """));
                Assert.IsType<DBNull>(await db.ScalarAsync<object>(string.Create(CultureInfo.InvariantCulture, $"SELECT game.admin_order_banca_pop(3::smallint, {first}, 'after V590', NULL)")));

                // The window's reads of the hosts before B2a: the guests' switch by id, one row; a pop written without a game is 400's.
                await using (var command = db.App.CreateCommand("SELECT count(*) FROM game.banca_bot_settings WHERE id = 1"))
                {
                    Assert.Equal(1L, (long)(await command.ExecuteScalarAsync(Ct))!);
                }

                Assert.Equal("400", await db.ScalarAsync<string>(
                    "SELECT column_default FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'banca_pop' AND column_name = 'game_id'"));

                // The store reads each version's own.
                var world = await BanCaWorld.CreateAsync(db, Ct);
                foreach (var gameId in BanCaVersions.All)
                {
                    Assert.Equal("1:9400,3:9500", string.Join(',', (await world.Store.ReadRoomsAsync(gameId, Ct)).Where(room => room.Kind != RoomKind.Frog).Select(room => $"{(short)room.Kind}:{room.RtpBasisPoints}")));
                }

                // The admin's functions: the same rights; no other function reads a room-keyed table but them and the compaction; each
                // of them pins 400, and with its pins taken out names no 400 and filters by no other game.
                Assert.Equal(rightsBefore, await RightsAsync(db));
                Assert.Equal(
                    string.Join(',', AdminFunctions.Select(name => $"game.{name}").Append("ledger.compact_rounds").Order(StringComparer.Ordinal)),
                    await db.ScalarAsync<string>(
                        $"""
                        SELECT string_agg(n.nspname || '.' || p.proname, ',' ORDER BY n.nspname || '.' || p.proname COLLATE "C")
                          FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
                         WHERE p.prosrc ~ '{RoomKeyed}'
                        """));
                Assert.Equal(PinnedExpected, await PinnedAsync(db));

                // The pin check sees what it must refuse (CLAUDE.md §4) — read here, on V590's functions, as V591 replaces them: a
                // function with no pin, one that names 400 outside a pin, and one that filters by another game beside its pin (2400: no
                // stray 400 in it) are each read as such.
                await db.ScalarAsync<object>(
                    """
                    CREATE OR REPLACE FUNCTION game.admin_set_banca_rtp(p_room smallint, p_rtp_bp integer) RETURNS integer LANGUAGE sql SECURITY DEFINER
                        SET search_path = pg_catalog, pg_temp
                    AS $$ UPDATE game.banca_room SET rtp_bp = p_rtp_bp WHERE room_kind = p_room RETURNING rtp_bp; $$;
                    CREATE OR REPLACE FUNCTION game.admin_cancel_banca_pop(p_room smallint) RETURNS bigint LANGUAGE sql SECURITY DEFINER
                        SET search_path = pg_catalog, pg_temp
                    AS $$ UPDATE game.banca_pop_order SET status = 3, done_at = clock_timestamp() WHERE game_id = 400 AND room_kind = p_room AND status = 1 AND id > 400 RETURNING id; $$;
                    CREATE OR REPLACE FUNCTION game.admin_banca_bots() RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER
                        SET search_path = pg_catalog, pg_temp
                    AS $$ SELECT jsonb_build_object('enabled', b.enabled) FROM game.banca_bot_settings AS b WHERE b.game_id = 400 OR b.game_id = 2400 LIMIT 1; $$
                    """);
                var broken = PinnedExpected
                    .Replace("game.admin_set_banca_rtp:true:false:false", "game.admin_set_banca_rtp:false:false:false", StringComparison.Ordinal)
                    .Replace("game.admin_cancel_banca_pop:true:false:false", "game.admin_cancel_banca_pop:true:true:false", StringComparison.Ordinal)
                    .Replace("game.admin_banca_bots:true:false:false", "game.admin_banca_bots:true:false:true", StringComparison.Ordinal);
                Assert.NotEqual(PinnedExpected, broken);
                Assert.Equal(broken, await PinnedAsync(db));
            },
            end: V590);
    }

    /// <summary>
    /// Each Hải Thần row V590 writes is Thiềm Thừ's in every column a host reads, on a database of every migration up to V591: rooms 1 and
    /// 3, room 3's jackpot, its virtual board, the guests' switch (whose id, which only 400's kept for the hosts before B2a, V591 dropped).
    /// Who changed it and when: the migration, as its game switch's row says (the review of V590). V600 then gives Hải Thần its own
    /// levels and seed (BanCaHaiThanLevelsMigrationTests).
    /// </summary>
    [Fact]
    public Task Each_Hai_Than_row_is_Thiem_Thu_s_but_for_the_game() =>
        fixture.MigrateThroughWithStoresAsync(
            V591,
            _ => Task.CompletedTask,
            async db =>
            {
                Assert.Equal(TwinsExpected, await TwinsAsync(db));
                Assert.Equal(MarksExpected, await MarksAsync(db));
            },
            end: V591);

    /// <summary>
    /// V590 redefines ledger.compact_rounds as V581 does but for ONE edit: a kept pop carries its version (game.banca_pop_kept.game_id).
    /// Every migration is read in the order EF applies them.
    /// </summary>
    [Fact]
    public void The_compaction_function_is_V581_s_but_for_the_kept_pops_version()
    {
        var definitions = KeptJackpotPopTests.CompactRoundsDefinitions();
        var at = definitions.FindIndex(d => d.Id == V590);
        Assert.True(at > 0);
        Assert.Equal(V581, definitions[at - 1].Id);

        var expected = KeptJackpotPopTests.FunctionOf(definitions[at - 1].Sql, KeptJackpotPopTests.CompactRoundsDefinition);
        const string Old =
            "        INSERT INTO game.banca_pop_kept (pop_id, room_kind, session_id, player_id, bet, cause, amount, popped_at, batch_id)\n" +
            "        SELECT p.id, p.room_kind, p.session_id, s.player_id, p.bet, p.cause, p.amount, p.popped_at, batch\n";
        const string New =
            "        INSERT INTO game.banca_pop_kept (pop_id, game_id, room_kind, session_id, player_id, bet, cause, amount, popped_at, batch_id)\n" +
            "        SELECT p.id, p.game_id, p.room_kind, p.session_id, s.player_id, p.bet, p.cause, p.amount, p.popped_at, batch\n";
        Assert.Equal(1, expected.Split(Old).Length - 1);
        expected = expected.Replace(Old, New, StringComparison.Ordinal);

        var actual = KeptJackpotPopTests.FunctionOf(definitions[at].Sql, KeptJackpotPopTests.CompactRoundsDefinition);
        var from = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).FirstOrDefault(i => expected[i] != actual[i], Math.Min(expected.Length, actual.Length));
        Assert.True(
            expected == actual,
            $"V590's ledger.compact_rounds differs from V581's but for the kept pops' version, from character {from}: " +
            $"\"{actual.Substring(from, Math.Min(80, actual.Length - from))}\" where V581 and the edit have \"{expected.Substring(from, Math.Min(80, expected.Length - from))}\". " +
            "Never edit V590 once production has it: a change to the function goes in a migration after it, and this test learns it.");
    }

    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>2400's copies of each table, and how many differ from 400's row of the same room — but for who changed it and when.</summary>
    private const string TwinsExpected = "banca_bot_settings:1:0|banca_jackpot:1:0|banca_room:2:0|banca_virtual_board:1:0";

    private static Task<string> TwinsAsync(TestDatabase db) => db.ScalarAsync<string>(
        $"""
        SELECT string_agg(x, '|' ORDER BY x) FROM (
            {Twins("banca_room", "AND t.room_kind = h.room_kind", "ARRAY['game_id', 'updated_at']")}
            UNION ALL {Twins("banca_jackpot", "AND t.room_kind = h.room_kind", "'game_id'")}
            UNION ALL {Twins("banca_virtual_board", "AND t.room_kind = h.room_kind", "ARRAY['game_id', 'changed_at', 'changed_by']")}
            UNION ALL {Twins("banca_bot_settings", string.Empty, "ARRAY['game_id', 'id', 'changed_at', 'changed_by']")}) AS twins
        """);

    /// <summary>2400's rows of each table that say who changed them and when, and how many of them say the migration, at its switch's time.</summary>
    private const string MarksExpected = "banca_bot_settings:1:1|banca_room:2:2|banca_virtual_board:1:1";

    private static Task<string> MarksAsync(TestDatabase db) => db.ScalarAsync<string>(
        """
        SELECT (SELECT 'banca_bot_settings:' || count(*) || ':' || count(*) FILTER (WHERE b.changed_at = s.changed_at AND b.changed_by = 'migration V590')
                  FROM game.banca_bot_settings AS b WHERE b.game_id = 2400)
               || '|' || (SELECT 'banca_room:' || count(*) || ':' || count(*) FILTER (WHERE r.updated_at = s.changed_at)
                  FROM game.banca_room AS r WHERE r.game_id = 2400)
               || '|' || (SELECT 'banca_virtual_board:' || count(*) || ':' || count(*) FILTER (WHERE v.changed_at = s.changed_at AND v.changed_by = 'migration V590')
                  FROM game.banca_virtual_board AS v WHERE v.game_id = 2400)
          FROM game.game_switch AS s
         WHERE s.game_id = 2400 AND s.changed_by = 'migration V590'
        """);

    /// <summary>Each admin's function: it pins 400, it names 400 outside a pin, it filters by a game outside a pin.</summary>
    private static string PinnedExpected => string.Join(',', AdminFunctions.Select(name => $"game.{name}:true:false:false").Order(StringComparer.Ordinal));

    private static Task<string> PinnedAsync(TestDatabase db) => db.ScalarAsync<string>(
        $"""
        SELECT string_agg(f.name || ':' || (f.source ~ '{Pin}') || ':' || (f.bare ~ '\m400') || ':' || (f.bare ~* 'game_id\s*(=|<>|!=|IN\M|IS\M)'),
                          ',' ORDER BY f.name COLLATE "C")
          FROM (SELECT n.nspname || '.' || p.proname AS name, p.prosrc AS source, regexp_replace(p.prosrc, '{Pin}', '', 'g') AS bare
                  FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
                 WHERE n.nspname = 'game' AND p.proname = ANY (ARRAY['{string.Join("','", AdminFunctions)}'])) AS f
        """);

    private static string Twins(string table, string sameRoom, string ignored) =>
        $"""
        SELECT '{table}:' || count(*) || ':' || count(*) FILTER (WHERE t.game_id IS NULL OR (to_jsonb(h) - {ignored}) IS DISTINCT FROM (to_jsonb(t) - {ignored})) AS x
          FROM game.{table} AS h LEFT JOIN game.{table} AS t ON t.game_id = 400 {sameRoom}
         WHERE h.game_id = 2400
        """;

    /// <summary>A table's rows but for their game, in a fixed order.</summary>
    private static Task<string> RowsAsync(TestDatabase db, string table, string order, string where) => db.ScalarAsync<string>(
        $"SELECT coalesce(string_agg((to_jsonb(t) - 'game_id')::text, '|' ORDER BY t.{order}), '') FROM game.{table} AS t WHERE {where}");

    /// <summary>The admin's functions' owner, security, signature and grants; the Bắn Cá tables' grants.</summary>
    private static Task<string> RightsAsync(TestDatabase db) => db.ScalarAsync<string>(
        $"""
        SELECT (SELECT string_agg(p.proname || '(' || pg_get_function_identity_arguments(p.oid) || '):' || p.proowner::regrole || ':' || p.prosecdef || ':' || coalesce(p.proacl::text, ''), ',' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
                 WHERE n.nspname = 'game' AND p.proname = ANY (ARRAY['{string.Join("','", AdminFunctions)}']))
               || '|' ||
               (SELECT string_agg(g.grantee || ':' || g.table_name || ':' || g.privilege_type, ',' ORDER BY g.grantee, g.table_name, g.privilege_type)
                  FROM information_schema.role_table_grants AS g
                 WHERE g.table_schema = 'game' AND g.table_name LIKE 'banca%')
        """);

    /// <summary>
    /// Thiềm Thừ's rows as production holds them before V590, written as its hosts and its admin page wrote them: the admin's functions
    /// change the return, the virtual board, the guests and the orders; desks, sessions, bullets and pops are the rows the store wrote
    /// (their ledger side is not this test's: V590 touches no account).
    /// </summary>
    private static async Task SeedBeforeAsync(TestDatabase db, long first, long second)
    {
        await db.ScalarAsync<object>(string.Create(CultureInfo.InvariantCulture,
            $"""
            SELECT game.admin_set_banca_rtp(1::smallint, 9400);
            SELECT game.admin_set_banca_rtp(3::smallint, 9500);
            SELECT game.admin_set_banca_virtual_board(3::smallint, false, 'before V590');
            SELECT game.admin_set_banca_bots(false, 2::smallint, 'before V590');
            SELECT game.admin_order_banca_pop(3::smallint, {first}, 'before V590', 'cancelled');
            SELECT game.admin_cancel_banca_pop(3::smallint)
            """));
        var taken = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
            $"SELECT game.admin_order_banca_pop(3::smallint, {first}, 'before V590', 'taken')"));
        await db.ScalarAsync<object>(string.Create(CultureInfo.InvariantCulture,
            $"""
            INSERT INTO game.banca_desk (id, game_id, room_kind, seed, world_started_at, opened_at, closed_at) VALUES
                (9001, 400, 1, 11, clock_timestamp() - interval '2 hours', clock_timestamp() - interval '1 hour', NULL),
                (9003, 400, 3, 33, clock_timestamp() - interval '2 hours', clock_timestamp() - interval '1 hour', NULL),
                (9004, 400, 4, 44, clock_timestamp() - interval '3 hours', clock_timestamp() - interval '3 hours', clock_timestamp() - interval '1 hour');
            INSERT INTO game.banca_session (id, game_id, player_id, login_id, desk_id, seat, ticket_hash, status, batch_seq, buy_in, cashed_out, held_until, business_day, opened_at, closed_at) VALUES
                (9101, 400, {first}, 1, 9003, 0, sha256('open'::bytea), 1, 1, 100000, NULL, clock_timestamp() + interval '1 minute', DATE '2026-12-14', clock_timestamp() - interval '1 hour', NULL),
                (9102, 400, {second}, 2, 9004, 1, sha256('closed'::bytea), 2, 1, 100000, 100000, clock_timestamp() - interval '1 hour', DATE '2026-12-14', clock_timestamp() - interval '2 hours', clock_timestamp() - interval '1 hour');
            INSERT INTO game.banca_bullet (session_id, bullet_id, bet, fired_seq) VALUES (9101, 1, 1000, 1), (9102, 1, 1000, 1);
            INSERT INTO game.banca_pop (room_kind, desk_id, session_id, bullet_id, bet, seq, boss_fish_id, cause, amount, reseed, pop_order) VALUES
                (3, 9003, 9101, 1, 1000, 1, 77, 1, 60000000, 50000000, {taken}),
                (4, 9004, 9102, 1, 1000, 1, 88, 2, 70000000, 50000000, NULL);
            UPDATE game.banca_pop_order SET status = 2, session_id = 9101, done_at = clock_timestamp() WHERE id = {taken};
            SELECT game.admin_order_banca_pop(3::smallint, {second}, 'before V590', 'pending');
            SELECT game.admin_order_banca_pop(4::smallint, {second}, 'before V590', NULL)
            """));
        Assert.Equal("1:2,2:1,3:1", await db.ScalarAsync<string>(
            "SELECT string_agg(status || ':' || n, ',' ORDER BY status) FROM (SELECT status, count(*) AS n FROM game.banca_pop_order GROUP BY status) AS s"));
    }
}
