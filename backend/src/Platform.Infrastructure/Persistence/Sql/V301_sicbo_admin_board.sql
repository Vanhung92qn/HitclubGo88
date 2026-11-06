-- Sicbo's ADMIN board reads, V301 - the "Chinh cau -> Sicbo" page (docs/THIET-KE-SICBO-ADMIN.md section 3.5, approved by the owner
-- 2026-11-06). As Xeng's V252 and Tren Duoi's V184: read-only SECURITY DEFINER windows for backoffice_app, which stays pinned off
-- the round and bet tables (BackofficeSchemaTests), owned by admin_board_reader (V140: never the role that migrates). They write
-- nothing, and expose no token, password or key: a round's result_key never leaves, nor its dice before its bets are closed.
--
-- game.sicbo_admin_table(game_id) - what the page polls (no faster than every 2 s):
--   * open, autoLosePercent: the game's switch and its auto-lose dial;
--   * round: the game's NEWEST round whatever its status, with its schedule (the page draws the phases from the database's clock,
--     "now") - its settle and end times only once it is closed: before, they would say whether its drawn result has a bonus -,
--     its players and their stake. Its dice and bonus only once its bets are closed (status 2 closed, 3 settled): before
--     the close they are only the draw, and the close may still lay others. Whether the close steered it, which lever ("set": an
--     admin's set result was applied to it; "auto": steered without one), and - steered - what it was drawn with at its open;
--   * gates: the round's money per gate (game.sicbo_round_gate) and how many players hold a bet on each - real money only, the
--     virtual table writes nothing;
--   * bettors: the round's people (kind 1) as Xeng's board shows them: username, label, balance (main + safe), lifetime net
--     (report.player_lifetime), the latest login's IP; its stake on each gate, its total, what the settlement gave back;
--   * history: the newest 60 settled rounds (the owner's Q5), newest first: dice, bonus, staked, returned, steered, lever, drawn;
--   * pending: the set result waiting for its round's close, with that round's number; lastOrder: the game's newest set result
--     whatever came of it (applied, cancelled and why).
-- SicboResultAdmin adds the gates' names and rates, and the house's net on each result, by the game's own rules.
--
-- game.sicbo_admin_period(days, since, until) - a span of business days, each given by C# as its date and its instants
-- [since, until) (BusinessCalendar, CLAUDE.md rule 14), as Tren Duoi's: the people's (kind <> 2) settled rounds counted on the
-- day they were settled - as report.round_positions counts them for the roll-up -, from the raw rows for what is not rolled up
-- and from report.player_day for what is (a voided round moved no money: left out of both). Day by day (with how many rounds were
-- steered, raw days only: a compacted round no longer says), in all, and each person (the 300 who played the most).
--
-- Live-safe (LiveMigration): two functions, their grants and their owner - nothing a running round holds a lock on.

CREATE FUNCTION game.sicbo_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.ends_at,
               r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.steered,
               r.drawn_die1, r.drawn_die2, r.drawn_die3, r.drawn_bonus_gate, r.drawn_bonus_multiplier
          FROM game.sicbo_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    ),
    played AS (
        SELECT r.id, r.gn, r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.steered,
               r.drawn_die1, r.drawn_die2, r.drawn_die3, r.drawn_bonus_gate, r.drawn_bonus_multiplier, r.settled_at
          FROM game.sicbo_round AS r
         WHERE r.game_id = p_game_id AND r.status = 3
         ORDER BY r.gn DESC
         LIMIT 60
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       -- Before the close they say whether the drawn result has a bonus (22 s against 10): not shown.
                       CASE WHEN l.status <> 1 THEN l.settles_at END AS "settlesAt",
                       CASE WHEN l.status <> 1 THEN l.ends_at END    AS "endsAt",
                       CASE WHEN l.status IN (2, 3) THEN jsonb_build_array(l.die1, l.die2, l.die3) END AS dice,
                       CASE WHEN l.status IN (2, 3) AND l.bonus_gate IS NOT NULL
                            THEN jsonb_build_object('gate', l.bonus_gate, 'multiple', l.bonus_multiplier) END AS bonus,
                       l.steered,
                       CASE WHEN EXISTS (SELECT 1 FROM game.sicbo_result_override AS o WHERE o.round_id = l.id AND o.status = 2) THEN 'set'
                            WHEN l.steered THEN 'auto' END AS lever,
                       CASE WHEN l.steered
                            THEN jsonb_build_object(
                                     'dice', jsonb_build_array(l.drawn_die1, l.drawn_die2, l.drawn_die3),
                                     'bonus', CASE WHEN l.drawn_bonus_gate IS NOT NULL
                                                   THEN jsonb_build_object('gate', l.drawn_bonus_gate, 'multiple', l.drawn_bonus_multiplier) END)
                       END AS drawn,
                       (SELECT count(*) FROM game.sicbo_round_player AS p WHERE p.round_id = l.id) AS players,
                       (SELECT coalesce(sum(p.stake), 0) FROM game.sicbo_round_player AS p WHERE p.round_id = l.id)::bigint AS staked,
                       (SELECT sum(p.returned) FROM game.sicbo_round_player AS p WHERE p.round_id = l.id AND l.status = 3)::bigint AS returned
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.sicbo_bet AS b WHERE b.round_id = g.round_id AND b.gate = g.gate))
                   ORDER BY g.gate)
              FROM game.sicbo_round_gate AS g JOIN live AS l ON l.id = g.round_id
             WHERE g.stake > 0
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'stake', rp.stake,
                       'returned', rp.returned,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', s.gate, 'stake', s.stake) ORDER BY s.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                                     FROM game.sicbo_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                                    GROUP BY b.gate) AS s
                       ), '[]'::jsonb),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM game.sicbo_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn,
                       'dice', jsonb_build_array(h.die1, h.die2, h.die3),
                       'bonus', CASE WHEN h.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', h.bonus_gate, 'multiple', h.bonus_multiplier) END,
                       'settledAt', h.settled_at,
                       'players', (SELECT count(*) FROM game.sicbo_round_player AS p WHERE p.round_id = h.id),
                       'staked', (SELECT coalesce(sum(p.stake), 0) FROM game.sicbo_round_player AS p WHERE p.round_id = h.id)::bigint,
                       'returned', (SELECT coalesce(sum(p.returned), 0) FROM game.sicbo_round_player AS p WHERE p.round_id = h.id)::bigint,
                       'steered', h.steered,
                       'lever', CASE WHEN EXISTS (SELECT 1 FROM game.sicbo_result_override AS o WHERE o.round_id = h.id AND o.status = 2) THEN 'set'
                                     WHEN h.steered THEN 'auto' END,
                       'drawn', CASE WHEN h.steered
                                     THEN jsonb_build_object(
                                              'dice', jsonb_build_array(h.drawn_die1, h.drawn_die2, h.drawn_die3),
                                              'bonus', CASE WHEN h.drawn_bonus_gate IS NOT NULL
                                                            THEN jsonb_build_object('gate', h.drawn_bonus_gate, 'multiple', h.drawn_bonus_multiplier) END)
                                END)
                   ORDER BY h.gn DESC)
              FROM played AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT (SELECT r.gn FROM game.sicbo_round AS r WHERE r.id = o.round_id) AS gn,
                       jsonb_build_array(o.die1, o.die2, o.die3) AS dice,
                       CASE WHEN o.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', o.bonus_gate, 'multiple', o.bonus_multiplier) END AS bonus,
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.sicbo_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'lastOrder', (
            SELECT to_jsonb(z) FROM (
                SELECT (SELECT r.gn FROM game.sicbo_round AS r WHERE r.id = o.round_id) AS gn,
                       o.status,
                       jsonb_build_array(o.die1, o.die2, o.die3) AS dice,
                       CASE WHEN o.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', o.bonus_gate, 'multiple', o.bonus_multiplier) END AS bonus,
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.applied_at AS "appliedAt", o.reason
                  FROM game.sicbo_result_override AS o
                 WHERE o.game_id = p_game_id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS z
        )
    );
