using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// V587 and V588 (Live đời B, step L2a: docs/cong/THIET-KE-LIVE-DOI-B.md §2.3) on a database that already holds live rows, as production
/// does: a template the fixture clones holds none, so a migration that only passes there proves nothing (CLAUDE.md §4). V587 widens the
/// four live CHECKs NOT VALID (no scan under its lock), V588 validates them in a transaction of its own. Rows of every table whose CHECK
/// they widen are written before them — the Dealer's rounds in both phases, our rounds in every status, a tip, video tickets with Sunwin's
/// 316 — and are all there, unchanged, after; the four CHECKs are valid; the two new games are admitted, a gid beside them is not. And
/// V588 truly reads the rows: one it would refuse, slipped in under V587's NOT VALID check, stops it.
/// </summary>
public sealed class LiveGenBGamesMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V587 on main when it was written (V580, Mậu Binh ScaledScoops).</summary>
    private const string BeforeV587 = "20261214002000_MauBinhScaledScoops";

    /// <summary>V587 itself: the CHECKs widened NOT VALID, V588 still to come.</summary>
    private const string V587 = "20261214040000_LiveGenBGames";

    /// <summary>
    /// V588, where the first test stops: later migrations ask more of these rows (V736 refuses a live betting round of the games it
    /// removes), and what this test proves is V587 and V588's.
    /// </summary>
    private const string V588 = "20261214041000_LiveGenBGamesValidate";

    private const string CheckViolation = "23514";

    /// <summary>The four CHECKs, as "name=valid" joined by ',' in the names' order.</summary>
    private const string Validated =
        """
        SELECT string_agg(conname || '=' || convalidated, ',' ORDER BY conname)
          FROM pg_constraint
         WHERE connamespace = 'game'::regnamespace
           AND conname IN ('ck_live_round_game', 'ck_live_bet_round_game', 'ck_live_tip_game', 'ck_live_video_token_game')
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Every row of the four tables, one text per row, in a fixed order: what V587 must leave as it was.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'round ' || r::text AS line FROM game.live_round AS r
            UNION ALL SELECT 'bet_round ' || b::text FROM game.live_bet_round AS b
            UNION ALL SELECT 'tip ' || t::text FROM game.live_tip AS t
            UNION ALL SELECT 'video ' || v::text FROM game.live_video_token AS v) AS all_rows
        """;

    [Fact]
    public async Task The_rows_written_before_it_stay_and_the_two_games_are_admitted_beside_them()
    {
        string? before = null;
        await fixture.MigrateThroughAsync(
            BeforeV587,
            async owner =>
            {
                // A Dealer round of each old game, betting (phase 1) and ended (phase 2); our round on each ended one in every status
                // the CHECKs allow (1 open, 2 closed, 3 settled, 4 voided, 5 voiding); a tip; a video ticket of 305 and of Sunwin's 316.
                await ExecuteAsync(
                    owner,
                    """
                    INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, dealer_name)
                    SELECT g, 1, 1, now(), now() + interval '30 seconds', 30, 'Dealer'
                      FROM unnest(ARRAY[305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435]) AS g;
                    INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, result_raw, result_at, result_recorded_at, dealer_name)
                    SELECT g, s, 2, now() - interval '2 minutes', now() - interval '90 seconds', 30, '345', now() - interval '1 minute', now() - interval '1 minute', 'Dealer'
                      FROM unnest(ARRAY[305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435]) AS g, generate_series(2, 6) AS s;
                    INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, settled_at, voided_at, void_reason, result_raw, rake_bp)
                    SELECT g, s, s - 1, now() - interval '2 minutes', now() - interval '95 seconds', now() - interval '90 seconds',
                           CASE WHEN s > 2 THEN now() - interval '95 seconds' END,
                           CASE WHEN s = 4 THEN now() - interval '1 minute' END,
                           CASE WHEN s = 5 THEN now() - interval '1 minute' END,
                           CASE WHEN s IN (5, 6) THEN 1 END,
                           CASE WHEN s = 4 THEN '345' END,
                           CASE WHEN s = 4 THEN 200 END
                      FROM unnest(ARRAY[305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435]) AS g, generate_series(2, 6) AS s;
                    INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                    VALUES (1, 1, 'tipper0001', 'tippershow01', repeat('h', 20), 'tpxyzab2', '1');
                    INSERT INTO game.live_tip (id, request_id, game_id, player_id, login_id, amount, dealer_session_id, dealer_name)
                    VALUES (1, gen_random_uuid(), 305, 1, 1, 1000, 2, 'Dealer');
                    INSERT INTO game.live_video_token (game_id, provider, stream_name, token, obtained_at, renew_at, player_page, expires_at)
                    VALUES (305, 'Nanocosmos', 'stream-305', 'not-a-token', now(), now() + interval '1 hour', 'https://video.test/play', now() + interval '2 hours'),
                           (316, 'Nanocosmos', 'stream-316', 'not-a-token', now(), now() + interval '1 hour', 'https://video.test/play', now() + interval '2 hours')
                    """);

                // It sees what it should: 13 games × 6 Dealer rounds, 13 × 5 of ours (each status once per game), a tip, two tickets.
                Assert.Equal(
                    "78,65,1=13 2=13 3=13 4=13 5=13,1,2",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT (SELECT count(*) FROM game.live_round) || ',' || (SELECT count(*) FROM game.live_bet_round) || ','
                               || (SELECT string_agg(status || '=' || n, ' ' ORDER BY status)
                                     FROM (SELECT status, count(*) AS n FROM game.live_bet_round GROUP BY status) AS per_status) || ','
                               || (SELECT count(*) FROM game.live_tip) || ',' || (SELECT count(*) FROM game.live_video_token)
                        """));
                before = await ScalarAsync<string>(owner, Rows);
            },
            async owner =>
            {
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows));
                Assert.Equal(
                    "ck_live_bet_round_game=true,ck_live_round_game=true,ck_live_tip_game=true,ck_live_video_token_game=true",
                    await ScalarAsync<string>(owner, Validated));

                // The two new games go into the four tables, as any live game.
                await ExecuteAsync(
                    owner,
                    """
                    INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, dealer_name)
                    VALUES (2305, 1, 1, now(), now() + interval '48 seconds', 48, 'Dealer'),
                           (2306, 1, 1, now(), now() + interval '44 seconds', 44, 'Dealer');
                    INSERT INTO game.live_bet_round (game_id, session_id, opens_at, closes_at, dealer_closes_at)
                    VALUES (2305, 1, now(), now() + interval '40 seconds', now() + interval '48 seconds'),
                           (2306, 1, now(), now() + interval '36 seconds', now() + interval '44 seconds');
                    INSERT INTO game.live_tip (id, request_id, game_id, player_id, login_id, amount, dealer_session_id, dealer_name)
                    VALUES (2, gen_random_uuid(), 2305, 1, 1, 1000, 1, 'Dealer'), (3, gen_random_uuid(), 2306, 1, 1, 1000, 1, 'Dealer');
                    INSERT INTO game.live_video_token (game_id, provider, stream_name, token, obtained_at, renew_at, player_page, expires_at)
                    VALUES (2305, 'Nanocosmos', 'stream-2305', 'not-a-token', now(), now() + interval '1 hour', 'https://video.test/play', now() + interval '2 hours')
                    """);
                Assert.Equal(
                    "2,2,2,1",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT (SELECT count(*) FROM game.live_round WHERE game_id IN (2305, 2306)) || ','
                               || (SELECT count(*) FROM game.live_bet_round WHERE game_id IN (2305, 2306)) || ','
                               || (SELECT count(*) FROM game.live_tip WHERE game_id IN (2305, 2306)) || ','
                               || (SELECT count(*) FROM game.live_video_token WHERE game_id IN (2305, 2306))
                        """));

                // A gid beside them is no live game: each of the four CHECKs refuses it, by name — each row is a good one but for its gid.
                foreach (var (statement, check) in new[]
                {
                    ("INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, dealer_name) VALUES (2307, 1, 1, now(), now() + interval '48 seconds', 48, 'Dealer')",
                     "ck_live_round_game"),
                    ("INSERT INTO game.live_bet_round (game_id, session_id, opens_at, closes_at, dealer_closes_at) VALUES (2307, 1, now(), now() + interval '40 seconds', now() + interval '48 seconds')",
                     "ck_live_bet_round_game"),
                    ("INSERT INTO game.live_tip (id, request_id, game_id, player_id, login_id, amount, dealer_session_id, dealer_name) VALUES (9, gen_random_uuid(), 2307, 1, 1, 1000, 1, 'Dealer')",
                     "ck_live_tip_game"),
                    ("INSERT INTO game.live_video_token (game_id, provider, stream_name, token, obtained_at, renew_at, player_page, expires_at) VALUES (2307, 'Nanocosmos', 'stream-2307', 'not-a-token', now(), now() + interval '1 hour', 'https://video.test/play', now() + interval '2 hours')",
                     "ck_live_video_token_game"),
                })
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, statement));
                    Assert.Equal((CheckViolation, check), (refused.SqlState, refused.ConstraintName));
                }
            },
            V588);
    }

    /// <summary>
    /// V588's VALIDATE reads every row: between V587 and V588 the NOT VALID checks hold each row written, but not the ones already there,
    /// so a row of a game no list admits — put there with the check off for a moment, as only such a row could be — stops V588 with the
    /// check's own violation. The control: at V587 the four checks are seen NOT valid, and a new row of that game is refused even so.
    /// </summary>
    [Fact]
    public async Task V588_reads_the_rows_V587_did_not_and_stops_on_one_its_check_refuses()
    {
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughAsync(
            V587,
            async owner =>
            {
                Assert.Equal(
                    "ck_live_bet_round_game=false,ck_live_round_game=false,ck_live_tip_game=false,ck_live_video_token_game=false",
                    await ScalarAsync<string>(owner, Validated));
                await ExecuteAsync(
                    owner,
                    """
                    INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                    VALUES (1, 1, 'tipper0001', 'tippershow01', repeat('h', 20), 'tpxyzab2', '1')
                    """);
                const string Tip =
                    "INSERT INTO game.live_tip (id, request_id, game_id, player_id, login_id, amount, dealer_session_id, dealer_name) VALUES ({0}, gen_random_uuid(), {1}, 1, 1, 1000, 1, 'Dealer')";
                await ExecuteAsync(owner, string.Format(System.Globalization.CultureInfo.InvariantCulture, Tip, 1, 2305));
                var refused = await Assert.ThrowsAsync<PostgresException>(
                    () => ExecuteAsync(owner, string.Format(System.Globalization.CultureInfo.InvariantCulture, Tip, 2, 9999)));
                Assert.Equal((CheckViolation, "ck_live_tip_game"), (refused.SqlState, refused.ConstraintName));

                var definition = await ScalarAsync<string>(
                    owner, "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_live_tip_game'");
                await ExecuteAsync(
                    owner,
                    $"""
                    ALTER TABLE game.live_tip DROP CONSTRAINT ck_live_tip_game;
                    INSERT INTO game.live_tip (id, request_id, game_id, player_id, login_id, amount, dealer_session_id, dealer_name)
                    VALUES (3, gen_random_uuid(), 9999, 1, 1, 1000, 1, 'Dealer');
                    ALTER TABLE game.live_tip ADD CONSTRAINT ck_live_tip_game {definition}
                    """);
                Assert.Equal(
                    "ck_live_bet_round_game=false,ck_live_round_game=false,ck_live_tip_game=false,ck_live_video_token_game=false",
                    await ScalarAsync<string>(owner, Validated));
            },
            _ => throw new InvalidOperationException("V588 went through a row its check refuses")));

        Assert.Equal((CheckViolation, "ck_live_tip_game"), (stopped.SqlState, stopped.ConstraintName));
    }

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
