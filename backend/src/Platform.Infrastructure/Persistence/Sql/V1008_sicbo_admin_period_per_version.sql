-- V1008 (ticket 37 of đợt 4): game.sicbo_admin_period reads the version it is asked about. V301 wrote 407 into its two joins while
-- Tài Phú was the only Sicbo with an admin page; Sicbo Dragon 2407 has one now (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §11), and the
-- span-of-days card of one version must never count the other's rounds. Every other function of the board already takes p_game_id
-- (V301 game.sicbo_admin_table, V302 game.sicbo_admin_players / _day / _round): this is the last one.
--
-- The body is V301's, word for word, with 407 replaced by p_game_id in the two places it stood. The old signature is dropped — nothing
-- may keep calling the one that answers 407 whatever it is asked.

DROP FUNCTION IF EXISTS game.sicbo_admin_period(date[], timestamptz[], timestamptz[]);

CREATE FUNCTION game.sicbo_admin_period(p_game_id smallint, p_days date[], p_since timestamptz[], p_until timestamptz[])
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH bounds AS (
        SELECT u.day, u.since, u.until FROM unnest(p_days, p_since, p_until) AS u(day, since, until)
    ),
    -- One read of the horizon for the whole statement: every row below sees the same one.
    horizon AS (
        SELECT h.rolled_up_day, coalesce(h.rolled_up_until, '-infinity'::timestamptz) AS rolled_up_until
          FROM report.horizon() AS h
    ),
    -- The raw rounds of what is not rolled up: told apart by the moment they were settled, never by whether they still exist.
    raw AS (
        SELECT b.day, r.id AS round_id, r.steered, p.player_id, p.stake, p.returned, r.settled_at
          FROM bounds AS b
         CROSS JOIN horizon AS h
          JOIN game.sicbo_round AS r ON r.game_id = p_game_id AND r.status = 3
                                    AND r.settled_at >= b.since AND r.settled_at < b.until AND r.settled_at >= h.rolled_up_until
          JOIN game.sicbo_round_player AS p ON p.round_id = r.id
          JOIN identity.player AS pl ON pl.id = p.player_id AND pl.kind <> 2
    ),
    played AS (
        SELECT x.day, x.player_id, count(*)::bigint AS rounds, sum(x.stake) AS staked, sum(x.returned) AS returned, max(x.settled_at) AS last_at
          FROM raw AS x
         GROUP BY x.day, x.player_id
    ),
    -- What is rolled up (report.round_positions, V251): a settled round's position is its stake, its net as won or lost; a
    -- voided one's stake came back (voided) and is left out.
    rolled AS (
        SELECT d.business_day AS day, d.player_id, d.rounds::bigint AS rounds, d.staked - d.voided AS staked,
               d.staked - d.voided + d.won - d.lost AS returned, NULL::timestamptz AS last_at
          FROM report.player_day AS d
          JOIN bounds AS b ON b.day = d.business_day
         CROSS JOIN horizon AS h
          JOIN identity.player AS pl ON pl.id = d.player_id AND pl.kind <> 2
         WHERE d.game_id = p_game_id AND d.business_day <= h.rolled_up_day AND d.rounds > 0
    ),
    tally AS (
        SELECT * FROM played
        UNION ALL
        SELECT * FROM rolled
    ),
    each_one AS (
        SELECT l.player_id, sum(l.rounds) AS rounds, sum(l.staked) AS staked, sum(l.returned) AS returned,
               max(l.last_at) AS last_at, count(DISTINCT l.day) AS days
          FROM tally AS l
         GROUP BY l.player_id
         ORDER BY rounds DESC, l.player_id
         LIMIT 300
    )
    SELECT jsonb_build_object(
        'rolledUpDay', (SELECT h.rolled_up_day FROM horizon AS h),
        'totals', (SELECT jsonb_build_object(
                              'plays', coalesce(sum(l.rounds), 0),
                              'players', count(DISTINCT l.player_id),
                              'staked', coalesce(sum(l.staked), 0),
                              'returned', coalesce(sum(l.returned), 0),
                              'rounds', (SELECT count(DISTINCT x.round_id) FROM raw AS x),
                              'steered', (SELECT count(DISTINCT x.round_id) FILTER (WHERE x.steered) FROM raw AS x))
                     FROM tally AS l),
        'days', (SELECT jsonb_agg(jsonb_build_object(
                            'day', b.day,
                            'rolled', coalesce(b.day <= h.rolled_up_day, false),
                            'plays', coalesce(t.plays, 0),
                            'players', coalesce(t.players, 0),
                            'staked', coalesce(t.staked, 0),
                            'returned', coalesce(t.returned, 0),
                            'rounds', CASE WHEN coalesce(b.day <= h.rolled_up_day, false) THEN NULL ELSE coalesce(w.rounds, 0) END,
                            'steered', CASE WHEN coalesce(b.day <= h.rolled_up_day, false) THEN NULL ELSE coalesce(w.steered, 0) END) ORDER BY b.day)
                   FROM bounds AS b
                  CROSS JOIN horizon AS h
                   LEFT JOIN (SELECT l.day, sum(l.rounds) AS plays, count(DISTINCT l.player_id) AS players,
                                     sum(l.staked) AS staked, sum(l.returned) AS returned
                                FROM tally AS l GROUP BY l.day) AS t ON t.day = b.day
                   LEFT JOIN (SELECT x.day, count(DISTINCT x.round_id) AS rounds, count(DISTINCT x.round_id) FILTER (WHERE x.steered) AS steered
                                FROM raw AS x GROUP BY x.day) AS w ON w.day = b.day),
        'players', coalesce((SELECT jsonb_agg(jsonb_build_object(
                                        'playerId', x.player_id,
                                        'username', p.username,
                                        'name', p.display_name,
                                        'effLabel', coalesce(p.label, p.kind),
                                        'days', x.days,
                                        'rounds', x.rounds,
                                        'staked', x.staked,
                                        'returned', x.returned,
                                        'lastAt', x.last_at) ORDER BY x.returned - x.staked DESC, x.player_id)
                               FROM each_one AS x
                               JOIN identity.player AS p ON p.id = x.player_id), '[]'::jsonb))
$$;

ALTER FUNCTION game.sicbo_admin_period(smallint, date[], timestamptz[], timestamptz[]) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.sicbo_admin_period(smallint, date[], timestamptz[], timestamptz[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.sicbo_admin_period(smallint, date[], timestamptz[], timestamptz[]) TO backoffice_app;
