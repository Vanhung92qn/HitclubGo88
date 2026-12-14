-- Bắn Cá's admin page for every version (step B2b of the lane's plan; docs/cong/go88/HOP-DONG-BAN-CA.md): the admin's functions (V346–V349,
-- 400 pinned by V590) take the version as their first parameter, and what V590 kept only for its deploy's window goes.
--
-- DEPLOYED ON ITS OWN, AFTER V590: only once V590 has been deployed, every host runs B2a's code, and at least one reconciliation run has
-- come out clean after it. The hosts before B2a insert a pop without its version and read the guests' switch by id: both go here.
--
-- What it brings:
--   * game.banca_pop.game_id without its DEFAULT 400: a pop names its version (B2a's hosts always do; BanCaSessionStore.PopAsync).
--   * game.banca_bot_settings without its column id (and the CHECK ck_banca_bot_settings_one that tied it to 400): one row a version, keyed
--     by game_id (V590).
--   * The admin's thirteen functions DROPPED under their old signatures and CREATED again with p_game smallint FIRST: each acts on, or
--     reads, that version's rows only, as V590's did on 400's. Same owner (result_setter, jackpot_asker or admin_board_reader), SECURITY
--     DEFINER, search_path; executable by backoffice_app alone (REVOKE ALL FROM PUBLIC first, as V346–V349).
--   * A lever on a room the version does not have (Hải Thần has no room 4 yet; neither version has a jackpot in room 1) is REFUSED by
--     name — ERRCODE no_data_found, CONSTRAINT banca_room_of_game — never a silent null: the admin page says the room is not the version's
--     (BanCaAdminResult.NoRoom), where a null still means there was nothing to do (an order already pending, none to cancel).
--
-- The deploy's window: from the migrator's run until the admin container of this code is up, the admin before it calls the old signatures,
-- which are gone — its Bắn Cá page answers 500 until then and comes back by itself once the new admin is up. No money moves through these
-- functions (the hosts never call them): nothing else waits on them.
--
-- Live-safe as the game's tables go: dropping a DEFAULT and a column of a one-row-a-version table changes the catalog only (no rewrite);
-- each takes its table's ACCESS EXCLUSIVE lock until this commits — a pop's batch and the hosts' 30-second read of the guests' switch wait
-- for its short rest. Each lock is asked under the migrator's lock timeout (LiveMigration): held by a host, the migration gives way (55P03)
-- or is a deadlock's victim (40P01), is rolled back whole and tried again.

-- ---------------------------------------------------------------------------------------------------------------------------------
-- What V590 kept for its window
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_pop ALTER COLUMN game_id DROP DEFAULT;

ALTER TABLE game.banca_bot_settings DROP CONSTRAINT ck_banca_bot_settings_one;
ALTER TABLE game.banca_bot_settings DROP COLUMN id;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The admin's functions under their old signatures (V590's, 400 pinned)
-- ---------------------------------------------------------------------------------------------------------------------------------

DROP FUNCTION game.admin_set_banca_rtp(smallint, integer);
DROP FUNCTION game.admin_order_banca_pop(smallint, bigint, text, text);
DROP FUNCTION game.admin_cancel_banca_pop(smallint);
DROP FUNCTION game.admin_set_banca_virtual_board(smallint, boolean, text);
DROP FUNCTION game.admin_banca_virtual_board();
DROP FUNCTION game.admin_set_banca_bots(boolean, smallint, text);
DROP FUNCTION game.admin_banca_bots();
DROP FUNCTION game.banca_admin_board(date, timestamptz, boolean);
DROP FUNCTION game.banca_admin_day(timestamptz, timestamptz);
DROP FUNCTION game.banca_admin_sessions(date, date, smallint, text, integer, integer);
DROP FUNCTION game.banca_admin_session(bigint);
DROP FUNCTION game.banca_admin_stats(date, date);
DROP FUNCTION game.banca_admin_players(date, date, text, integer, integer);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The levers (result_setter, jackpot_asker): a version's room, refused by name when the version has no such room
-- ---------------------------------------------------------------------------------------------------------------------------------

