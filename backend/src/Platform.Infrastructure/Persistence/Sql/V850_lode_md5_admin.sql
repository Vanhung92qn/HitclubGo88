-- V850: Lô Đề Siêu Tốc MD5's admin page (2303; docs/cong/go88/HOP-DONG-LO-DE.md §7; the owner, 2026-12-26: "chưa có trang chỉnh cầu").
-- The set itself is V680's (game.admin_set_lode_md5_result, for a stream's NEXT draw to open). What was missing is what the page reads —
-- backoffice_app has no grant on a draw or a ticket — through two SECURITY DEFINER reads of admin_board_reader (V140), as V133's board of 302:
--
-- game.lode_md5_admin_board(streams, history stream): what the page polls.
--   * live: every draw not ended — a stream's open one (1; 2 for the moment it settles in) and its scheduled ones (0: tickets bought ahead,
--     Nuôi số) — with its schedule, md5, tickets and money. The open draw's sheet is told: it is drawn and committed to already, nothing can
--     change it, and the admin may know it (the lead's ticket); its commit key never is, before it is settled. rows: the tickets as sold, of
--     the open draw and of each stream's first scheduled one — what the admin host maps number by number (Games.LoDe.Exposure).
--   * players: who holds those tickets. last: each stream's newest settled draw. recent: the history stream's 60 newest ended draws.
--   * pending, sets: the set results waiting, a stream each at most, and the 20 newest whatever came of them.
-- game.lode_md5_admin_draw(stream, key): one draw as the page opens it — its sheet, its md5 and, once settled, the string the md5 is of; its
--   tickets (the 300 newest; its totals count them all); the set result that was laid on it. NULL when there is no such draw.
-- The day's and a span's statistics are game.lode_admin_board's (V134), which takes the game as a parameter: nothing of them is written twice.
--
-- Real players only buy (no bot does); a test account is told as one. Cheap on every refresh: the live draws by ix_lode_draw_live_md5, a
-- stream's newest by ix_lode_draw_stream, tickets by ix_lode_ticket_draw. Live-safe: two functions and their grants, no table touched
-- (admin_board_reader reads game.lode_draw and game.lode_ticket since V131, the set results since V680, the catalog since V133).

CREATE FUNCTION game.lode_md5_admin_board(p_streams text[], p_history_stream text) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT d.id, d.stream, d.draw_key, d.status, d.opens_at, d.closes_at, d.sheet, d.sheet_from, d.md5,
               d.status <> 0 OR row_number() OVER (PARTITION BY d.stream, d.status ORDER BY d.opens_at, d.id) = 1 AS mapped
          FROM game.lode_draw AS d
         WHERE d.game_id = 2303 AND d.status IN (0, 1, 2) AND d.stream = ANY (p_streams)
    ), sold AS (
        SELECT t.id, t.draw_id, t.player_id, t.bet_kind, t.numbers, t.unit_stake, t.pay_count, t.rate_bp, t.cost, l.mapped
          FROM live AS l
          JOIN game.lode_ticket AS t ON t.draw_id = l.id
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'live', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'stream', l.stream, 'drawKey', l.draw_key, 'status', l.status, 'opensAt', l.opens_at, 'closesAt', l.closes_at,
                       'sheet', to_jsonb(l.sheet), 'source', l.sheet_from, 'md5', l.md5,
                       'tickets', (SELECT count(*) FROM sold AS s WHERE s.draw_id = l.id),
                       'cost', (SELECT coalesce(sum(s.cost), 0) FROM sold AS s WHERE s.draw_id = l.id)::bigint,
                       'rows', CASE WHEN l.mapped THEN coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', s.id, 'playerId', s.player_id, 'kind', s.bet_kind, 'numbers', to_jsonb(s.numbers),
                                      'unitStake', s.unit_stake, 'payCount', s.pay_count, 'rateBp', s.rate_bp, 'cost', s.cost)
                                  ORDER BY s.id)
                             FROM sold AS s
                            WHERE s.draw_id = l.id), '[]'::jsonb) END)
                   ORDER BY l.opens_at, l.stream)
              FROM live AS l), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', p.id, 'name', p.display_name, 'username', p.username, 'label', p.label, 'test', p.is_test_account)
                   ORDER BY p.id)
              FROM identity.player AS p
             WHERE p.id IN (SELECT s.player_id FROM sold AS s WHERE s.mapped)), '[]'::jsonb),
        'last', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'stream', n.stream, 'drawKey', n.draw_key, 'sheet', to_jsonb(n.sheet), 'source', n.sheet_from, 'md5', n.md5,
                       'settledAt', n.settled_at) ORDER BY n.stream)
              FROM unnest(p_streams) AS s (stream)
             CROSS JOIN LATERAL (
                       SELECT d.stream, d.draw_key, d.sheet, d.sheet_from, d.md5, d.settled_at
                         FROM game.lode_draw AS d
                        WHERE d.game_id = 2303 AND d.stream = s.stream AND d.status = 3
                        ORDER BY d.id DESC
                        LIMIT 1) AS n), '[]'::jsonb),
        'recent', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'drawKey', r.draw_key, 'status', r.status, 'special', r.special, 'source', r.sheet_from, 'closesAt', r.closes_at,
                       'tickets', m.tickets, 'players', m.players, 'cost', m.cost, 'returned', m.returned)
                   ORDER BY r.draw_key DESC)
              FROM (SELECT d.id, d.draw_key, d.status, d.sheet[1] AS special, d.sheet_from, d.closes_at
                      FROM game.lode_draw AS d
                     WHERE d.game_id = 2303 AND d.stream = p_history_stream AND d.status IN (3, 4)
                     ORDER BY d.id DESC
                     LIMIT 60) AS r
             CROSS JOIN LATERAL (
                       SELECT count(*) AS tickets, count(DISTINCT t.player_id) AS players, coalesce(sum(t.cost), 0)::bigint AS cost,
                              coalesce(sum(t.returned), 0)::bigint AS returned
                         FROM game.lode_ticket AS t
                        WHERE t.draw_id = r.id) AS m), '[]'::jsonb),
        'pending', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'stream', o.stream, 'special', o.special, 'numbers', to_jsonb(o.numbers), 'createdBy', o.created_by,
                       'createdAt', o.created_at, 'note', o.note) ORDER BY o.stream)
              FROM game.lode_md5_result_set AS o
             WHERE o.game_id = 2303 AND o.status = 1), '[]'::jsonb),
        'sets', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', o.id, 'stream', o.stream, 'special', o.special, 'whole', o.numbers IS NOT NULL, 'status', o.status,
                       'createdBy', o.created_by, 'createdAt', o.created_at, 'note', o.note, 'appliedAt', o.applied_at,
                       'drawKey', o.draw_key, 'reason', o.reason) ORDER BY o.id DESC)
              FROM (SELECT * FROM game.lode_md5_result_set ORDER BY id DESC LIMIT 20) AS o), '[]'::jsonb))
