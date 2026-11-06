-- Xi Dach's ADMIN board, V263 - the "Chinh cau -> Xi Hoang Gia" page (docs/THIET-KE-XI-HOANG-GIA.md section 18.6). As Sicbo's V301: a
-- read-only SECURITY DEFINER window for backoffice_app, which stays pinned off the round and bet tables (BackofficeSchemaTests), owned
-- by admin_board_reader (V140: never the role that migrates). It writes nothing, and exposes no token, password or key.
--
-- game.xidach_admin_table(game_id) - what the page polls (no faster than every 2 s):
--   * now, open, autoLosePercent: the database's clock (the page counts the phases down from it), the game's switch, its auto-lose dial;
--   * tables: every public table of the game, and every solo table with a seat taken, a round live or a set result pending - each with
--     its newest round whatever its status (its times, the dealer's cards, every hand's cards, every bet's total, every position, whether
--     a lever steered it and which: "set" when a set result was applied to it, "auto" when steered without one) and its pending set
--     result. The admin - the sandbox's superadmin, never a player - sees the cards as they stand: the page is the lab's window on its
--     levers, and nothing of it reaches a client (docs/THIET-KE-XI-HOANG-GIA.md section 18.4);
--   * bettors: the people (kind 1) of those rounds, as Sicbo's board shows them: username, label, balance (main + safe), lifetime net
--     (report.player_lifetime), the latest login's IP, and their stake and what the settlement gave back;
--   * orders: the game's newest 20 set results whatever came of them (pending, applied - reached or not, and why -, cancelled and why);
--   * history: the newest 60 settled rounds, with the dealer's cards, the money in, out and the extra a double loss took, the lever.
-- XiDachResultAdmin adds each hand's and the dealer's count and kind by the game's own rules (Games.XiDach.Hand).
--
-- Live-safe (LiveMigration): one function, its grants and its owner - nothing a running round holds a lock on.

