using System.Globalization;
using Games.BanCa;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// V591 (step B2b) on what it finds and what it leaves: Bắn Cá's rows as B2a's hosts and V590's admin wrote them — a session of each
/// version that popped its dragon's jackpot, Thiềm Thừ's return, virtual board and guests set, its orders pending and cancelled — are the
/// same rows after it (CLAUDE.md §4: a migration tried on an empty template proves nothing). After it a pop names its version or is
/// refused (V590's DEFAULT 400 is gone), the guests' switch has no id, and the admin's thirteen functions take the version first under
/// the same owner, definer and grants — none left under its old signature, none naming 400; a lever on a room the version lacks is
/// refused by name. B2a's store reads and writes as before.
/// </summary>
public sealed class BanCaAdminVersionsMigrationTests(PostgresFixture fixture)
{
    private const string V590 = "20261214060000_BanCaHaiThan";

    /// <summary>Its end: V600 refuses a 2400 desk, which this test seeds (BanCaHaiThanLevelsMigrationTests).</summary>
    private const string V591 = "20261214061000_BanCaAdminVersions";

    private const short ThiemThu = BanCaVersions.ThiemThuGameId;

    private const short HaiThan = BanCaVersions.HaiThanGameId;

    /// <summary>The tables of Bắn Cá's rooms and levers, the column each one's rows are listed by, and the column V591 drops (none but one).</summary>
    private static readonly (string Table, string Order, string Dropped)[] Tables =
    [
        ("banca_room", "game_id, t.room_kind", "-"),
        ("banca_jackpot", "game_id, t.room_kind", "-"),
        ("banca_virtual_board", "game_id, t.room_kind", "-"),
        ("banca_bot_settings", "game_id", "id"),
        ("banca_pop_order", "id", "-"),
        ("banca_pop", "id", "-"),
        ("banca_desk", "id", "-"),
        ("banca_session", "id", "-"),
    ];

    /// <summary>The admin's functions of V346–V349, which V591 gives the version.</summary>
    private static readonly string[] AdminFunctions =
    [
        "admin_banca_bots", "admin_banca_virtual_board", "admin_cancel_banca_pop", "admin_order_banca_pop", "admin_set_banca_bots",
        "admin_set_banca_rtp", "admin_set_banca_virtual_board", "banca_admin_board", "banca_admin_day", "banca_admin_players",
        "banca_admin_session", "banca_admin_sessions", "banca_admin_stats",
    ];

