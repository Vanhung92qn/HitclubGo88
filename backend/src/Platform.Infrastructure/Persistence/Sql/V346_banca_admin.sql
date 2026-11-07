-- Bắn Cá's levers and its admin page (docs/THIET-KE-BAN-CA.md §11; plan step I — levers allowed by TINH-NANG-CHO-PHEP.md, not asked
-- again). The order a hit is decided in: an admin's pop order > the auto-lose dial > the room's return > the cryptographic draw; the
-- hosts apply the levers only while public sign-up is closed, and a lever they cannot read forces nothing (rule 16).
--
--   * A room's return ("set %"): game.banca_room.rtp_bp, set by game.admin_set_banca_rtp (result_setter). The hosts read the rooms
--     again every ten seconds (BanCaDesk): the next hits are decided at it.
--   * Auto lose %: the shared dial game.result_control (game 400, GameAutoLoseAdmin): a hit that would pay draws against it first.
--   * game.banca_pop_order: the admin's order that a player pop a room's jackpot (one pending a room). The player's next pop of that
--     room is certain — the dragon: its balls drop at every hit, the seventh pops; the frog: its next hit pops — and takes the order
--     in the popping batch's transaction (game.banca_pop.pop_order). Made by game.admin_order_banca_pop, cancelled by
--     game.admin_cancel_banca_pop (jackpot_asker's).
--   * game.banca_admin_board: the page's board as one JSON document (admin_board_reader's): the rooms and their jackpots, the dial,
--     the pending orders, the open desks and their seats, the people's (kind <> 2) sessions of the business day by room, the
--     latest pops.
--
-- Live: a new table, its guard and indexes; on game.banca_pop a nullable column with a foreign key to the new, empty table (validated
-- over a column that is all null); functions and grants.

CREATE TABLE game.banca_pop_order (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    room_kind  smallint    NOT NULL REFERENCES game.banca_jackpot (room_kind),
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    -- 1 pending · 2 taken by a pop of the player (session_id says which) · 3 cancelled.
    status     smallint    NOT NULL DEFAULT 1,
    session_id bigint,
    created_by text        NOT NULL,
    note       text,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    done_at    timestamptz,
    CONSTRAINT ck_banca_pop_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_banca_pop_order_taken CHECK ((status = 2) = (session_id IS NOT NULL)),
    CONSTRAINT ck_banca_pop_order_done CHECK ((status = 1) = (done_at IS NULL)),
    CONSTRAINT ck_banca_pop_order_by CHECK (length(created_by) BETWEEN 1 AND 100 AND (note IS NULL OR length(note) <= 200))
);

-- One pending order a room.
CREATE UNIQUE INDEX uq_banca_pop_order_pending ON game.banca_pop_order (room_kind) WHERE status = 1;
CREATE INDEX ix_banca_pop_order_recent ON game.banca_pop_order (created_at DESC);

-- An order moves once — pending to taken or to cancelled — and what it was made with never changes. Only checks NEW: no side effect.
CREATE FUNCTION game.banca_pop_order_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.room_kind, NEW.player_id, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.room_kind, OLD.player_id, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'banca pop order %: what it was made with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_pop_order_guard';
    END IF;

    IF OLD.status <> 1 AND (NEW.status, NEW.session_id, NEW.done_at) IS DISTINCT FROM (OLD.status, OLD.session_id, OLD.done_at) THEN
        RAISE EXCEPTION 'banca pop order %: an order moves once', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_pop_order_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_banca_pop_order_guard
    BEFORE UPDATE ON game.banca_pop_order
    FOR EACH ROW EXECUTE FUNCTION game.banca_pop_order_guard();

-- The order a pop took (null: a pop of the draw).
ALTER TABLE game.banca_pop ADD COLUMN pop_order bigint;
ALTER TABLE game.banca_pop ADD CONSTRAINT fk_banca_pop_order FOREIGN KEY (pop_order) REFERENCES game.banca_pop_order (id);
CREATE UNIQUE INDEX uq_banca_pop_pop_order ON game.banca_pop (pop_order) WHERE pop_order IS NOT NULL;

-- The game host: reads the pending orders of its rooms, takes one in the popping batch, writes it on the pop.
GRANT SELECT ON game.banca_pop_order TO platform_app;
GRANT UPDATE (status, session_id, done_at) ON game.banca_pop_order TO platform_app;
GRANT INSERT (pop_order) ON game.banca_pop TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- A room's return: what its hits are decided at (parts of ten thousand). Its new value, or null: no such room.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_banca_rtp(p_room smallint, p_rtp_bp integer)
    RETURNS integer
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.banca_room SET rtp_bp = p_rtp_bp WHERE room_kind = p_room RETURNING rtp_bp;
$$;