CREATE FUNCTION game.xidach_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH shown AS (
        SELECT t.id, t.kind, t.owner_id, t.stake, t.capacity
          FROM game.xidach_table AS t
         WHERE t.game_id = p_game_id
           AND (t.kind = 1
                OR EXISTS (SELECT 1 FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)
                OR EXISTS (SELECT 1 FROM game.xidach_round AS r WHERE r.table_id = t.id AND r.status IN (1, 2, 3))
                OR EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.table_id = t.id AND o.status = 1))
    ),
    newest AS (
        SELECT DISTINCT ON (r.table_id)
               r.id, r.table_id, r.gn, r.status, r.solo, r.opens_at, r.betting_at, r.closes_at, r.dealt_at, r.draw_at, r.host_at,
               r.result_at, r.finish_at, r.end_at, r.ends_at, r.turn_hand, r.turn_ends_at, r.dealer_cards, r.steered
          FROM game.xidach_round AS r
          JOIN shown AS t ON t.id = r.table_id
         ORDER BY r.table_id, r.id DESC
    ),
    settled AS (
        SELECT r.id, r.gn, r.table_id, r.solo, r.dealer_cards, r.steered, r.settled_at
          FROM game.xidach_round AS r
         WHERE r.game_id = p_game_id AND r.status = 4
         ORDER BY r.gn DESC
         LIMIT 60
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'tables', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.id,
                       'kind', t.kind,
                       'stake', t.stake,
                       'capacity', t.capacity,
                       'owner', (SELECT jsonb_build_object('id', p.id, 'name', p.display_name, 'username', p.username)
                                   FROM identity.player AS p WHERE p.id = t.owner_id),
                       'seated', (SELECT count(*) FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL),
                       'round', (
                           SELECT jsonb_build_object(
                                      'id', r.id,
                                      'gn', r.gn,
                                      'status', r.status,
                                      'solo', r.solo,
                                      'opensAt', r.opens_at,
                                      'bettingAt', r.betting_at,
                                      'closesAt', r.closes_at,
                                      'dealtAt', r.dealt_at,
                                      'drawAt', r.draw_at,
                                      'hostAt', r.host_at,
                                      'resultAt', r.result_at,
                                      'finishAt', r.finish_at,
                                      'endAt', r.end_at,
                                      'endsAt', r.ends_at,
                                      'turnHand', r.turn_hand,
                                      'turnEndsAt', r.turn_ends_at,
                                      'dealer', to_jsonb(r.dealer_cards),
                                      'steered', r.steered,
                                      'lever', CASE WHEN EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.round_id = r.id AND o.status = 2) THEN 'set'
                                                    WHEN r.steered THEN 'auto' END,
                                      'hands', coalesce((
                                          SELECT jsonb_agg(jsonb_build_object(
                                                     'playerId', h.player_id,
                                                     'name', p.display_name,
                                                     'handNo', h.hand_no,
                                                     'cards', to_jsonb(h.cards),
                                                     'stood', h.stood,
                                                     'autoDrawn', h.auto_drawn,
                                                     'dealerCount', h.dealer_count)
                                                 ORDER BY h.player_id, h.hand_no)
                                            FROM game.xidach_hand AS h
                                            JOIN identity.player AS p ON p.id = h.player_id
                                           WHERE h.round_id = r.id), '[]'::jsonb),
                                      'bets', coalesce((
                                          SELECT jsonb_agg(jsonb_build_object(
                                                     'playerId', b.player_id, 'handNo', b.hand_no, 'gate', b.gate, 'targetId', b.target_id, 'total', b.total)
                                                 ORDER BY b.player_id, b.hand_no, b.gate, b.target_id)
                                            FROM (SELECT x.player_id, x.hand_no, x.gate, x.target_id, max(x.total) AS total
                                                    FROM game.xidach_bet AS x
                                                   WHERE x.round_id = r.id
                                                   GROUP BY x.player_id, x.hand_no, x.gate, x.target_id) AS b), '[]'::jsonb),
                                      'positions', coalesce((
                                          SELECT jsonb_agg(jsonb_build_object(
                                                     'playerId', rp.player_id, 'name', p.display_name, 'kind', p.kind, 'stake', rp.stake,
                                                     'returned', rp.returned, 'extraDue', rp.extra_due, 'extraPaid', rp.extra_paid)
                                                 ORDER BY rp.player_id)
                                            FROM game.xidach_round_player AS rp
                                            JOIN identity.player AS p ON p.id = rp.player_id
                                           WHERE rp.round_id = r.id), '[]'::jsonb))
                             FROM newest AS r
                            WHERE r.table_id = t.id),
                       'pending', (
                           SELECT jsonb_build_object(
                                      'id', o.id, 'kind', o.kind, 'points', o.points, 'pair', o.pair,
                                      'createdBy', o.created_by, 'createdAt', o.created_at, 'note', o.note)
                             FROM game.xidach_result_override AS o
                            WHERE o.table_id = t.id AND o.status = 1))
                   ORDER BY t.kind, t.id)
              FROM shown AS t
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'tableId', r.table_id,
                       'gn', r.gn,
                       'stake', rp.stake,
                       'returned', rp.returned,
                       'extraPaid', rp.extra_paid,
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM newest AS r
              JOIN game.xidach_round_player AS rp ON rp.round_id = r.id
              JOIN identity.player AS p ON p.id = rp.player_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(to_jsonb(x) ORDER BY x.id DESC)
              FROM (SELECT o.id,
                           o.table_id   AS "tableId",
                           o.kind,
                           o.points,
                           o.pair,
                           o.status,
                           o.created_by AS "createdBy",
                           o.created_at AS "createdAt",
                           o.note,
                           (SELECT r.gn FROM game.xidach_round AS r WHERE r.id = o.round_id) AS gn,
                           o.applied_at AS "appliedAt",
                           o.reached,
                           o.reason
                      FROM game.xidach_result_override AS o
                      JOIN game.xidach_table AS t ON t.id = o.table_id
                     WHERE t.game_id = p_game_id
                     ORDER BY o.id DESC
                     LIMIT 20) AS x
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn,
                       'tableId', h.table_id,
                       'solo', h.solo,
                       'dealer', to_jsonb(h.dealer_cards),
                       'settledAt', h.settled_at,
                       'players', (SELECT count(*) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id),
                       'staked', (SELECT coalesce(sum(rp.stake), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'returned', (SELECT coalesce(sum(rp.returned), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'extraPaid', (SELECT coalesce(sum(rp.extra_paid), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'steered', h.steered,
                       'lever', CASE WHEN EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.round_id = h.id AND o.status = 2) THEN 'set'
                                     WHEN h.steered THEN 'auto' END,
                       'order', (SELECT jsonb_build_object('kind', o.kind, 'points', o.points, 'pair', o.pair, 'reached', o.reached)
                                   FROM game.xidach_result_override AS o WHERE o.round_id = h.id AND o.status = 2))
                   ORDER BY h.gn DESC)
              FROM settled AS h
        ), '[]'::jsonb)
    );
$$;

-- What the reader reads beyond V140's grants (the players, logins, accounts and statistics) and V261's (game.xidach_round,
-- game.xidach_round_player): the tables and their seats, the hands, the bets' totals by player, hand, gate and target (not their command
-- ids or logins), the set results; V171/V182's game.game_switch and game.result_control columns, granted again.
GRANT SELECT (id, game_id, kind, owner_id, stake, capacity) ON game.xidach_table TO admin_board_reader;
GRANT SELECT (table_id, player_id, left_at) ON game.xidach_seat TO admin_board_reader;
GRANT SELECT (round_id, player_id, hand_no, cards, stood, auto_drawn, dealer_count) ON game.xidach_hand TO admin_board_reader;
GRANT SELECT (round_id, player_id, hand_no, gate, target_id, total) ON game.xidach_bet TO admin_board_reader;
GRANT SELECT ON game.xidach_result_override TO admin_board_reader;
GRANT SELECT (game_id, open) ON game.game_switch TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;

ALTER FUNCTION game.xidach_admin_table(smallint) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.xidach_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.xidach_admin_table(smallint) TO backoffice_app;