-- A room's return: the return set.
CREATE FUNCTION game.admin_set_banca_rtp(p_game smallint, p_room smallint, p_rtp_bp integer)
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_rtp integer;
BEGIN
    UPDATE game.banca_room SET rtp_bp = p_rtp_bp WHERE game_id = p_game AND room_kind = p_room RETURNING rtp_bp INTO v_rtp;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'banca game % has no room %', p_game, p_room USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    RETURN v_rtp;
END;
$$;

REVOKE ALL ON FUNCTION game.admin_set_banca_rtp(smallint, smallint, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_banca_rtp(smallint, smallint, integer) TO backoffice_app;
ALTER FUNCTION game.admin_set_banca_rtp(smallint, smallint, integer) OWNER TO result_setter;

-- An order that a player pop a jackpot room's jackpot: its id, or null — the room has one pending already (cancel it first).
CREATE FUNCTION game.admin_order_banca_pop(p_game smallint, p_room smallint, p_player bigint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room) THEN
        RAISE EXCEPTION 'banca game % has no jackpot room %', p_game, p_room USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    INSERT INTO game.banca_pop_order (game_id, room_kind, player_id, created_by, note)
    VALUES (p_game, p_room, p_player, p_by, p_note)
    ON CONFLICT (game_id, room_kind) WHERE status = 1 DO NOTHING
    RETURNING id INTO v_id;
    RETURN v_id;
END;
$$;

-- A jackpot room's pending order cancelled: its id, or null — none was pending (a pop took it already, or there was none).
CREATE FUNCTION game.admin_cancel_banca_pop(p_game smallint, p_room smallint)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room) THEN
        RAISE EXCEPTION 'banca game % has no jackpot room %', p_game, p_room USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    UPDATE game.banca_pop_order SET status = 3, done_at = clock_timestamp()
     WHERE game_id = p_game AND room_kind = p_room AND status = 1
    RETURNING id INTO v_id;
    RETURN v_id;
END;
$$;

