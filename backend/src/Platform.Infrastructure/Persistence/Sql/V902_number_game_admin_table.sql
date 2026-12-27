-- Number Game 609's ADMIN board read, V902 (ticket 21 of round 4, step 6) — the chỉnh cầu page of the gen-B portals' Number Game, as
-- Keno 2415's (V691): ONE read-only SECURITY DEFINER window for backoffice_app, which stays pinned off the round and bet tables
-- (BackofficeSchemaTests), owned by admin_board_reader (V140: never the role that migrates). It writes nothing, and exposes no token,
-- password or refresh material.
--
-- What it gives the page, for the game (609) and ONE of its six tables:
--   * round: the table's NEWEST round whatever its status, with its rhythm (the page draws the three windows from the database's clock,
--     "now"), and its three segments — each window's status, when it opens and closes, whether a lever chose its ball, and its ball.
--     🔴 A ball here is shown from the CLOSE (status 2), not from the settlement: this window is the operator's, never the client's
--     wire, where a ball waits for 3 (contract §3.4). The page says so.
--   * gates: the round's money by the SETTLING segment, the gate and the rate it was taken at (a bet's rate is the server's own, fixed
--     when it was taken), and how many players hold it — so that what three balls would leave the house is worked out by the version's
--     own rules (NumberGameResultAdmin: NumberGameRules.Settle), never by a second copy of them in SQL or in the page.
--   * bettors: the round's real players (kind 1), as Keno's board: username, label, balance (main + safe), lifetime net, the latest
--     login's IP; its stake and what the settlements gave back, and its stake on each gate.
--   * history: the table's newest 60 settled rounds, their three balls in the order they fell, newest first.
--   * pending: the set result waiting for the table's next round (one, two or three balls).
--
-- Cheap on every refresh (the page polls no faster than every 2 s): the newest round by the (game_id, table_id, counter) key, its
-- segments, bets and positions by keyed lookups, 60 settled rounds by the settled index. Live-safe (LiveMigration): one function, its
-- grants and its owner - nothing a running round holds a lock on.

CREATE FUNCTION game.number_game_admin_table(p_game_id smallint, p_table_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.counter, r.status, r.opens_at, r.segment_seconds, r.ends_at, r.settled_at
          FROM game.number_game_round AS r
         WHERE r.game_id = p_game_id AND r.table_id = p_table_id
         ORDER BY r.counter DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'board', game.number_game_board(p_table_id),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.counter,
                       l.status,
                       l.opens_at        AS "opensAt",
                       l.segment_seconds AS "segmentSeconds",
                       l.ends_at         AS "endsAt",
                       l.settled_at      AS "settledAt",
                       (SELECT count(DISTINCT rp.player_id)
                          FROM game.number_game_round_player AS rp
                          JOIN game.number_game_segment AS s ON s.id = rp.segment_id
                         WHERE s.round_id = l.id) AS players,
                       coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'segment', s.segment,
                                      'status', s.status,
                                      'opensAt', s.opens_at,
                                      'closesAt', s.closes_at,
                                      'ball', s.ball,
                                      'steered', s.steered)
                                  ORDER BY s.segment)
                             FROM game.number_game_segment AS s
                            WHERE s.round_id = l.id
                       ), '[]'::jsonb) AS segments
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'segment', g.segment, 'settles', g.settle_segment, 'kind', g.bet_kind, 'index', g.bet_index,
                       'rate', g.rate, 'stake', g.stake, 'players', g.players)
                   ORDER BY g.settle_segment, g.bet_kind, g.bet_index, g.rate)
              FROM (SELECT b.segment, b.settle_segment, b.bet_kind, b.bet_index, b.rate,
                           sum(b.amount)::bigint AS stake, count(DISTINCT b.player_id) AS players
                      FROM game.number_game_bet AS b
                      JOIN live AS l ON l.id = b.round_id
                     GROUP BY b.segment, b.settle_segment, b.bet_kind, b.bet_index, b.rate) AS g
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'stake', t.stake,
                       'returned', t.returned,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'segment', s.segment, 'kind', s.bet_kind, 'index', s.bet_index, 'stake', s.stake)
                                  ORDER BY s.segment, s.bet_kind, s.bet_index)
                             FROM (SELECT b.segment, b.bet_kind, b.bet_index, sum(b.amount)::bigint AS stake
                                     FROM game.number_game_bet AS b
                                    WHERE b.round_id = t.round_id AND b.player_id = t.player_id
                                    GROUP BY b.segment, b.bet_kind, b.bet_index) AS s
                       ), '[]'::jsonb),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = t.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(t.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = t.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY t.stake DESC, t.player_id)
              FROM (SELECT s.round_id, rp.player_id, sum(rp.stake)::bigint AS stake,
                           CASE WHEN count(*) FILTER (WHERE rp.returned IS NOT NULL) = 0 THEN NULL
                                ELSE coalesce(sum(rp.returned), 0)::bigint END AS returned
                      FROM game.number_game_round_player AS rp
                      JOIN game.number_game_segment AS s ON s.id = rp.segment_id
                      JOIN live AS l ON l.id = s.round_id
                     GROUP BY s.round_id, rp.player_id) AS t
              JOIN identity.player AS p ON p.id = t.player_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'counter', h.counter,
                       'balls', h.balls,
                       'steered', h.steered,
                       'settledAt', h.settled_at)
                   ORDER BY h.settled_at DESC, h.counter DESC)
              FROM (
                SELECT r.counter, r.settled_at,
                       (SELECT jsonb_agg(s.ball ORDER BY s.segment)
                          FROM game.number_game_segment AS s WHERE s.round_id = r.id AND s.ball IS NOT NULL) AS balls,
                       (SELECT bool_or(s.steered)
                          FROM game.number_game_segment AS s WHERE s.round_id = r.id) AS steered
                  FROM game.number_game_round AS r
                 WHERE r.game_id = p_game_id AND r.table_id = p_table_id AND r.status = 3
                 ORDER BY r.settled_at DESC
                 LIMIT 60
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT to_jsonb(o.balls) AS balls, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.number_game_result_override AS o
                 WHERE o.game_id = p_game_id AND o.table_id = p_table_id AND o.status = 1
            ) AS y
        )
    );
$$;

REVOKE ALL ON FUNCTION game.number_game_admin_table(smallint, smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.number_game_admin_table(smallint, smallint) TO backoffice_app;

-- What the board reads of Number Game 609: its rounds, segments and positions, the bets' segment, gate, rate and amount by player (not
-- their request ids, logins or the line the client wrote), the set results. The players, accounts, logins and lifetime report are
-- admin_board_reader's since V140/V192.
GRANT SELECT ON game.number_game_round, game.number_game_segment, game.number_game_round_player, game.number_game_result_override
    TO admin_board_reader;
GRANT SELECT (round_id, player_id, segment, settle_segment, bet_kind, bet_index, amount, rate) ON game.number_game_bet
    TO admin_board_reader;
ALTER FUNCTION game.number_game_admin_table(smallint, smallint) OWNER TO admin_board_reader;