REVOKE ALL ON FUNCTION game.admin_set_banca_rtp(smallint, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_banca_rtp(smallint, integer) TO backoffice_app;
GRANT SELECT (room_kind, rtp_bp), UPDATE (rtp_bp) ON game.banca_room TO result_setter;
ALTER FUNCTION game.admin_set_banca_rtp(smallint, integer) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- An order that a player pop a room's jackpot: its id, or null — the room has one pending already (cancel it first).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_order_banca_pop(p_room smallint, p_player bigint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.banca_pop_order (room_kind, player_id, created_by, note)
    VALUES (p_room, p_player, p_by, p_note)
    ON CONFLICT (room_kind) WHERE status = 1 DO NOTHING
    RETURNING id;
$$;

-- The room's pending order cancelled: its id, or null — none was pending (a pop took it already, or there was none).
CREATE FUNCTION game.admin_cancel_banca_pop(p_room smallint)
    RETURNS bigint
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.banca_pop_order SET status = 3, done_at = clock_timestamp() WHERE room_kind = p_room AND status = 1 RETURNING id;
$$;

REVOKE ALL ON FUNCTION game.admin_order_banca_pop(smallint, bigint, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_cancel_banca_pop(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_banca_pop(smallint, bigint, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_cancel_banca_pop(smallint) TO backoffice_app;
GRANT SELECT (id, room_kind, status), INSERT (room_kind, player_id, created_by, note), UPDATE (status, done_at) ON game.banca_pop_order TO jackpot_asker;
GRANT USAGE ON SCHEMA identity TO jackpot_asker;
GRANT SELECT (id) ON identity.player TO jackpot_asker;
GRANT SELECT (room_kind) ON game.banca_jackpot TO jackpot_asker;
ALTER FUNCTION game.admin_order_banca_pop(smallint, bigint, text, text) OWNER TO jackpot_asker;
ALTER FUNCTION game.admin_cancel_banca_pop(smallint) OWNER TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------
-- The page's board, for the business day [p_from, p_from + 1 day) (BusinessCalendar, rule 14): one JSON document.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.banca_admin_board(p_day date, p_from timestamptz, p_levers boolean)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'day', p_day,
        'leversOn', p_levers,
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = 400), 0),
        'rooms', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                     'room', r.room_kind,
                     'rtpBp', r.rtp_bp,
                     'bets', to_jsonb(r.bets),
                     'jackpot', (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 40 AND a.owner_id = 400000000000 + r.room_kind),
                     'seed', (SELECT j.seed FROM game.banca_jackpot AS j WHERE j.room_kind = r.room_kind)) ORDER BY r.room_kind), '[]'::jsonb)
                    FROM game.banca_room AS r),
        'orders', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                      'id', o.id, 'room', o.room_kind, 'playerId', o.player_id, 'player', p.display_name, 'status', o.status,
                      'createdBy', o.created_by, 'note', o.note, 'createdAt', o.created_at, 'doneAt', o.done_at) ORDER BY o.id DESC), '[]'::jsonb)
                     FROM (SELECT * FROM game.banca_pop_order ORDER BY id DESC LIMIT 20) AS o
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
                   WHERE d.closed_at IS NULL AND EXISTS (SELECT 1 FROM game.banca_session AS s WHERE s.desk_id = d.id AND s.status = 1)),
        'today', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                     'room', t.room_kind, 'sessions', t.sessions, 'players', t.players, 'staked', t.staked, 'won', t.won,
                     'houseNet', t.staked - t.won) ORDER BY t.room_kind), '[]'::jsonb)
                    FROM (SELECT d.room_kind, count(*) AS sessions, count(DISTINCT s.player_id) AS players,
                                 coalesce(sum(s.staked - s.refunded), 0)::bigint AS staked, coalesce(sum(s.won), 0)::bigint AS won
                            FROM game.banca_session AS s
                            JOIN game.banca_desk AS d ON d.id = s.desk_id
                            JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
                           WHERE s.opened_at >= p_from AND s.opened_at < p_from + interval '1 day'
                           GROUP BY d.room_kind) AS t),
        'pops', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                    'id', x.id, 'room', x.room_kind, 'cause', x.cause, 'player', p.display_name, 'bet', x.bet, 'amount', x.amount,
                    'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id DESC), '[]'::jsonb)
                   FROM (SELECT * FROM game.banca_pop ORDER BY id DESC LIMIT 20) AS x
                   JOIN game.banca_session AS s ON s.id = x.session_id
                   JOIN identity.player AS p ON p.id = s.player_id));
$$;

REVOKE ALL ON FUNCTION game.banca_admin_board(date, timestamptz, boolean) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.banca_admin_board(date, timestamptz, boolean) TO backoffice_app;
GRANT SELECT ON game.banca_room, game.banca_jackpot, game.banca_pop_order, game.banca_pop TO admin_board_reader;
-- Not a desk's seed (its fish world): what the board shows of it.
GRANT SELECT (id, room_kind, opened_at, closed_at) ON game.banca_desk TO admin_board_reader;
GRANT SELECT (id, seat, desk_id, player_id, status, buy_in, top_ups, staked, won, refunded, opened_at) ON game.banca_session TO admin_board_reader;
GRANT SELECT (session_id, outcome) ON game.banca_bullet TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;
GRANT USAGE ON SCHEMA identity TO admin_board_reader;
GRANT SELECT (id, display_name, kind) ON identity.player TO admin_board_reader;
GRANT USAGE ON SCHEMA ledger TO admin_board_reader;
GRANT SELECT (kind, owner_id, balance) ON ledger.account TO admin_board_reader;
ALTER FUNCTION game.banca_admin_board(date, timestamptz, boolean) OWNER TO admin_board_reader;
