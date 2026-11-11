-- V349 (stamp 20261111142000): Bắn Cá's admin section, part two (docs/THIET-KE-BAN-CA.md §11.2; owner 2026-11-11): its statistics, its
-- players, and the guests' switch the admin sets. A session's business day is its opening's (BusinessCalendar at the open, V340), so a
-- range of days is a range of sessions; a real player's kind is not a bot's (2), as V346 and V348 count them.
--
--   * game.banca_admin_stats(p_from, p_to): the business days p_from..p_to — by day and room (sessions, players, shots, the money), the
--     fish caught by kind, the catches by bullet level, the pops by room.
--   * game.banca_admin_players(p_from, p_to, p_search, p_offset, p_limit): the players of those days, most staked first, with their
--     balance, lifetime net and latest IP: a page and how many there are.
--   * game.banca_bot_settings: the guests' switch and their most a desk (0..3), one row. The game hosts read it every 30 seconds and keep
--     to it within their configuration (BanCa:Bots, which still gates: a host configured off seats no guest). Written by
--     game.admin_set_banca_bots (result_setter), read for the page by game.admin_banca_bots (admin_board_reader). It starts as the
--     configuration deployed: on, three a desk.
--
-- The reads: SECURITY DEFINER owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone, reading what V346 and V348
-- granted. Live-safe: a new table of one row, functions and grants; nothing a shot reads or holds is touched.

