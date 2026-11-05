-- V184: Trên Dưới's admin page, redrawn (the owner, 2026-11-05: "đầy đủ hơn, hiện đại hơn ... người chơi cược thì phải hiển thị rõ
-- ràng user nào tên số tiền lãi lỗ"; the layout approved with the bots, §9 and §16). Two readers, owned by admin_board_reader
-- (V140), run by backoffice_app only:
--   * game.trenduoi_admin_board(day, from), replacing V182's (date): the game now. The people's open sessions, each with its
--     player as a Super Admin recognises him — username, display name, label, balance (main + safe), lifetime net
--     (report.player_lifetime), the latest login's IP, device and time — and every card of the session with the guess that
--     revealed it and what it did to the credit; the people of the day; the day by the hour from its first instant; the
--     jackpots with the admin's pending orders; the bots apart (their switch, their day, their last sessions); the pops; the
--     people's ended sessions. A bot is identity.player.kind = 2: some 300 bot sessions a day would hide the people's.
--   * game.trenduoi_admin_period(days, since, until): the people's ended sessions over a span of business days, day by day and
--     person by person. A day rolled up (report.horizon, docs/THIET-KE-P7B.md §6.3) is read from report.player_day, which keeps
--     a session's stake and its net (V181's report.round_positions); its raw rows, deleted or not yet, are never read.
-- Days and instants are C#'s (BusinessCalendar, rule 14): SQL never converts a time zone.
-- 🔴 Never a session's next_card nor auto_dir: the columns granted below are the ones read, and those two are not among them. A
-- replaced card (drawn_card of a steered step) is history, never shown to a client again.
-- Live: one function dropped, two created, grants; nothing a running session holds is locked.

DROP FUNCTION game.trenduoi_admin_board(date);

