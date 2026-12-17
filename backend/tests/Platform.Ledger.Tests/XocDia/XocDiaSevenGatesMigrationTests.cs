using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// V585 and V609 (Xóc Đĩa SevenGates, 2009: docs/cong/go88/HOP-DONG-XOC-DIA.md §18 H2) on a database that already holds Xóc Đĩa rows, as
/// production does: a template the fixture clones holds none, so a migration that only passes there proves nothing (CLAUDE.md §4). V585
/// brings 2009's lease row and its switch in, closed, and widens the two room CHECKs NOT VALID (no scan under its lock); V609 validates
/// them in a transaction of its own. Rounds of Tứ Linh (14) and of the classic game (9) in every status, and a chat line of each, are
/// written before them and are all there, unchanged, after; the two CHECKs are valid; 2009's six tables are admitted, its seventh room
/// is not, nor a gid beside it. And V609 truly reads the rows: one it would refuse, slipped in under V585's NOT VALID check, stops it.
/// </summary>
public sealed class XocDiaSevenGatesMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V585 on main when it was written (V607, Xì Tố UncappedThreeStreets).</summary>
    private const string BeforeV585 = "20261215108000_XiToUncappedThreeStreets";

    /// <summary>V585 itself: the CHECKs widened NOT VALID, V609 still to come.</summary>
    private const string V585 = "20261215110000_XocDiaSevenGates";

    /// <summary>
    /// V609, the end of the first test: the live rounds of 14 and 9 it holds would stop V735, which takes those games' switches.
    /// </summary>
    private const string V609 = "20261215111000_XocDiaSevenGatesValidate";

    private const string CheckViolation = "23514";

    /// <summary>The two CHECKs, as "name=valid" joined by ',' in the names' order.</summary>
    private const string Validated =
        """
        SELECT string_agg(conname || '=' || convalidated, ',' ORDER BY conname)
          FROM pg_constraint
         WHERE connamespace = 'game'::regnamespace AND conname IN ('ck_xocdia_chat_room', 'ck_xocdia_round_room')
        """;

    /// <summary>Every round and chat line of the family, one text per row, in a fixed order: what V585 must leave as it was.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'round ' || r::text AS line FROM game.xocdia_round AS r
            UNION ALL SELECT 'chat ' || c::text FROM game.xocdia_chat AS c) AS all_rows
        """;

    /// <summary>The rounds of {values}, each (game, room, number, status) — its times, its freeze, its settlement or void as the status has them.</summary>
    private const string Round =
        """
        INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                       closed_at, settled_at, voided_at, coin1, coin2, coin3, coin4, result_key, md5)
        SELECT g.game_id, g.room, g.gn, g.status, 1000,
               t, t + interval '3 seconds', t + interval '23 seconds', t + interval '23.25 seconds', t + interval '23.5 seconds', t + interval '31 seconds',
               CASE WHEN g.status <> 1 THEN t + interval '23 seconds' END,
               CASE WHEN g.status = 3 THEN t + interval '23.5 seconds' END,
               CASE WHEN g.status = 4 THEN t + interval '24 seconds' END,
               0, 1, 0, 1, k, md5('0-1-0-1|' || k)
          FROM (VALUES {values}) AS g(game_id, room, gn, status),
               (SELECT now() - interval '1 hour' AS t, 'abcdefghij0123456789ABCDEFGHIJKL' AS k) AS fixed
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_rows_written_before_it_stay_and_2009s_six_tables_are_admitted_beside_them()
    {
        string? before = null;
        await fixture.MigrateThroughAsync(
            BeforeV585,
            async owner =>
            {
                // Each game's rounds in every status (1 open, 2 closed, 3 settled, 4 voided, 5 frozen to void), its last room among
                // them — one live round a room (uq_xocdia_round_live) —, and a chat line of each game in its last room.
                await ExecuteAsync(
                    owner,
                    Rounds("(14, 0, 1, 1), (14, 1, 2, 2), (14, 2, 3, 3), (14, 3, 4, 4), (14, 3, 5, 5), (9, 0, 1, 1), (9, 1, 2, 2), (9, 2, 3, 3), (9, 3, 4, 4), (9, 5, 5, 5)")
                    + """
                      ;
                      INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                      VALUES (1, 1, 'xdplayer01', 'xdplayershow01', repeat('h', 20), 'xdxyzab2', '1');
                      INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (14, 3, 1, 'a line of 14'), (9, 5, 1, 'a line of 9')
                      """);

                // It sees what it should: two games × five rounds, each status twice; two lines; and no row of 2009 anywhere.
                Assert.Equal(
                    "10,1=2 2=2 3=2 4=2 5=2,2,0,0",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT (SELECT count(*) FROM game.xocdia_round) || ','
                               || (SELECT string_agg(status || '=' || n, ' ' ORDER BY status)
                                     FROM (SELECT status, count(*) AS n FROM game.xocdia_round GROUP BY status) AS per_status) || ','
                               || (SELECT count(*) FROM game.xocdia_chat) || ','
                               || (SELECT count(*) FROM game.lease WHERE game_id = 2009) || ','
                               || (SELECT count(*) FROM game.game_switch WHERE game_id = 2009)
                        """));
                before = await ScalarAsync<string>(owner, Rows);
            },
            async owner =>
            {
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows));
                Assert.Equal("ck_xocdia_chat_room=true,ck_xocdia_round_room=true", await ScalarAsync<string>(owner, Validated));

                // 2009 comes in closed, with its one lease for the six tables.
                Assert.Equal(
                    "false,migration V585,1",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT s.open || ',' || s.changed_by || ',' || (SELECT count(*) FROM game.lease WHERE game_id = 2009)
                          FROM game.game_switch AS s WHERE s.game_id = 2009
                        """));

                // Its six tables take rounds and chat, as game 9's.
                await ExecuteAsync(
                    owner,
                    Rounds("(2009, 0, 1, 1), (2009, 1, 1, 1), (2009, 2, 1, 1), (2009, 3, 1, 1), (2009, 4, 1, 1), (2009, 5, 1, 1)")
                    + "; INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (2009, 0, 1, 'a line of 2009'), (2009, 5, 1, 'a line of 2009')");
                Assert.Equal(
                    "6,2",
                    await ScalarAsync<string>(
                        owner,
                        "SELECT (SELECT count(*) FROM game.xocdia_round WHERE game_id = 2009) || ',' || (SELECT count(*) FROM game.xocdia_chat WHERE game_id = 2009)"));

                // A seventh room is none of 2009's — nor of 9's —, and a gid beside it is no game of the family: each CHECK refuses
                // by name, each row a good one but for its room or its gid.
                foreach (var (statement, check) in new[]
                {
                    (Rounds("(2009, 6, 1, 1)"), "ck_xocdia_round_room"),
                    (Rounds("(9, 6, 1, 1)"), "ck_xocdia_round_room"),
                    (Rounds("(2010, 0, 1, 1)"), "ck_xocdia_round_room"),
                    ("INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (2009, 6, 1, 'a line')", "ck_xocdia_chat_room"),
                    ("INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (2010, 0, 1, 'a line')", "ck_xocdia_chat_room"),
                })
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, statement));
                    Assert.Equal((CheckViolation, check), (refused.SqlState, refused.ConstraintName));
                }
            },
            V609);
    }

    /// <summary>
    /// V609's VALIDATE reads every row: between V585 and V609 the NOT VALID checks hold each row written, but not the ones already there,
    /// so a row of a game no list admits — put there with the check off for a moment, as only such a row could be — stops V609 with the
    /// check's own violation. The control: at V585 the two checks are seen NOT valid, and a new row of that game is refused even so.
    /// </summary>
    [Fact]
    public async Task V609_reads_the_rows_V585_did_not_and_stops_on_one_its_check_refuses()
    {
        // The seeding throws the very violation V609 should (a 2009 round V585 failed to admit): the stop counts only once it is done.
        var seeded = false;
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughAsync(
            V585,
            async owner =>
            {
                Assert.Equal("ck_xocdia_chat_room=false,ck_xocdia_round_room=false", await ScalarAsync<string>(owner, Validated));
                await ExecuteAsync(
                    owner,
                    """
                    INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                    VALUES (1, 1, 'xdplayer01', 'xdplayershow01', repeat('h', 20), 'xdxyzab2', '1')
                    """);
                await ExecuteAsync(owner, Rounds("(2009, 5, 1, 1)"));
                var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, Rounds("(2010, 0, 1, 1)")));
                Assert.Equal((CheckViolation, "ck_xocdia_round_room"), (refused.SqlState, refused.ConstraintName));

                var definition = await ScalarAsync<string>(
                    owner, "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_xocdia_round_room'");
                await ExecuteAsync(
                    owner,
                    "ALTER TABLE game.xocdia_round DROP CONSTRAINT ck_xocdia_round_room; "
                    + Rounds("(2010, 0, 1, 1)")
                    + $"; ALTER TABLE game.xocdia_round ADD CONSTRAINT ck_xocdia_round_room {definition}");
                Assert.Equal("ck_xocdia_chat_room=false,ck_xocdia_round_room=false", await ScalarAsync<string>(owner, Validated));
                seeded = true;
            },
            _ => throw new InvalidOperationException("V609 went through a row its check refuses")));

        Assert.True(seeded, $"the seeding at V585 stopped, not V609: {stopped.MessageText}");
        Assert.Equal((CheckViolation, "ck_xocdia_round_room"), (stopped.SqlState, stopped.ConstraintName));
    }

    private static string Rounds(string values) => Round.Replace("{values}", values, StringComparison.Ordinal);

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
