-- V134: Lô Đề's admin pages, one a game (owner 2026-10-30: "làm rõ ràng 2 trang lô đề, và lô đề nhanh tách ra", and for Lô Đề
-- Nhanh "lưới tiền cược theo số 00–99" of its draws on sale; docs/THIET-KE-LO-DE.md §20.6). Both read, as V133's board does:
--   * game.lode_admin_board, replaced (as V104 replaced rongho_admin_table; its owner, admin_board_reader, stays): each newest
--     settled draw with its whole sheet, its region and its station's name; each stream or station with its region; and for Lô
--     Đề (302) its draws not settled yet — on sale, or closed and waiting for the state's results — as 303's on sale were.
--   * game.lode_admin_exposure: Lô Đề Nhanh's draws on sale with their tickets, a row a ticket (a draw without one, one row
--     whose ticket is null) — what the admin maps them from (Games.LoDe.Exposure), admin_board_reader's.
-- Live-safe: two functions and their grants; no table is touched, nothing a running draw holds is locked.

CREATE OR REPLACE FUNCTION game.lode_admin_board(p_game_id smallint, p_from date, p_to date) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH draws AS (
        SELECT d.id, d.stream, d.draw_key, d.business_day, d.region, d.status, d.sheet, d.sheet_from, d.settled_at
          FROM game.lode_draw AS d
         WHERE d.game_id = p_game_id AND d.business_day BETWEEN p_from AND p_to
    ), tickets AS (
        SELECT t.id, t.draw_id, t.player_id, t.category_id, t.bet_kind, t.cost, t.returned, d.status, d.stream, d.region
          FROM game.lode_ticket AS t
          JOIN draws AS d ON d.id = t.draw_id
    ), settled AS (
        SELECT * FROM tickets WHERE status = 3
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'from', p_from,
        'to', p_to,
        'totals', (
            SELECT jsonb_build_object(
                'draws', (SELECT count(*) FROM draws WHERE status = 3),
                'tickets', count(*) FILTER (WHERE status = 3),
                'players', count(DISTINCT player_id) FILTER (WHERE status = 3),
                'cost', coalesce(sum(cost) FILTER (WHERE status = 3), 0),
                'returned', coalesce(sum(returned) FILTER (WHERE status = 3), 0),
                'waitingTickets', count(*) FILTER (WHERE status IN (1, 2)),
                'waitingCost', coalesce(sum(cost) FILTER (WHERE status IN (1, 2)), 0),
                'voidedTickets', count(*) FILTER (WHERE status = 4),
                'voidedCost', coalesce(sum(cost) FILTER (WHERE status = 4), 0))
              FROM tickets),
        'kinds', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'betKind', k.bet_kind, 'name', k.name, 'tickets', k.tickets, 'cost', k.cost, 'returned', k.returned)
                       ORDER BY k.cost DESC, k.bet_kind), '[]'::jsonb)
              FROM (SELECT s.bet_kind, min(c.name) AS name, count(*) AS tickets, sum(s.cost) AS cost, sum(s.returned) AS returned
                      FROM settled AS s
                      LEFT JOIN game.lode_category AS c ON c.game_id = p_game_id AND c.region = s.region AND c.id = s.category_id
                     GROUP BY s.bet_kind) AS k),
        'streams', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'stream', g.stream, 'name', g.name, 'region', g.region, 'draws', g.draws, 'tickets', g.tickets, 'cost', g.cost,
                       'returned', g.returned)
                       ORDER BY g.cost DESC, g.stream), '[]'::jsonb)
              FROM (SELECT d.stream, min(st.name) AS name, min(d.region) AS region, count(DISTINCT d.id) AS draws, count(s.id) AS tickets,
                           coalesce(sum(s.cost), 0) AS cost, coalesce(sum(s.returned), 0) AS returned
                      FROM draws AS d
                      LEFT JOIN settled AS s ON s.draw_id = d.id
                      LEFT JOIN game.lode_station AS st ON st.code = d.stream
                     WHERE d.status = 3
                     GROUP BY d.stream) AS g),
        'players', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'id', p.id, 'name', p.display_name, 'username', p.username, 'label', p.label, 'test', p.is_test_account,
                       'tickets', w.tickets, 'cost', w.cost, 'returned', w.returned)
                       ORDER BY w.returned - w.cost DESC, w.player_id), '[]'::jsonb)
              FROM (SELECT s.player_id, count(*) AS tickets, sum(s.cost) AS cost, sum(s.returned) AS returned
                      FROM settled AS s
                     GROUP BY s.player_id
                     ORDER BY abs(sum(s.returned) - sum(s.cost)) DESC, s.player_id
                     LIMIT 20) AS w
              JOIN identity.player AS p ON p.id = w.player_id),
        'recent', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'drawKey', r.draw_key, 'stream', r.stream, 'name', st.name, 'region', r.region, 'day', r.business_day,
                       'special', r.sheet[1], 'sheet', to_jsonb(r.sheet), 'from', r.sheet_from,
                       'tickets', r.tickets, 'cost', r.cost, 'returned', r.returned)
                       ORDER BY r.settled_at DESC, r.id DESC), '[]'::jsonb)
              FROM (SELECT d.id, d.draw_key, d.stream, d.region, d.business_day, d.sheet, d.sheet_from, d.settled_at,
                           (SELECT count(*) FROM settled AS s WHERE s.draw_id = d.id) AS tickets,
                           (SELECT coalesce(sum(s.cost), 0) FROM settled AS s WHERE s.draw_id = d.id) AS cost,
                           (SELECT coalesce(sum(s.returned), 0) FROM settled AS s WHERE s.draw_id = d.id) AS returned
                      FROM draws AS d
                     WHERE d.status = 3
                     ORDER BY d.settled_at DESC, d.id DESC
                     LIMIT 30) AS r
              LEFT JOIN game.lode_station AS st ON p_game_id = 302 AND st.code = r.stream),
        -- 303: its streams' draws on sale. 302: its stations' draws not settled yet, on sale (1) or closed awaiting results (2).
        'live', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'stream', d.stream, 'name', st.name, 'region', d.region, 'drawKey', d.draw_key, 'day', d.business_day,
                       'status', d.status, 'closesAt', d.closes_at,
                       'tickets', (SELECT count(*) FROM game.lode_ticket AS t WHERE t.draw_id = d.id),
                       'cost', (SELECT coalesce(sum(t.cost), 0) FROM game.lode_ticket AS t WHERE t.draw_id = d.id))
                       ORDER BY CASE WHEN p_game_id = 303 THEN d.stream::int END, d.closes_at, d.region, st.ord, d.stream), '[]'::jsonb)
              FROM game.lode_draw AS d
              LEFT JOIN game.lode_station AS st ON p_game_id = 302 AND st.code = d.stream
             WHERE d.game_id = p_game_id AND (d.status = 1 OR (p_game_id = 302 AND d.status = 2))),
        'overrides', CASE WHEN p_game_id = 303 THEN (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'stream', o.stream, 'drawKey', d.draw_key, 'special', o.special, 'whole', o.numbers IS NOT NULL,
                       'status', o.status, 'createdBy', o.created_by, 'createdAt', o.created_at, 'note', o.note,
                       'appliedAt', o.applied_at, 'reason', o.reason)
                       ORDER BY o.id DESC), '[]'::jsonb)
              FROM (SELECT * FROM game.lode_result_override ORDER BY id DESC LIMIT 20) AS o
              JOIN game.lode_draw AS d ON d.id = o.draw_id) ELSE '[]'::jsonb END)
$$;

-- ---------------------------------------------------------------------------------------------------
-- Lô Đề Nhanh's draws on sale and their tickets, in stream then sale order: every ticket as it was sold (its kind, numbers and
-- price), the stuff Games.LoDe.Exposure settles number by number. Real players only buy (no bot does); a test account's
-- tickets are money on the draw too.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.lode_admin_exposure()
    RETURNS TABLE (stream text, draw_key text, closes_at timestamptz, ticket_id bigint, player_id bigint, bet_kind smallint,
                   numbers text[], unit_stake bigint, pay_count smallint, rate_bp bigint, cost bigint)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT d.stream, d.draw_key, d.closes_at, t.id, t.player_id, t.bet_kind, t.numbers, t.unit_stake, t.pay_count, t.rate_bp, t.cost
      FROM game.lode_draw AS d
      LEFT JOIN game.lode_ticket AS t ON t.draw_id = d.id
     WHERE d.game_id = 303 AND d.status = 1
     ORDER BY d.stream::int, t.id
$$;

REVOKE ALL ON FUNCTION game.lode_admin_exposure() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.lode_admin_exposure() TO backoffice_app;
ALTER FUNCTION game.lode_admin_exposure() OWNER TO admin_board_reader;
