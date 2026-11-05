-- Trên Dưới's admin board, V183: the page redrawn (the owner, 2026-11-05: "đẹp hơn, hiện đại hơn, rõ ràng và đầy đủ thông tin nhất,
-- biết được user nào đang chơi"). V182's game.trenduoi_admin_board(date) is replaced by one that also gives:
--   * each open session's player as a Super Admin recognises him — username, display name, label, balance (main + safe),
--     lifetime net (report.player_lifetime), the latest login's IP, device and when it was last used — and every card of the
--     session with the guess that revealed it, what it did to the credit, and whether a lever or the game's guess made it;
--   * the players of the business day, each with his sessions, stakes, what came back, his best session, whether he plays now
--     (stakes and returns count ended sessions only: an open one has not settled what it returns);
--   * the day by the hour (from the business day's first instant, handed in by the caller as BusinessCalendar has it — the one
--     place that knows Asia/Ho_Chi_Minh, CLAUDE.md rule 14), the latest pops of every jackpot, the ended sessions with their cards.
-- 🔴 Still never a session's next_card nor auto_dir: the columns granted below are the ones read, and those two are not among them.
-- A replaced card's stored one (drawn_card of a steered step) is history, never shown to a client again.
--
-- Read-only, SECURITY DEFINER, owned by admin_board_reader (V140), run by backoffice_app only.
-- Live: one function dropped and one created, grants; nothing a running session holds is locked.

DROP FUNCTION game.trenduoi_admin_board(date);

CREATE FUNCTION game.trenduoi_admin_board(p_day date, p_from timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH day_sessions AS (
        SELECT s.id, s.player_id, s.stake, s.status, s.step, s.credit, s.jackpot_won, s.started_at, s.ended_at,
               CASE WHEN s.status = 2 THEN s.credit ELSE 0 END + coalesce(s.jackpot_won, 0) AS returned
          FROM game.trenduoi_session AS s
         WHERE s.business_day = p_day
    ), whose AS NOT MATERIALIZED (
        SELECT p.id, p.username, p.display_name, coalesce(p.label, p.kind) AS eff_label
          FROM identity.player AS p
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'open', coalesce((SELECT g.open FROM game.game_switch AS g WHERE g.game_id = 206), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = 206), 0),

        'pools', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                         'stake', j.stake, 'seed', j.seed, 'contributeBp', j.contribute_bp,
                         'amount', coalesce(nullif(a.balance, 0), j.seed),
                         'pendingAmount', (SELECT o.amount FROM game.trenduoi_jackpot_order AS o WHERE o.stake = j.stake AND o.status = 1),
                         'pops', (SELECT count(*) FROM game.trenduoi_step AS t JOIN game.trenduoi_session AS s ON s.id = t.session_id
                                   WHERE s.stake = j.stake AND t.jackpot IS NOT NULL)) ORDER BY j.stake), '[]'::jsonb)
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
                                        FROM day_sessions AS d WHERE d.player_id = s.player_id AND d.status <> 1)) ORDER BY s.last_step_at DESC), '[]'::jsonb)
                       FROM game.trenduoi_session AS s
                       JOIN whose AS w ON w.id = s.player_id
                      WHERE s.status = 1),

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
                              FROM day_sessions AS d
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
                       'guesses', (SELECT count(*) FROM game.trenduoi_step AS t JOIN day_sessions AS e ON e.id = t.session_id WHERE t.step > 0),
                       'steered', (SELECT count(*) FROM game.trenduoi_step AS t JOIN day_sessions AS e ON e.id = t.session_id WHERE t.steered),
                       'auto', (SELECT count(*) FROM game.trenduoi_step AS t JOIN day_sessions AS e ON e.id = t.session_id WHERE t.auto))
                  FROM day_sessions AS d),

        'hours', (SELECT coalesce(jsonb_agg(jsonb_build_object('hour', h.hour, 'sessions', h.sessions, 'staked', h.staked, 'returned', h.returned) ORDER BY h.hour), '[]'::jsonb)
                    FROM (SELECT floor(extract(epoch FROM d.started_at - p_from) / 3600)::integer AS hour,
                                 count(*) AS sessions,
                                 coalesce(sum(d.stake) FILTER (WHERE d.status <> 1), 0) AS staked,
                                 coalesce(sum(d.returned) FILTER (WHERE d.status <> 1), 0) AS returned
                            FROM day_sessions AS d
                           GROUP BY 1) AS h
                   WHERE h.hour BETWEEN 0 AND 23),

        'pops', (SELECT coalesce(jsonb_agg(x.line ORDER BY x.at DESC), '[]'::jsonb)
                   FROM (SELECT t.at, jsonb_build_object('sessionId', s.id, 'username', w.username, 'effLabel', w.eff_label,
                                                         'stake', s.stake, 'amount', t.jackpot, 'at', t.at) AS line
                           FROM game.trenduoi_step AS t
                           JOIN game.trenduoi_session AS s ON s.id = t.session_id
                           JOIN whose AS w ON w.id = s.player_id
                          WHERE t.jackpot IS NOT NULL
                          ORDER BY t.at DESC
                          LIMIT 12) AS x),

        'recent', (SELECT coalesce(jsonb_agg(r.line ORDER BY r.id DESC), '[]'::jsonb)
                     FROM (SELECT s.id, jsonb_build_object(
                                  'sessionId', s.id, 'playerId', s.player_id, 'username', w.username, 'effLabel', w.eff_label,
                                  'stake', s.stake, 'credit', s.credit, 'status', s.status, 'step', s.step, 'jackpotWon', s.jackpot_won,
                                  'startedAt', s.started_at, 'endedAt', s.ended_at,
                                  'steps', (SELECT coalesce(jsonb_agg(jsonb_build_object('dir', t.direction, 'card', t.card, 'steered', t.steered,
                                                                                         'auto', t.auto, 'after', t.credit_after, 'jackpot', t.jackpot) ORDER BY t.step), '[]'::jsonb)
                                              FROM game.trenduoi_step AS t WHERE t.session_id = s.id)) AS line
                             FROM game.trenduoi_session AS s
                             JOIN whose AS w ON w.id = s.player_id
                            WHERE s.status <> 1
                            ORDER BY s.id DESC
                            LIMIT 40) AS r))
$$;

-- What the board reads beyond V140, V181 and V182's grants. 🔴 Column by column: next_card and auto_dir are not among them.
GRANT SELECT (started_at, last_step_at) ON game.trenduoi_session TO admin_board_reader;
GRANT SELECT (direction, drawn_card, credit_before, credit_after, jackpot, at) ON game.trenduoi_step TO admin_board_reader;
GRANT SELECT (user_agent) ON identity.login TO admin_board_reader;

ALTER FUNCTION game.trenduoi_admin_board(date, timestamptz) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.trenduoi_admin_board(date, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.trenduoi_admin_board(date, timestamptz) TO backoffice_app;