$$;

CREATE FUNCTION game.lode_md5_admin_draw(p_stream text, p_draw_key text) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'stream', d.stream, 'drawKey', d.draw_key, 'status', d.status, 'opensAt', d.opens_at, 'closesAt', d.closes_at,
               'settledAt', d.settled_at, 'voidedAt', d.voided_at, 'sheet', to_jsonb(d.sheet), 'source', d.sheet_from, 'md5', d.md5,
               -- The committed string (Games.LoDe.Md5.LoDeMd5Commitment), which holds the key: a settled draw's alone.
               'origin', CASE WHEN d.status = 3 THEN '#' || d.draw_key || '{' || array_to_string(d.sheet, '-') || '}' || d.commit_key END,
               'tickets', m.tickets, 'players', m.players, 'cost', m.cost, 'returned', m.returned,
               'rows', coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                              'id', t.id, 'playerId', t.player_id, 'name', p.display_name, 'username', p.username, 'label', p.label,
                              'test', p.is_test_account, 'kind', t.bet_kind, 'kindName', c.name, 'numbers', to_jsonb(t.numbers),
                              'unitStake', t.unit_stake, 'rateBp', t.rate_bp, 'cost', t.cost, 'hits', t.hits, 'returned', t.returned,
                              'placedAt', t.placed_at) ORDER BY t.id DESC)
                     FROM (SELECT * FROM game.lode_ticket AS n WHERE n.draw_id = d.id ORDER BY n.id DESC LIMIT 300) AS t
                     JOIN identity.player AS p ON p.id = t.player_id
                     LEFT JOIN game.lode_category AS c ON c.game_id = d.game_id AND c.region = d.region AND c.id = t.category_id), '[]'::jsonb),
               'set', (SELECT jsonb_build_object('special', o.special, 'whole', o.numbers IS NOT NULL, 'createdBy', o.created_by,
                                                 'createdAt', o.created_at, 'note', o.note)
                         FROM game.lode_md5_result_set AS o
                        WHERE o.game_id = 2303 AND o.stream = d.stream AND o.draw_key = d.draw_key AND o.status = 2
                        ORDER BY o.id DESC
                        LIMIT 1))
      FROM game.lode_draw AS d
     CROSS JOIN LATERAL (
               SELECT count(*) AS tickets, count(DISTINCT t.player_id) AS players, coalesce(sum(t.cost), 0)::bigint AS cost,
                      coalesce(sum(t.returned), 0)::bigint AS returned
                 FROM game.lode_ticket AS t
                WHERE t.draw_id = d.id) AS m
     WHERE d.game_id = 2303 AND d.stream = p_stream AND d.draw_key = p_draw_key
$$;

REVOKE ALL ON FUNCTION game.lode_md5_admin_board(text[], text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.lode_md5_admin_draw(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.lode_md5_admin_board(text[], text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.lode_md5_admin_draw(text, text) TO backoffice_app;
ALTER FUNCTION game.lode_md5_admin_board(text[], text) OWNER TO admin_board_reader;
ALTER FUNCTION game.lode_md5_admin_draw(text, text) OWNER TO admin_board_reader;