REVOKE ALL ON FUNCTION game.admin_order_banca_pop(smallint, smallint, bigint, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_cancel_banca_pop(smallint, smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_banca_pop(smallint, smallint, bigint, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_cancel_banca_pop(smallint, smallint) TO backoffice_app;
-- The orders' writer asks whether the version has the jackpot room.
GRANT SELECT (game_id) ON game.banca_jackpot TO jackpot_asker;
ALTER FUNCTION game.admin_order_banca_pop(smallint, smallint, bigint, text, text) OWNER TO jackpot_asker;
ALTER FUNCTION game.admin_cancel_banca_pop(smallint, smallint) OWNER TO jackpot_asker;

-- A jackpot room's virtual pops on or off: true.
CREATE FUNCTION game.admin_set_banca_virtual_board(p_game smallint, p_room smallint, p_enabled boolean, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room) THEN
        RAISE EXCEPTION 'banca game % has no jackpot room %', p_game, p_room USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    INSERT INTO game.banca_virtual_board (game_id, room_kind, enabled, changed_at, changed_by)
    VALUES (p_game, p_room, p_enabled, clock_timestamp(), p_by)
    ON CONFLICT (game_id, room_kind) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by;
    RETURN true;
END;
$$;

REVOKE ALL ON FUNCTION game.admin_set_banca_virtual_board(smallint, smallint, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_banca_virtual_board(smallint, smallint, boolean, text) TO backoffice_app;
ALTER FUNCTION game.admin_set_banca_virtual_board(smallint, smallint, boolean, text) OWNER TO result_setter;

-- The guests on with at most p_most a desk (0..3), or off: true, or null — a count out of 0..3, or no such version.
CREATE FUNCTION game.admin_set_banca_bots(p_game smallint, p_enabled boolean, p_most smallint, p_by text)
    RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.banca_bot_settings
       SET enabled = p_enabled, most_per_desk = p_most, changed_at = clock_timestamp(), changed_by = p_by
     WHERE game_id = p_game AND p_most BETWEEN 0 AND 3
    RETURNING true;
$$;

REVOKE ALL ON FUNCTION game.admin_set_banca_bots(smallint, boolean, smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_banca_bots(smallint, boolean, smallint, text) TO backoffice_app;
ALTER FUNCTION game.admin_set_banca_bots(smallint, boolean, smallint, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The readers (admin_board_reader): a version's rows only
-- ---------------------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_banca_virtual_board(p_game smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'room', v.room_kind,
               'enabled', v.enabled,
               'changedAt', v.changed_at,
               'changedBy', v.changed_by) ORDER BY v.room_kind), '[]'::jsonb)
      FROM game.banca_virtual_board AS v
     WHERE v.game_id = p_game;
$$;

REVOKE ALL ON FUNCTION game.admin_banca_virtual_board(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_banca_virtual_board(smallint) TO backoffice_app;
ALTER FUNCTION game.admin_banca_virtual_board(smallint) OWNER TO admin_board_reader;

CREATE FUNCTION game.admin_banca_bots(p_game smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object('enabled', b.enabled, 'mostPerDesk', b.most_per_desk, 'changedAt', b.changed_at, 'changedBy', b.changed_by)
      FROM game.banca_bot_settings AS b
     WHERE b.game_id = p_game;
$$;

REVOKE ALL ON FUNCTION game.admin_banca_bots(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_banca_bots(smallint) TO backoffice_app;
ALTER FUNCTION game.admin_banca_bots(smallint) OWNER TO admin_board_reader;

-- A room's jackpot account is the version's (BanCaJackpots: owner = game id × 10^9 + room, kind 40).
CREATE FUNCTION game.banca_admin_board(p_game smallint, p_day date, p_from timestamp with time zone, p_levers boolean)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'day', p_day,
        'leversOn', p_levers,
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game), 0),
        'rooms', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                     'room', r.room_kind,
                     'rtpBp', r.rtp_bp,
                     'bets', to_jsonb(r.bets),
                     'jackpot', (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 40 AND a.owner_id = p_game::bigint * 1000000000 + r.room_kind),
                     'seed', (SELECT j.seed FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = r.room_kind)) ORDER BY r.room_kind), '[]'::jsonb)
                    FROM game.banca_room AS r
                   WHERE r.game_id = p_game),
        'orders', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                      'id', o.id, 'room', o.room_kind, 'playerId', o.player_id, 'player', p.display_name, 'status', o.status,
                      'createdBy', o.created_by, 'note', o.note, 'createdAt', o.created_at, 'doneAt', o.done_at) ORDER BY o.id DESC), '[]'::jsonb)
                     FROM (SELECT * FROM game.banca_pop_order WHERE game_id = p_game ORDER BY id DESC LIMIT 20) AS o
                     JOIN identity.player AS p ON p.id = o.player_id),
        'desks', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                     'id', d.id, 'room', d.room_kind, 'openedAt', d.opened_at,
                     'seats', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                  'seat', s.seat, 'sessionId', s.id, 'playerId', s.player_id, 'player', p.display_name, 'bot', p.kind = 2,
                                  'buyIn', s.buy_in + s.top_ups, 'holds', s.buy_in + s.top_ups - s.staked + s.won + s.refunded,
                                  'staked', s.staked, 'won', s.won,
                                  'flying', (SELECT count(*) FROM game.banca_bullet AS b WHERE b.session_id = s.id AND b.outcome IS NULL),
                                  'openedAt', s.opened_at) ORDER BY s.seat), '[]'::jsonb)
                                FROM game.banca_session AS s
                                JOIN identity.player AS p ON p.id = s.player_id
                               WHERE s.desk_id = d.id AND s.status = 1)) ORDER BY d.room_kind, d.id), '[]'::jsonb)
                    FROM game.banca_desk AS d
                   WHERE d.game_id = p_game AND d.closed_at IS NULL AND EXISTS (SELECT 1 FROM game.banca_session AS s WHERE s.desk_id = d.id AND s.status = 1)),
        'today', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                     'room', t.room_kind, 'sessions', t.sessions, 'players', t.players, 'staked', t.staked, 'won', t.won,
                     'houseNet', t.staked - t.won) ORDER BY t.room_kind), '[]'::jsonb)
                    FROM (SELECT d.room_kind, count(*) AS sessions, count(DISTINCT s.player_id) AS players,
                                 coalesce(sum(s.staked - s.refunded), 0)::bigint AS staked, coalesce(sum(s.won), 0)::bigint AS won
                            FROM game.banca_session AS s
                            JOIN game.banca_desk AS d ON d.id = s.desk_id
                            JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
                           WHERE s.game_id = p_game AND s.opened_at >= p_from AND s.opened_at < p_from + interval '1 day'
                           GROUP BY d.room_kind) AS t),
        'pops', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                    'id', x.id, 'room', x.room_kind, 'cause', x.cause, 'player', p.display_name, 'bet', x.bet, 'amount', x.amount,
                    'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id DESC), '[]'::jsonb)
                   FROM (SELECT * FROM game.banca_pop WHERE game_id = p_game ORDER BY id DESC LIMIT 20) AS x
                   JOIN game.banca_session AS s ON s.id = x.session_id
                   JOIN identity.player AS p ON p.id = s.player_id));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_board(smallint, date, timestamptz, boolean) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_board(smallint, date, timestamptz, boolean) TO backoffice_app;