CREATE FUNCTION game.trenduoi_admin_board(p_day date, p_from timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH whose AS NOT MATERIALIZED (
        SELECT p.id, p.username, p.display_name, coalesce(p.label, p.kind) AS eff_label, (p.kind = 2) AS bot
          FROM identity.player AS p
    ), day_sessions AS (
        SELECT s.id, s.player_id, s.stake, s.status, s.step, s.credit, s.jackpot_won, s.started_at, s.ended_at, s.pop_order,
               CASE WHEN s.status = 2 THEN s.credit ELSE 0 END + coalesce(s.jackpot_won, 0) AS returned,
               w.bot
          FROM game.trenduoi_session AS s
          JOIN whose AS w ON w.id = s.player_id
         WHERE s.business_day = p_day
    ), people AS (
        SELECT d.* FROM day_sessions AS d WHERE NOT d.bot
    ), bots AS (
        SELECT d.* FROM day_sessions AS d WHERE d.bot
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'open', coalesce((SELECT g.open FROM game.game_switch AS g WHERE g.game_id = 206), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = 206), 0),
        'botsOn', coalesce((SELECT b.enabled FROM game.trenduoi_bots AS b WHERE b.game_id = 206), false),

        'pools', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                         'stake', j.stake, 'seed', j.seed, 'contributeBp', j.contribute_bp,
                         'amount', coalesce(nullif(a.balance, 0), j.seed),
                         'pendingAmount', (SELECT o.amount FROM game.trenduoi_jackpot_order AS o WHERE o.stake = j.stake AND o.status = 1),
                         'popOrder', (SELECT jsonb_build_object('id', o.id, 'by', o.created_by, 'at', o.created_at)
                                        FROM game.trenduoi_pop_order AS o WHERE o.stake = j.stake AND o.status = 1),
                         'pops', (SELECT count(*) FROM game.trenduoi_step AS t JOIN game.trenduoi_session AS s ON s.id = t.session_id
                                   WHERE s.stake = j.stake AND t.jackpot IS NOT NULL),
                         'botSessionsToday', (SELECT count(*) FROM bots AS b WHERE b.stake = j.stake),
                         'botContributedToday', (SELECT count(*) FROM bots AS b WHERE b.stake = j.stake) * (j.stake * j.contribute_bp / 10000)) ORDER BY j.stake), '[]'::jsonb)
                    FROM game.trenduoi_jackpot AS j
                    LEFT JOIN ledger.account AS a ON a.kind = 40 AND a.owner_id = 206000000000 + j.stake),

        'sessions', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                            'sessionId', s.id, 'playerId', s.player_id, 'username', w.username, 'name', w.display_name,
                            'effLabel', w.eff_label,
                            'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = s.player_id AND a.kind IN (1, 2)), 0)::bigint,
                            'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(s.player_id) AS pl), 0)::bigint,
                            'login', (SELECT jsonb_build_object('ip', host(lg.ip), 'device', lg.user_agent, 'at', lg.last_used_at)
                                        FROM identity.login AS lg
                                       WHERE lg.player_id = s.player_id
                                       ORDER BY lg.last_used_at DESC
                                       LIMIT 1),
                            'stake', s.stake, 'credit', s.credit, 'step', s.step, 'aces', s.aces, 'jackpotWon', s.jackpot_won,
                            'startedAt', s.started_at, 'lastStepAt', s.last_step_at, 'deadlineAt', s.deadline_at,
                            'pendingCard', (SELECT r.card FROM game.trenduoi_result_override AS r WHERE r.player_id = s.player_id AND r.status = 1),
                            'steps', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                             'step', t.step, 'dir', t.direction, 'card', t.card,
                                             'drawn', CASE WHEN t.steered THEN t.drawn_card END,
                                             'steered', t.steered, 'auto', t.auto, 'before', t.credit_before, 'after', t.credit_after,
                                             'jackpot', t.jackpot, 'at', t.at) ORDER BY t.step), '[]'::jsonb)
                                        FROM game.trenduoi_step AS t WHERE t.session_id = s.id),
                            'today', (SELECT jsonb_build_object('sessions', count(*), 'staked', coalesce(sum(d.stake), 0), 'returned', coalesce(sum(d.returned), 0))
                                        FROM people AS d WHERE d.player_id = s.player_id AND d.status <> 1)) ORDER BY s.last_step_at DESC), '[]'::jsonb)
                       FROM game.trenduoi_session AS s
                       JOIN whose AS w ON w.id = s.player_id
                      WHERE s.status = 1 AND NOT w.bot),

        'players', (SELECT coalesce(jsonb_agg(x.line ORDER BY x.last_at DESC), '[]'::jsonb)
                      FROM (SELECT max(coalesce(d.ended_at, d.started_at)) AS last_at,
                                   jsonb_build_object(
                                       'playerId', d.player_id, 'username', w.username, 'name', w.display_name, 'effLabel', w.eff_label,
                                       'sessions', count(*),
                                       'staked', coalesce(sum(d.stake) FILTER (WHERE d.status <> 1), 0),
                                       'returned', coalesce(sum(d.returned) FILTER (WHERE d.status <> 1), 0),
                                       'stopped', count(*) FILTER (WHERE d.status = 2), 'lost', count(*) FILTER (WHERE d.status = 3),
                                       'jackpots', count(d.jackpot_won), 'best', max(d.returned - d.stake) FILTER (WHERE d.status <> 1),
                                       'playing', bool_or(d.status = 1),
                                       'lastAt', max(coalesce(d.ended_at, d.started_at))) AS line
                              FROM people AS d
                              JOIN whose AS w ON w.id = d.player_id
                             GROUP BY d.player_id, w.username, w.display_name, w.eff_label
                             ORDER BY last_at DESC
                             LIMIT 60) AS x),

        'day', (SELECT jsonb_build_object(
                       'sessions', count(*), 'players', count(DISTINCT d.player_id), 'open', count(*) FILTER (WHERE d.status = 1),
                       'staked', coalesce(sum(d.stake) FILTER (WHERE d.status <> 1), 0),
                       'returned', coalesce(sum(d.returned) FILTER (WHERE d.status <> 1), 0),
                       'stopped', count(*) FILTER (WHERE d.status = 2), 'lost', count(*) FILTER (WHERE d.status = 3),
                       'jackpots', count(d.jackpot_won), 'jackpotPaid', coalesce(sum(d.jackpot_won), 0),
                       'best', coalesce(max(d.returned - d.stake) FILTER (WHERE d.status <> 1), 0),
                       'guesses', (SELECT count(*) FROM game.trenduoi_step AS t JOIN people AS e ON e.id = t.session_id WHERE t.step > 0),
                       'steered', (SELECT count(*) FROM game.trenduoi_step AS t JOIN people AS e ON e.id = t.session_id WHERE t.steered),
                       'auto', (SELECT count(*) FROM game.trenduoi_step AS t JOIN people AS e ON e.id = t.session_id WHERE t.auto))
                  FROM people AS d),

        'bots', (SELECT jsonb_build_object(
                        'open', count(*) FILTER (WHERE b.status = 1),
                        'sessions', count(*),
                        'players', count(DISTINCT b.player_id),
                        'staked', coalesce(sum(b.stake) FILTER (WHERE b.status <> 1), 0),
                        'returned', coalesce(sum(b.returned) FILTER (WHERE b.status <> 1), 0),
                        'pops', count(b.jackpot_won),
                        'recent', (SELECT coalesce(jsonb_agg(r.line ORDER BY r.id DESC), '[]'::jsonb)
                                     FROM (SELECT s.id, jsonb_build_object(
                                                  'sessionId', s.id, 'username', w.username, 'name', w.display_name, 'stake', s.stake,
                                                  'credit', s.credit, 'status', s.status, 'step', s.step, 'jackpotWon', s.jackpot_won,
                                                  'popOrder', s.pop_order IS NOT NULL, 'at', coalesce(s.ended_at, s.started_at)) AS line
                                             FROM game.trenduoi_session AS s
                                             JOIN whose AS w ON w.id = s.player_id
                                            WHERE w.bot
                                            ORDER BY s.id DESC
                                            LIMIT 20) AS r))
                   FROM bots AS b),

        'hours', (SELECT coalesce(jsonb_agg(jsonb_build_object('hour', h.hour, 'sessions', h.sessions, 'staked', h.staked, 'returned', h.returned) ORDER BY h.hour), '[]'::jsonb)
                    FROM (SELECT floor(extract(epoch FROM d.started_at - p_from) / 3600)::integer AS hour,
                                 count(*) AS sessions,
                                 coalesce(sum(d.stake) FILTER (WHERE d.status <> 1), 0) AS staked,
                                 coalesce(sum(d.returned) FILTER (WHERE d.status <> 1), 0) AS returned
                            FROM people AS d
                           GROUP BY 1) AS h
                   WHERE h.hour BETWEEN 0 AND 23),

        'pops', (SELECT coalesce(jsonb_agg(x.line ORDER BY x.at DESC), '[]'::jsonb)
                   FROM (SELECT t.at, jsonb_build_object('sessionId', s.id, 'username', w.username, 'effLabel', w.eff_label, 'bot', w.bot,
                                                         'ordered', s.pop_order IS NOT NULL, 'stake', s.stake, 'amount', t.jackpot, 'at', t.at) AS line
                           FROM game.trenduoi_step AS t
                           JOIN game.trenduoi_session AS s ON s.id = t.session_id
                           JOIN whose AS w ON w.id = s.player_id
                          WHERE t.jackpot IS NOT NULL
                          ORDER BY t.at DESC
                          LIMIT 12) AS x),

        'recent', (SELECT coalesce(jsonb_agg(r.line ORDER BY r.id DESC), '[]'::jsonb)
                     FROM (SELECT s.id, jsonb_build_object(
                                  'sessionId', s.id, 'playerId', s.player_id, 'username', w.username, 'name', w.display_name, 'effLabel', w.eff_label,
                                  'stake', s.stake, 'credit', s.credit, 'status', s.status, 'step', s.step, 'jackpotWon', s.jackpot_won,
                                  'startedAt', s.started_at, 'endedAt', s.ended_at,
                                  'steps', (SELECT coalesce(jsonb_agg(jsonb_build_object('dir', t.direction, 'card', t.card, 'steered', t.steered,
                                                                                         'auto', t.auto, 'after', t.credit_after, 'jackpot', t.jackpot) ORDER BY t.step), '[]'::jsonb)
                                              FROM game.trenduoi_step AS t WHERE t.session_id = s.id)) AS line
                             FROM game.trenduoi_session AS s
                             JOIN whose AS w ON w.id = s.player_id
                            WHERE s.status <> 1 AND NOT w.bot
                            ORDER BY s.id DESC
                            LIMIT 40) AS r))
