using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// V800 and V801 (Xóc Đĩa 2009's house rooms Long, Hổ, Sư, Phụng: docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1) on a database that already
/// holds Xóc Đĩa rows, as production does — a template the fixture clones holds none, so a migration that only passes there proves
/// nothing (CLAUDE.md §4). V800 widens three room CHECKs NOT VALID — a round's, a chat line's, a set-cầu's — so 2009 has ten rooms;
/// V801 validates them in a transaction of its own. 2009's rounds in every status, its chat and its set-cầu in rooms 0..5, and rows
/// of 9 and 14, are written before them and are all there, unchanged, after; the three CHECKs are valid; 2009's rooms 6..9 take
/// rounds, chat and set-cầu, its eleventh room does not, nor 9's seventh. And V801 truly reads the rows: one it would refuse, slipped
/// in under V800's NOT VALID check, stops it.
/// </summary>
public sealed class XocDiaSevenGatesHouseRoomsMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V800 on main when it was written (V774, the jackpot pop rule game).</summary>
    private const string BeforeV800 = "20261224100000_JackpotPopRuleGame";

    /// <summary>V800 itself: the CHECKs widened NOT VALID, V801 still to come.</summary>
    private const string V800 = "20261225100000_XocDiaSevenGatesHouseRooms";

    private const string V801 = "20261225100100_XocDiaSevenGatesHouseRoomsValidate";

    private const string CheckViolation = "23514";

    /// <summary>The three CHECKs, as "name=valid" joined by ',' in the names' order.</summary>
    private const string Validated =
        """
        SELECT string_agg(conname || '=' || convalidated, ',' ORDER BY conname)
          FROM pg_constraint
         WHERE connamespace = 'game'::regnamespace AND conname IN ('ck_xocdia_chat_room', 'ck_xocdia_round_room', 'ck_xro_room')
        """;

    /// <summary>Every round, chat line and set-cầu of the family, one text per row, in a fixed order: what V800 must leave as it was.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'round ' || r::text AS line FROM game.xocdia_round AS r
            UNION ALL SELECT 'chat ' || c::text FROM game.xocdia_chat AS c
            UNION ALL SELECT 'override ' || o::text FROM game.xocdia_result_override AS o) AS all_rows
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
    public async Task The_rows_written_before_it_stay_and_2009s_four_house_rooms_are_admitted_beside_them()
    {
        string? before = null;
        await fixture.MigrateThroughAsync(
            BeforeV800,
            async owner =>
            {
                // 2009's rounds in every status (1 open, 2 closed, 3 settled, 4 voided, 5 frozen to void) over its six tables — one live
                // round a room (uq_xocdia_round_live) —, a settled round of 9 and of 14 in their last room; a chat line of each; 2009's
                // set-cầu pending, applied and cancelled, and one of 9.
                await ExecuteAsync(
                    owner,
                    Rounds("(2009, 0, 1, 1), (2009, 1, 1, 2), (2009, 2, 1, 3), (2009, 3, 1, 4), (2009, 4, 1, 5), (2009, 5, 1, 3), (2009, 5, 2, 3), (9, 5, 1, 3), (14, 3, 1, 3)")
                    + """
                      ;
                      INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                      VALUES (1, 1, 'xdplayer01', 'xdplayershow01', repeat('h', 20), 'xdxyzab2', '1');
                      INSERT INTO game.xocdia_chat (game_id, room, player_id, body)
                      VALUES (2009, 5, 1, 'a line of 2009'), (9, 5, 1, 'a line of 9'), (14, 3, 1, 'a line of 14');
                      INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, status, created_by, applied_round_id, applied_at)
                      VALUES (2009, 0, 1, 1, 0, 0, 1, 'admin:seven_gates', NULL, NULL),
                             (2009, 5, 0, 1, 0, 1, 2, 'admin:seven_gates', (SELECT min(id) FROM game.xocdia_round WHERE game_id = 2009 AND room = 5), now()),
                             (2009, 1, 1, 1, 1, 1, 3, 'admin:seven_gates', NULL, NULL),
                             (9, 5, 0, 0, 0, 0, 3, 'admin:classic', NULL, NULL)
                      """);

                // It sees what it should: nine rounds, every status among 2009's; three lines; four set-cầu; and no room past 5 anywhere.
                Assert.Equal(
                    "9,1=1 2=1 3=5 4=1 5=1,3,4,0",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT (SELECT count(*) FROM game.xocdia_round) || ','
                               || (SELECT string_agg(status || '=' || n, ' ' ORDER BY status)
                                     FROM (SELECT status, count(*) AS n FROM game.xocdia_round GROUP BY status) AS per_status) || ','
                               || (SELECT count(*) FROM game.xocdia_chat) || ','
                               || (SELECT count(*) FROM game.xocdia_result_override) || ','
                               || (SELECT count(*) FROM game.xocdia_round WHERE room > 5)
                        """));
                before = await ScalarAsync<string>(owner, Rows);
            },
            async owner =>
            {
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows));
                Assert.Equal("ck_xocdia_chat_room=true,ck_xocdia_round_room=true,ck_xro_room=true", await ScalarAsync<string>(owner, Validated));

                // Its four house rooms take rounds, chat and a set-cầu, as its tables do.
                await ExecuteAsync(
                    owner,
                    Rounds("(2009, 6, 1, 1), (2009, 7, 1, 1), (2009, 8, 1, 1), (2009, 9, 1, 1)")
                    + "; INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (2009, 6, 1, 'a line of Long'), (2009, 9, 1, 'a line of Phụng')"
                    + "; INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES (2009, 7, 1, 0, 0, 0, 'admin:seven_gates'), (2009, 9, 1, 1, 1, 1, 'admin:seven_gates')");
                Assert.Equal(
                    "4,2,2",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT (SELECT count(*) FROM game.xocdia_round WHERE game_id = 2009 AND room > 5) || ','
                               || (SELECT count(*) FROM game.xocdia_chat WHERE game_id = 2009 AND room > 5) || ','
                               || (SELECT count(*) FROM game.xocdia_result_override WHERE game_id = 2009 AND room > 5)
                        """));

                // An eleventh room is none of 2009's, a seventh none of 9's, and a gid beside them no game of the family: each CHECK
                // refuses by name, each row a good one but for its room or its gid.
                foreach (var (statement, check) in new[]
                {
                    (Rounds("(2009, 10, 1, 1)"), "ck_xocdia_round_room"),
                    (Rounds("(9, 6, 1, 1)"), "ck_xocdia_round_room"),
                    (Rounds("(2010, 0, 1, 1)"), "ck_xocdia_round_room"),
                    ("INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (2009, 10, 1, 'a line')", "ck_xocdia_chat_room"),
                    ("INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES (9, 6, 1, 'a line')", "ck_xocdia_chat_room"),
                    ("INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES (2009, 10, 0, 0, 0, 0, 'admin:seven_gates')", "ck_xro_room"),
                    ("INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES (9, 6, 0, 0, 0, 0, 'admin:classic')", "ck_xro_room"),
                })
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, statement));
                    Assert.Equal((CheckViolation, check), (refused.SqlState, refused.ConstraintName));
                }
            },
            V801);
    }

    /// <summary>
    /// V801's VALIDATE reads every row: between V800 and V801 the NOT VALID checks hold each row written, but not the ones already there,
    /// so a row of a room no list admits — put there with the check off for a moment, as only such a row could be — stops V801 with the
    /// check's own violation. The control: at V800 the three checks are seen NOT valid, and a new row of that room is refused even so.
    /// </summary>
    [Fact]
    public async Task V801_reads_the_rows_V800_did_not_and_stops_on_one_its_check_refuses()
    {
        // The seeding throws the very violation V801 should (a set-cầu of a room V800 failed to admit): the stop counts only once it is done.
        var seeded = false;
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughAsync(
            V800,
            async owner =>
            {
                Assert.Equal("ck_xocdia_chat_room=false,ck_xocdia_round_room=false,ck_xro_room=false", await ScalarAsync<string>(owner, Validated));
                const string Override =
                    "INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES (2009, {room}, 0, 0, 0, 0, 'admin:seven_gates')";
                await ExecuteAsync(owner, Override.Replace("{room}", "9", StringComparison.Ordinal));
                var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, Override.Replace("{room}", "10", StringComparison.Ordinal)));
                Assert.Equal((CheckViolation, "ck_xro_room"), (refused.SqlState, refused.ConstraintName));

                var definition = await ScalarAsync<string>(
                    owner, "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_xro_room'");
                await ExecuteAsync(
                    owner,
                    "ALTER TABLE game.xocdia_result_override DROP CONSTRAINT ck_xro_room; "
                    + Override.Replace("{room}", "10", StringComparison.Ordinal)
                    + $"; ALTER TABLE game.xocdia_result_override ADD CONSTRAINT ck_xro_room {definition}");
                Assert.Equal("ck_xocdia_chat_room=false,ck_xocdia_round_room=false,ck_xro_room=false", await ScalarAsync<string>(owner, Validated));
                seeded = true;
            },
            _ => throw new InvalidOperationException("V801 went through a row its check refuses")));

        Assert.True(seeded, $"the seeding at V800 stopped, not V801: {stopped.MessageText}");
        Assert.Equal((CheckViolation, "ck_xro_room"), (stopped.SqlState, stopped.ConstraintName));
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