ALTER FUNCTION game.banca_admin_board(smallint, date, timestamptz, boolean) OWNER TO admin_board_reader;

CREATE FUNCTION game.banca_admin_day(p_game smallint, p_from timestamp with time zone, p_to timestamp with time zone)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH s AS (
        -- The sessions that may have played between the two instants: a session's batches are written while it is open.
        SELECT s.id, s.player_id, s.opened_at, d.room_kind
          FROM game.banca_session AS s
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         WHERE s.game_id = p_game AND s.opened_at < p_to AND (s.closed_at IS NULL OR s.closed_at >= p_from)
    ),
    b AS (
        SELECT s.room_kind, s.player_id, s.id AS session_id, b.written_at, b.shots, b.hits, b.caught,
               b.staked - b.refunded AS staked, b.won
          FROM s
          JOIN game.banca_batch AS b ON b.session_id = s.id
         WHERE b.written_at >= p_from AND b.written_at < p_to
    ),
    k AS (
        SELECT s.room_kind, k.fish_kind, k.bet, k.multiplier, k.won, k.via
          FROM s
          JOIN game.banca_kill AS k ON k.session_id = s.id
         WHERE k.killed_at >= p_from AND k.killed_at < p_to
    )
    SELECT jsonb_build_object(
        'from', p_from,
        'to', p_to,
        'now', clock_timestamp(),
        'rooms', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'room', r.room_kind,
                       'sessions', (SELECT count(*) FROM s WHERE s.room_kind = r.room_kind AND s.opened_at >= p_from),
                       'players', (SELECT count(DISTINCT b.player_id) FROM b WHERE b.room_kind = r.room_kind),
                       'shots', coalesce((SELECT sum(b.shots) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'hits', coalesce((SELECT sum(b.hits) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'caught', coalesce((SELECT sum(b.caught) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'staked', coalesce((SELECT sum(b.staked) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'won', coalesce((SELECT sum(b.won) FROM b WHERE b.room_kind = r.room_kind), 0)::bigint,
                       'rtpBp', r.rtp_bp) ORDER BY r.room_kind), '[]'::jsonb)
              FROM game.banca_room AS r
             WHERE r.game_id = p_game
        ),
        'series', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('at', t.at, 'staked', t.staked, 'won', t.won, 'shots', t.shots) ORDER BY t.at), '[]'::jsonb)
              FROM (SELECT p_from + make_interval(mins => floor(extract(epoch FROM b.written_at - p_from) / 600)::integer * 10) AS at,
                           sum(b.staked)::bigint AS staked, sum(b.won)::bigint AS won, sum(b.shots)::bigint AS shots
                      FROM b
                     GROUP BY 1) AS t
        ),
        'fish', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('kind', f.fish_kind, 'caught', f.caught, 'won', f.won, 'best', f.best) ORDER BY f.won DESC, f.fish_kind), '[]'::jsonb)
              FROM (SELECT k.fish_kind, count(*) AS caught, sum(k.won)::bigint AS won, max(k.multiplier) AS best FROM k GROUP BY k.fish_kind) AS f
        ),
        'awards', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('kind', a.kind, 'count', a.count, 'won', a.won) ORDER BY a.kind), '[]'::jsonb)
              FROM (SELECT w.kind, count(*) AS count, sum(w.won)::bigint AS won
                      FROM s
                      JOIN game.banca_award AS w ON w.session_id = s.id
                     WHERE w.won_at >= p_from AND w.won_at < p_to
                     GROUP BY w.kind) AS a
        ),
        'pops', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'id', x.id, 'room', x.room_kind, 'cause', x.cause, 'sessionId', x.session_id, 'playerId', p.id, 'player', p.display_name,
                       'username', p.username, 'bet', x.bet, 'amount', x.amount, 'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id DESC), '[]'::jsonb)
              FROM game.banca_pop AS x
              JOIN game.banca_session AS ss ON ss.id = x.session_id
              JOIN identity.player AS p ON p.id = ss.player_id
             WHERE x.game_id = p_game AND x.popped_at >= p_from AND x.popped_at < p_to
        ),
        'top', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'id', p.id, 'name', p.display_name, 'username', p.username, 'effLabel', coalesce(p.label, p.kind),
                       'sessions', t.sessions, 'shots', t.shots, 'staked', t.staked, 'won', t.won) ORDER BY t.staked DESC, p.id), '[]'::jsonb)
              FROM (SELECT b.player_id, count(DISTINCT b.session_id) AS sessions, sum(b.shots)::bigint AS shots,
                           sum(b.staked)::bigint AS staked, sum(b.won)::bigint AS won
                      FROM b
                     GROUP BY b.player_id
                     ORDER BY sum(b.staked) DESC
                     LIMIT 10) AS t
              JOIN identity.player AS p ON p.id = t.player_id
        ),
        'live', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('room', l.room_kind, 'desks', l.desks, 'seated', l.seated) ORDER BY l.room_kind), '[]'::jsonb)
              FROM (SELECT d.room_kind, count(DISTINCT d.id) AS desks, count(*) AS seated
                      FROM game.banca_session AS ss
                      JOIN game.banca_desk AS d ON d.id = ss.desk_id
                     WHERE ss.game_id = p_game AND ss.status = 1
                     GROUP BY d.room_kind) AS l
        ),
        'jackpots', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'room', j.room_kind,
                       'amount', (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 40 AND a.owner_id = p_game::bigint * 1000000000 + j.room_kind),
                       'seed', j.seed,
                       'contributeBp', j.contribute_bp) ORDER BY j.room_kind), '[]'::jsonb)
              FROM game.banca_jackpot AS j
             WHERE j.game_id = p_game
        ));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_day(smallint, timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_day(smallint, timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.banca_admin_day(smallint, timestamptz, timestamptz) OWNER TO admin_board_reader;

CREATE FUNCTION game.banca_admin_sessions(p_game smallint, p_from date, p_to date, p_room smallint, p_search text, p_offset integer, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH m AS (
        -- The columns one by one: the reader may not read a session's ticket or login.
        SELECT s.id, s.desk_id, s.seat, s.status, s.player_id, s.buy_in, s.top_ups, s.top_up_count, s.staked, s.won, s.refunded,
               s.cashed_out, s.batch_seq, s.business_day, s.opened_at, s.last_batch_at, s.closed_at,
               d.room_kind, p.display_name, p.username, coalesce(p.label, p.kind) AS eff_label
          FROM game.banca_session AS s
          JOIN game.banca_desk AS d ON d.id = s.desk_id
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.game_id = p_game
           AND s.business_day BETWEEN p_from AND p_to
           AND (p_room IS NULL OR d.room_kind = p_room)
           AND (p_search IS NULL
                OR p.username ILIKE '%' || p_search || '%'
                OR p.display_name ILIKE '%' || p_search || '%'
                OR p.id::text = p_search
                OR s.id::text = p_search)
    )
    SELECT jsonb_build_object(
        'total', (SELECT count(*) FROM m),
        'items', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', x.id, 'room', x.room_kind, 'deskId', x.desk_id, 'seat', x.seat, 'status', x.status,
                       'playerId', x.player_id, 'player', x.display_name, 'username', x.username, 'effLabel', x.eff_label,
                       'buyIn', x.buy_in, 'topUps', x.top_ups, 'topUpCount', x.top_up_count,
                       'staked', x.staked, 'won', x.won, 'refunded', x.refunded, 'cashedOut', x.cashed_out,
                       'holds', x.buy_in + x.top_ups - x.staked + x.won + x.refunded, 'batches', x.batch_seq,
                       'pops', (SELECT count(*) FROM game.banca_pop AS o WHERE o.session_id = x.id),
                       'day', x.business_day, 'openedAt', x.opened_at, 'lastBatchAt', x.last_batch_at, 'closedAt', x.closed_at)
                   ORDER BY x.id DESC)
              FROM (SELECT * FROM m ORDER BY m.id DESC OFFSET greatest(p_offset, 0) LIMIT least(greatest(p_limit, 1), 100)) AS x
        ), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_sessions(smallint, date, date, smallint, text, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_sessions(smallint, date, date, smallint, text, integer, integer) TO backoffice_app;
ALTER FUNCTION game.banca_admin_sessions(smallint, date, date, smallint, text, integer, integer) OWNER TO admin_board_reader;

-- One session in full, or null: no such session OF THE VERSION, or a compaction took it.
CREATE FUNCTION game.banca_admin_session(p_game smallint, p_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'id', s.id, 'room', d.room_kind, 'deskId', s.desk_id, 'seat', s.seat, 'status', s.status, 'day', s.business_day,
        'buyIn', s.buy_in, 'topUps', s.top_ups, 'topUpCount', s.top_up_count, 'staked', s.staked, 'won', s.won, 'refunded', s.refunded,
        'cashedOut', s.cashed_out, 'holds', s.buy_in + s.top_ups - s.staked + s.won + s.refunded, 'batches', s.batch_seq,
        'openedAt', s.opened_at, 'lastBatchAt', s.last_batch_at, 'closedAt', s.closed_at,
        'flying', (SELECT count(*) FROM game.banca_bullet AS u WHERE u.session_id = s.id AND u.outcome IS NULL),
        'player', jsonb_build_object(
            'id', p.id, 'name', p.display_name, 'username', p.username, 'kind', p.kind, 'effLabel', coalesce(p.label, p.kind),
            'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind IN (1, 2)), 0)::bigint,
            'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(p.id) AS pl), 0)::bigint,
            'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                    WHERE lg.player_id = p.id AND lg.ip IS NOT NULL
                    ORDER BY lg.last_used_at DESC
                    LIMIT 1)),
        'minutes', coalesce((
            SELECT jsonb_agg(jsonb_build_object('at', t.at, 'shots', t.shots, 'staked', t.staked, 'won', t.won) ORDER BY t.at)
              FROM (SELECT date_trunc('minute', b.written_at) AS at, sum(b.shots)::bigint AS shots,
                           sum(b.staked - b.refunded)::bigint AS staked, sum(b.won)::bigint AS won
                      FROM game.banca_batch AS b
                     WHERE b.session_id = s.id
                     GROUP BY 1) AS t
        ), '[]'::jsonb),
        'fish', coalesce((
            SELECT jsonb_agg(jsonb_build_object('kind', f.fish_kind, 'caught', f.caught, 'won', f.won, 'best', f.best) ORDER BY f.won DESC, f.fish_kind)
              FROM (SELECT k.fish_kind, count(*) AS caught, sum(k.won)::bigint AS won, max(k.multiplier) AS best
                      FROM game.banca_kill AS k
                     WHERE k.session_id = s.id
                     GROUP BY k.fish_kind) AS f
        ), '[]'::jsonb),
        'catches', coalesce((
            SELECT jsonb_agg(jsonb_build_object('kind', c.fish_kind, 'bet', c.bet, 'multiplier', c.multiplier, 'won', c.won, 'via', c.via, 'at', c.killed_at)
                             ORDER BY c.won DESC, c.killed_at)
              FROM (SELECT k.fish_kind, k.bet, k.multiplier, k.won, k.via, k.killed_at
                      FROM game.banca_kill AS k
                     WHERE k.session_id = s.id
                     ORDER BY k.won DESC, k.killed_at
                     LIMIT 20) AS c
        ), '[]'::jsonb),
        'levels', coalesce((
            SELECT jsonb_agg(jsonb_build_object('bet', l.bet, 'bullets', l.bullets) ORDER BY l.bet)
              FROM (SELECT u.bet, count(*) AS bullets FROM game.banca_bullet AS u WHERE u.session_id = s.id GROUP BY u.bet) AS l
        ), '[]'::jsonb),
        'pops', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', x.id, 'cause', x.cause, 'bet', x.bet, 'amount', x.amount, 'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id)
              FROM game.banca_pop AS x
             WHERE x.session_id = s.id
        ), '[]'::jsonb),
        'awards', coalesce((
            SELECT jsonb_agg(jsonb_build_object('kind', a.kind, 'count', a.count, 'won', a.won) ORDER BY a.kind)
              FROM (SELECT w.kind, count(*) AS count, sum(w.won)::bigint AS won FROM game.banca_award AS w WHERE w.session_id = s.id GROUP BY w.kind) AS a
        ), '[]'::jsonb),
        'lasers', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', z.id, 'bet', z.bet, 'budget', z.budget, 'status', z.status, 'spent', z.spent,
                                                'granted', z.granted_session_id = s.id, 'grantedAt', z.granted_at, 'endedAt', z.ended_at) ORDER BY z.id)
              FROM game.banca_laser AS z
             WHERE z.granted_session_id = s.id OR z.fired_session_id = s.id
        ), '[]'::jsonb),
        'guns', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', g.id, 'bet', g.bet, 'bullets', g.bullets, 'fired', g.fired, 'status', g.status,
                                                'grantedAt', g.granted_at, 'endedAt', g.ended_at) ORDER BY g.id)
              FROM game.banca_cannon AS g
             WHERE g.session_id = s.id
        ), '[]'::jsonb))
      FROM game.banca_session AS s
      JOIN game.banca_desk AS d ON d.id = s.desk_id
      JOIN identity.player AS p ON p.id = s.player_id
     WHERE s.id = p_id AND s.game_id = p_game;
$$;

REVOKE ALL ON FUNCTION game.banca_admin_session(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_session(smallint, bigint) TO backoffice_app;
ALTER FUNCTION game.banca_admin_session(smallint, bigint) OWNER TO admin_board_reader;

CREATE FUNCTION game.banca_admin_stats(p_game smallint, p_from date, p_to date)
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
         WHERE s.game_id = p_game AND s.business_day BETWEEN p_from AND p_to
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

REVOKE ALL ON FUNCTION game.banca_admin_stats(smallint, date, date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_stats(smallint, date, date) TO backoffice_app;
ALTER FUNCTION game.banca_admin_stats(smallint, date, date) OWNER TO admin_board_reader;

CREATE FUNCTION game.banca_admin_players(p_game smallint, p_from date, p_to date, p_search text, p_offset integer, p_limit integer)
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
         WHERE s.game_id = p_game AND s.business_day BETWEEN p_from AND p_to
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

REVOKE ALL ON FUNCTION game.banca_admin_players(smallint, date, date, text, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_players(smallint, date, date, text, integer, integer) TO backoffice_app;
ALTER FUNCTION game.banca_admin_players(smallint, date, date, text, integer, integer) OWNER TO admin_board_reader;