CREATE FUNCTION game.banca_admin_stats(p_from date, p_to date)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH s AS (
        SELECT s.id, s.player_id, s.business_day, s.staked - s.refunded AS staked, s.won, d.room_kind
          FROM game.banca_session AS s
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         WHERE s.business_day BETWEEN p_from AND p_to
    ),
    shots AS (
        SELECT s.business_day, s.room_kind, sum(b.shots)::bigint AS shots
          FROM s
          JOIN game.banca_batch AS b ON b.session_id = s.id
         GROUP BY s.business_day, s.room_kind
    ),
    k AS (
        SELECT k.fish_kind, k.bet, k.multiplier, k.won
          FROM s
          JOIN game.banca_kill AS k ON k.session_id = s.id
    )
    SELECT jsonb_build_object(
        'from', p_from,
        'to', p_to,
        'days', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'day', t.business_day, 'room', t.room_kind, 'sessions', t.sessions, 'players', t.players,
                       'shots', coalesce(h.shots, 0), 'staked', t.staked, 'won', t.won) ORDER BY t.business_day, t.room_kind)
              FROM (SELECT s.business_day, s.room_kind, count(*) AS sessions, count(DISTINCT s.player_id) AS players,
                           sum(s.staked)::bigint AS staked, sum(s.won)::bigint AS won
                      FROM s
                     GROUP BY s.business_day, s.room_kind) AS t
              LEFT JOIN shots AS h ON h.business_day = t.business_day AND h.room_kind = t.room_kind
        ), '[]'::jsonb),
        'players', (SELECT count(DISTINCT s.player_id) FROM s),
        'fish', coalesce((
            SELECT jsonb_agg(jsonb_build_object('kind', f.fish_kind, 'caught', f.caught, 'won', f.won, 'best', f.best) ORDER BY f.won DESC, f.fish_kind)
              FROM (SELECT k.fish_kind, count(*) AS caught, sum(k.won)::bigint AS won, max(k.multiplier) AS best FROM k GROUP BY k.fish_kind) AS f
        ), '[]'::jsonb),
        'levels', coalesce((
            SELECT jsonb_agg(jsonb_build_object('bet', l.bet, 'caught', l.caught, 'won', l.won) ORDER BY l.bet)
              FROM (SELECT k.bet, count(*) AS caught, sum(k.won)::bigint AS won FROM k GROUP BY k.bet) AS l
        ), '[]'::jsonb),
        'pops', coalesce((
            SELECT jsonb_agg(jsonb_build_object('room', o.room_kind, 'count', o.count, 'amount', o.amount) ORDER BY o.room_kind)
              FROM (SELECT x.room_kind, count(*) AS count, sum(x.amount)::bigint AS amount
                      FROM s
                      JOIN game.banca_pop AS x ON x.session_id = s.id
                     GROUP BY x.room_kind) AS o
        ), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_stats(date, date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_stats(date, date) TO backoffice_app;
ALTER FUNCTION game.banca_admin_stats(date, date) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- The players of the business days p_from..p_to, most staked first: a page and how many there are.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.banca_admin_players(p_from date, p_to date, p_search text, p_offset integer, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH g AS (
        SELECT s.player_id, count(*) AS sessions, sum(s.staked - s.refunded)::bigint AS staked, sum(s.won)::bigint AS won,
               min(s.opened_at) AS first_at, max(coalesce(s.closed_at, s.last_batch_at, s.opened_at)) AS last_at,
               array_agg(DISTINCT d.room_kind ORDER BY d.room_kind) AS rooms,
               bool_or(s.status = 1) AS playing,
               sum((SELECT count(*) FROM game.banca_pop AS x WHERE x.session_id = s.id))::bigint AS pops
          FROM game.banca_session AS s
          JOIN game.banca_desk AS d ON d.id = s.desk_id
         WHERE s.business_day BETWEEN p_from AND p_to
         GROUP BY s.player_id
    ),
    m AS (
        SELECT g.*, p.display_name, p.username, p.kind, coalesce(p.label, p.kind) AS eff_label
          FROM g
          JOIN identity.player AS p ON p.id = g.player_id AND p.kind <> 2
         WHERE p_search IS NULL
            OR p.username ILIKE '%' || p_search || '%'
            OR p.display_name ILIKE '%' || p_search || '%'
            OR p.id::text = p_search
    )
    SELECT jsonb_build_object(
        'total', (SELECT count(*) FROM m),
        'items', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', x.player_id, 'name', x.display_name, 'username', x.username, 'effLabel', x.eff_label,
                       'sessions', x.sessions, 'staked', x.staked, 'won', x.won, 'rooms', to_jsonb(x.rooms), 'playing', x.playing,
                       'pops', x.pops, 'firstAt', x.first_at, 'lastAt', x.last_at,
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = x.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(x.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = x.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY x.staked DESC, x.player_id)
              FROM (SELECT * FROM m ORDER BY m.staked DESC, m.player_id OFFSET greatest(p_offset, 0) LIMIT least(greatest(p_limit, 1), 100)) AS x
        ), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_players(date, date, text, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_players(date, date, text, integer, integer) TO backoffice_app;
ALTER FUNCTION game.banca_admin_players(date, date, text, integer, integer) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- The guests' switch: one row.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.banca_bot_settings (
    id              smallint    PRIMARY KEY,
    enabled         boolean     NOT NULL,
    most_per_desk   smallint    NOT NULL,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text        NOT NULL,
    CONSTRAINT ck_banca_bot_settings_one CHECK (id = 1),
    CONSTRAINT ck_banca_bot_settings_most CHECK (most_per_desk BETWEEN 0 AND 3)
);

INSERT INTO game.banca_bot_settings (id, enabled, most_per_desk, changed_by) VALUES (1, true, 3, 'V349');

GRANT SELECT ON game.banca_bot_settings TO platform_app;
GRANT SELECT ON game.banca_bot_settings TO admin_board_reader;

CREATE FUNCTION game.admin_set_banca_bots(p_enabled boolean, p_most smallint, p_by text) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.banca_bot_settings
       SET enabled = p_enabled, most_per_desk = p_most, changed_at = clock_timestamp(), changed_by = p_by
     WHERE id = 1 AND p_most BETWEEN 0 AND 3
    RETURNING true;
$$;

REVOKE ALL ON FUNCTION game.admin_set_banca_bots(boolean, smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_banca_bots(boolean, smallint, text) TO backoffice_app;
GRANT SELECT, UPDATE ON game.banca_bot_settings TO result_setter;
ALTER FUNCTION game.admin_set_banca_bots(boolean, smallint, text) OWNER TO result_setter;

CREATE FUNCTION game.admin_banca_bots() RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object('enabled', b.enabled, 'mostPerDesk', b.most_per_desk, 'changedAt', b.changed_at, 'changedBy', b.changed_by)
      FROM game.banca_bot_settings AS b
     WHERE b.id = 1;
$$;

REVOKE ALL ON FUNCTION game.admin_banca_bots() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_banca_bots() TO backoffice_app;
ALTER FUNCTION game.admin_banca_bots() OWNER TO admin_board_reader;