    /// <summary>The tables V590 keys by game, as a function's source names them (PostgreSQL's regular expressions).</summary>
    private const string RoomKeyed = @"banca_(room|jackpot|virtual_board|bot_settings|pop_order|pop|pop_kept)\M";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rows_before_V591_are_the_same_after_it_and_the_admins_functions_take_the_version_under_the_same_rights()
    {
        var before = new Dictionary<string, string>();
        string? rightsBefore = null;
        string? grantsBefore = null;
        long thiemThuPlayer = 0;
        await fixture.MigrateThroughWithStoresAsync(
            V590,
            async db =>
            {
                // B2a's hosts: a session of each version pops its dragon's jackpot.
                var world = await BanCaWorld.CreateAsync(db, Ct);
                Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(HaiThan, open: true, "the tests", "open for the tests", Ct));
                thiemThuPlayer = (await BanCaHaiThanTests.DragonPopAsync(world, ThiemThu)).Player.Id;
                await BanCaHaiThanTests.DragonPopAsync(world, HaiThan);

                // V590's admin, 400 pinned: Thiềm Thừ's levers.
                await db.ScalarAsync<object>(string.Create(CultureInfo.InvariantCulture,
                    $"""
                    SELECT game.admin_set_banca_rtp(3::smallint, 9500);
                    SELECT game.admin_set_banca_virtual_board(4::smallint, false, 'before V591');
                    SELECT game.admin_set_banca_bots(false, 2::smallint, 'before V591');
                    SELECT game.admin_order_banca_pop(4::smallint, {thiemThuPlayer}, 'before V591', 'cancelled');
                    SELECT game.admin_cancel_banca_pop(4::smallint);
                    SELECT game.admin_order_banca_pop(3::smallint, {thiemThuPlayer}, 'before V591', 'pending')
                    """));
                Assert.Equal("400:3:1|400:4:3|pops:400,2400", await db.ScalarAsync<string>(
                    """
                    SELECT (SELECT string_agg(game_id || ':' || room_kind || ':' || status, '|' ORDER BY game_id, room_kind) FROM game.banca_pop_order)
                           || '|pops:' || (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.banca_pop)
                    """));
                Assert.Equal("400", await DefaultOfPopsGameAsync(db));

                foreach (var (table, order, dropped) in Tables)
                {
                    before[table] = await RowsAsync(db, table, order, dropped);
                }

                rightsBefore = await RightsAsync(db);
                grantsBefore = await TableGrantsAsync(db);
            },
            async db =>
            {
                // Every row it found: the same — but the guests' switch's id, which it dropped.
                foreach (var (table, order, dropped) in Tables)
                {
                    Assert.True(before[table].Length > 2, $"{table}: no rows seeded before V591");
                    Assert.Equal(before[table], await RowsAsync(db, table, order, dropped));
                }

                // What V590 kept for its window: gone. A pop names its version or is refused.
                Assert.Equal("none", await DefaultOfPopsGameAsync(db));
                Assert.Equal(0L, await db.ScalarAsync<long>(
                    """
                    SELECT (SELECT count(*) FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'banca_bot_settings' AND column_name = 'id')
                           + (SELECT count(*) FROM pg_constraint WHERE conname = 'ck_banca_bot_settings_one')
                    """));
                var unnamed = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<object>(
                    """
                    INSERT INTO game.banca_pop (room_kind, desk_id, session_id, bullet_id, bet, seq, boss_fish_id, cause, amount, reseed)
                    SELECT p.room_kind, p.desk_id, p.session_id, p.bullet_id, p.bet, p.seq + 100, p.boss_fish_id, p.cause, p.amount, p.reseed
                      FROM game.banca_pop AS p ORDER BY p.id LIMIT 1
                    """));
                Assert.Equal((PostgresErrorCodes.NotNullViolation, "game_id"), (unnamed.SqlState, unnamed.ColumnName));

                // The admin's functions: each takes the version first, under the same owner, definer and grants; none left under its old
                // signature. No other function reads a room-keyed table but them and the compaction; each of them reads the version
                // from p_game, names no 400 and filters by no game id of its own.
                Assert.Equal(WithTheVersionFirst(rightsBefore!), await RightsAsync(db));
                Assert.Equal(grantsBefore, await TableGrantsAsync(db));
                Assert.Equal(
                    string.Join(',', AdminFunctions.Select(name => $"game.{name}").Append("ledger.compact_rounds").Order(StringComparer.Ordinal)),
                    await db.ScalarAsync<string>(
                        $"""
                        SELECT string_agg(n.nspname || '.' || p.proname, ',' ORDER BY n.nspname || '.' || p.proname COLLATE "C")
                          FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
                         WHERE p.prosrc ~ '{RoomKeyed}'
                        """));
                Assert.Equal(VersionedExpected, await VersionedAsync(db));

                // As the admin connects: Hải Thần's own order; a room it lacks refused by name; the runtime may not call them.
                await using (var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString)))
                {
                    await using (var order = backoffice.CreateCommand(string.Create(CultureInfo.InvariantCulture,
                        $"SELECT game.admin_order_banca_pop({HaiThan}::smallint, 3::smallint, {thiemThuPlayer}, 'after V591', NULL)")))
                    {
                        Assert.IsType<long>(await order.ExecuteScalarAsync(Ct));
                    }

                    await using var lacking = backoffice.CreateCommand($"SELECT game.admin_order_banca_pop({HaiThan}::smallint, 4::smallint, 1, 'after V591', NULL)");
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => lacking.ExecuteScalarAsync(Ct));
                    Assert.Equal((PostgresErrorCodes.NoDataFound, "banca_room_of_game"), (refused.SqlState, refused.ConstraintName));
                }

                await using (var runtime = db.App.CreateCommand($"SELECT game.admin_set_banca_rtp({ThiemThu}::smallint, 3::smallint, 9000)"))
                {
                    Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => runtime.ExecuteScalarAsync(Ct))).SqlState);
                }

                // B2a's store: the levers and guests of each version as the admin left them, and a pop of each version still writes.
                var world = await BanCaWorld.CreateAsync(db, Ct);
                Assert.Equal(
                    (9_500, thiemThuPlayer, new BanCaBotSettings(false, 2), new BanCaBotSettings(true, 3)),
                    ((await world.Store.ReadLeversAsync(ThiemThu, RoomKind.Dragon, Ct)).Rules.RtpBasisPoints,
                     (await world.Store.ReadLeversAsync(ThiemThu, RoomKind.Dragon, Ct)).PopOrder?.PlayerId ?? 0,
                     await world.Store.ReadBotSettingsAsync(ThiemThu, Ct),
                     await world.Store.ReadBotSettingsAsync(HaiThan, Ct)));
                Assert.Equal(thiemThuPlayer, (await world.Store.ReadLeversAsync(HaiThan, RoomKind.Dragon, Ct)).PopOrder?.PlayerId);
                foreach (var gameId in BanCaVersions.All)
                {
                    await BanCaHaiThanTests.DragonPopAsync(world, gameId);
                }

                Assert.Equal("400:2|2400:2", await db.ScalarAsync<string>(
                    "SELECT string_agg(game_id || ':' || n, '|' ORDER BY game_id) FROM (SELECT game_id, count(*) AS n FROM game.banca_pop GROUP BY game_id) AS p"));
                var report = await LedgerInvariants.CheckAsync(db, Ct);
                Assert.True(report.Accounts > 0);
                Assert.Empty(report.Violations);
            },
            end: V591);
    }

    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>The DEFAULT of game.banca_pop.game_id, or "none".</summary>
    /// <summary>
    /// Each admin's function: it reads the version from p_game (a whole word: LIKE's _ would take p.game_id for it), it names 400, it
    /// filters a game_id by a number of its own.
    /// </summary>
    private static string VersionedExpected => string.Join(',', AdminFunctions.Select(name => $"game.{name}:true:false:false").Order(StringComparer.Ordinal));

    private static Task<string> VersionedAsync(TestDatabase db) => db.ScalarAsync<string>(
        $"""
        SELECT string_agg(n.nspname || '.' || p.proname || ':' || (p.prosrc ~ '\mp_game\M') || ':' || (p.prosrc ~ '\m400\M')
                          || ':' || (p.prosrc ~* 'game_id\s*(=|<>|!=|IN\s*\()\s*\(?\s*[0-9]'),
                          ',' ORDER BY n.nspname || '.' || p.proname COLLATE "C")
          FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
         WHERE n.nspname = 'game' AND p.proname = ANY (ARRAY['{string.Join("','", AdminFunctions)}'])
        """);

    private static Task<string> DefaultOfPopsGameAsync(TestDatabase db) => db.ScalarAsync<string>(
        "SELECT coalesce(column_default, 'none') FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'banca_pop' AND column_name = 'game_id'");

    /// <summary>A table's rows, but for the column V591 drops, in a fixed order.</summary>
    private static Task<string> RowsAsync(TestDatabase db, string table, string order, string dropped) => db.ScalarAsync<string>(
        $"SELECT coalesce(string_agg((to_jsonb(t) - '{dropped}')::text, '|' ORDER BY t.{order}), '') FROM game.{table} AS t");

    /// <summary>The admin's functions, one a line: name, owner, security, grants, then the signature in parentheses.</summary>
    private static Task<string> RightsAsync(TestDatabase db) => db.ScalarAsync<string>(
        $"""
        SELECT string_agg(p.proname || ':' || p.proowner::regrole || ':' || p.prosecdef || ':' || coalesce(p.proacl::text, '') || ':(' || pg_get_function_identity_arguments(p.oid) || ')',
                          E'\n' ORDER BY p.proname COLLATE "C", pg_get_function_identity_arguments(p.oid) COLLATE "C")
          FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
         WHERE n.nspname = 'game' AND p.proname = ANY (ARRAY['{string.Join("','", AdminFunctions)}'])
        """);

    /// <summary>The Bắn Cá tables' grants.</summary>
    private static Task<string> TableGrantsAsync(TestDatabase db) => db.ScalarAsync<string>(
        """
        SELECT string_agg(g.grantee || ':' || g.table_name || ':' || g.privilege_type, ',' ORDER BY g.grantee, g.table_name, g.privilege_type)
          FROM information_schema.role_table_grants AS g
         WHERE g.table_schema = 'game' AND g.table_name LIKE 'banca%'
        """);

    /// <summary>The rights before V591 as they must be after it: each signature with <c>p_game smallint</c> first, all else the same.</summary>
    private static string WithTheVersionFirst(string rights) => string.Join(
        '\n',
        rights.Split('\n').Select(line =>
        {
            var at = line.LastIndexOf(":(", StringComparison.Ordinal);
            var arguments = line[(at + 2)..^1];
            return $"{line[..at]}:(p_game smallint{(arguments.Length == 0 ? string.Empty : ", " + arguments)})";
        }));
}