$$;

CREATE FUNCTION game.sicbo_admin_period(p_days date[], p_since timestamptz[], p_until timestamptz[])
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
          JOIN game.sicbo_round AS r ON r.game_id = 407 AND r.status = 3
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
         WHERE d.game_id = 407 AND d.business_day <= h.rolled_up_day AND d.rounds > 0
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

-- What the readers read beyond V140's grants (game.sicbo_round, game.sicbo_round_player; the players, logins, accounts and the
-- statistics; V171/V182's game.game_switch and game.result_control columns): the gates, the bets' gate and amount by player (not
-- their request ids, logins or indexes), the set results.
GRANT SELECT ON game.sicbo_round_gate, game.sicbo_result_override TO admin_board_reader;
GRANT SELECT (round_id, player_id, gate, amount) ON game.sicbo_bet TO admin_board_reader;
GRANT SELECT (game_id, open) ON game.game_switch TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;

ALTER FUNCTION game.sicbo_admin_table(smallint) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.sicbo_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.sicbo_admin_table(smallint) TO backoffice_app;

ALTER FUNCTION game.sicbo_admin_period(date[], timestamptz[], timestamptz[]) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.sicbo_admin_period(date[], timestamptz[], timestamptz[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.sicbo_admin_period(date[], timestamptz[], timestamptz[]) TO backoffice_app;