$$;

-- ---------------------------------------------------------------------------------------------------
-- A span of business days, each given by C# as its date and its instants [since, until): the people's ended sessions (never a
-- bot's), counted on the day they ended — as report.round_positions counts them for the roll-up. Day by day, in all, and each
-- person (the 300 who played the most), with what they staked, what came back (their stops and their jackpots), their net.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.trenduoi_admin_period(p_days date[], p_since timestamptz[], p_until timestamptz[])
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
    -- The raw sessions of what is not rolled up: told apart by the moment they ended, never by whether they still exist.
    played AS (
        SELECT b.day, s.player_id, count(*) AS sessions, sum(s.stake) AS staked,
               sum(CASE WHEN s.status = 2 THEN s.credit ELSE 0 END + coalesce(s.jackpot_won, 0)) AS returned,
               count(s.jackpot_won) AS jackpots, max(s.ended_at) AS last_at
          FROM bounds AS b
         CROSS JOIN horizon AS h
          JOIN game.trenduoi_session AS s ON s.ended_at >= b.since AND s.ended_at < b.until AND s.ended_at >= h.rolled_up_until
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         WHERE s.status IN (2, 3)
         GROUP BY b.day, s.player_id
    ),
    -- What is rolled up: a session's position is its stake, and its net as won or lost (V181).
    rolled AS (
        SELECT d.business_day AS day, d.player_id, d.rounds::bigint AS sessions, d.staked, d.staked + d.won - d.lost AS returned,
               NULL::bigint AS jackpots, NULL::timestamptz AS last_at
          FROM report.player_day AS d
          JOIN bounds AS b ON b.day = d.business_day
         CROSS JOIN horizon AS h
          JOIN identity.player AS p ON p.id = d.player_id AND p.kind <> 2
         WHERE d.game_id = 206 AND d.business_day <= h.rolled_up_day
    ),
    tally AS (
        SELECT * FROM played
        UNION ALL
        SELECT * FROM rolled
    ),
    each_one AS (
        SELECT l.player_id, sum(l.sessions) AS sessions, sum(l.staked) AS staked, sum(l.returned) AS returned,
               sum(l.jackpots) AS jackpots, max(l.last_at) AS last_at, count(DISTINCT l.day) AS days
          FROM tally AS l
         GROUP BY l.player_id
         ORDER BY sessions DESC, l.player_id
         LIMIT 300
    )
    SELECT jsonb_build_object(
        'rolledUpDay', (SELECT h.rolled_up_day FROM horizon AS h),
        'totals', (SELECT jsonb_build_object(
                              'sessions', coalesce(sum(l.sessions), 0),
                              'players', count(DISTINCT l.player_id),
                              'staked', coalesce(sum(l.staked), 0),
                              'returned', coalesce(sum(l.returned), 0),
                              'jackpots', coalesce(sum(l.jackpots), 0))
                     FROM tally AS l),
        'days', (SELECT jsonb_agg(jsonb_build_object(
                            'day', b.day,
                            'rolled', coalesce(b.day <= h.rolled_up_day, false),
                            'sessions', coalesce(x.sessions, 0),
                            'players', coalesce(x.players, 0),
                            'staked', coalesce(x.staked, 0),
                            'returned', coalesce(x.returned, 0)) ORDER BY b.day)
                   FROM bounds AS b
                  CROSS JOIN horizon AS h
                   LEFT JOIN (SELECT l.day, sum(l.sessions) AS sessions, count(DISTINCT l.player_id) AS players,
                                     sum(l.staked) AS staked, sum(l.returned) AS returned
                                FROM tally AS l GROUP BY l.day) AS x ON x.day = b.day),
        'players', coalesce((SELECT jsonb_agg(jsonb_build_object(
                                        'playerId', x.player_id,
                                        'username', p.username,
                                        'name', p.display_name,
                                        'effLabel', coalesce(p.label, p.kind),
                                        'days', x.days,
                                        'sessions', x.sessions,
                                        'staked', x.staked,
                                        'returned', x.returned,
                                        'jackpots', x.jackpots,
                                        'lastAt', x.last_at) ORDER BY x.returned - x.staked DESC, x.player_id)
                               FROM each_one AS x
                               JOIN identity.player AS p ON p.id = x.player_id), '[]'::jsonb))
$$;

-- What the readers read beyond V140, V181, V182 and V183's grants. 🔴 Column by column: next_card and auto_dir are not among them.
GRANT SELECT (started_at, last_step_at) ON game.trenduoi_session TO admin_board_reader;
GRANT SELECT (direction, drawn_card, credit_before, credit_after, jackpot, at) ON game.trenduoi_step TO admin_board_reader;
GRANT SELECT (user_agent) ON identity.login TO admin_board_reader;

ALTER FUNCTION game.trenduoi_admin_board(date, timestamptz) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.trenduoi_admin_board(date, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.trenduoi_admin_board(date, timestamptz) TO backoffice_app;

ALTER FUNCTION game.trenduoi_admin_period(date[], timestamptz[], timestamptz[]) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.trenduoi_admin_period(date[], timestamptz[], timestamptz[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.trenduoi_admin_period(date[], timestamptz[], timestamptz[]) TO backoffice_app;
