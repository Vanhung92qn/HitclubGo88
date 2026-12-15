-- Hải Thần's (2400) room 4, "Đón Lộc Thần Tiền" (step P4b of the lane's plan, approved by the portal lead 15/12; docs/THIET-KE-BAN-CA.md
-- §2.9): the golden god (fish kind 79) and the silver god (39) each have a jackpot of their own in the same room — so a jackpot is no
-- longer one a room. V605's stamp (20261215106000) is the lane's block from the portal lead; V606 (20261215107000) validates what this
-- adds NOT VALID. On EVERY database, Sunwin's too (CLAUDE.md §9); 2400's switch stays CLOSED, and its code serves no desk of room 4 until
-- step P4c registers the room (BanCaHaiThanRules): this brings only the database's half.
--
-- What it brings:
--   * game.banca_jackpot.pot_kind: 0 the room's one jackpot (every row until now: 400's rooms 3 and 4, 2400's room 3), 79 the golden god's,
--     39 the silver god's — those two of 2400's room 4 alone, by CHECK. The key becomes (game_id, room_kind, pot_kind). Its account
--     (JackpotReal) is owned by game × 10^9 + pot × 1 000 + room (BanCaGame.JackpotOwnerOf): every existing owner is unchanged (pot 0).
--   * game.banca_jackpot.full_at: the ceiling of a god's jackpot (the lead's Q5 = B, "đầy ở X"): a batch puts its bullets' share in as far as
--     the jackpot, read under its lock, has room for (BossJackpots.CappedContribution), the rest stays the house's. Null for pot 0: no
--     ceiling. Its one source: jpifn and the admin read it here.
--   * pot_kind on what names a jackpot — game.banca_virtual_board, game.banca_pop_order, game.banca_pop — DEFAULT 0, their keys and foreign
--     keys of three columns (four for a pop's order). The DEFAULT keeps the deploy's window right (a host before P4b inserts a pop without
--     it: always its room's pot 0, as V590's game_id DEFAULT 400) and stays: ck_banca_pop_cause makes a god's pop without its pot fail
--     loudly.
--   * A pop's causes 4 (the golden god's) and 5 (the silver god's), each of its pot; a god's visit pops once a desk (uq_banca_pop_god).
--   * game.banca_award kind 5, a golden god's item: ordinal its ItemID 1..7, multiplier the item's (×2 ×4 ×10 ×20 ×40 ×60 ×100), won =
--     bet × multiplier. The CHECK is added NOT VALID (game.banca_award is Sunwin's large table): V606 validates it.
--   * 2400's room 4: its row of game.banca_room (the seven levels of its room 3, return 96%), its two jackpots (golden seed 10 000 000 full at
--     80 000 000, silver seed 2 000 000 full at 10 000 000, each 1% of a bullet), their virtual boards (off). Refused if a 2400 desk of room
--     4 exists or either jackpot's account holds an entry (none can: no code opens such a desk, no key seeds such an account).
--   * The admin's functions that name a jackpot: under their V591 signatures they act on pot 0 (what the page knows), with ON CONFLICT on
--     the keys of three columns; each lever gets an overload with p_pot after p_room, for the gods' jackpots (the page's step P4d). The
--     readers return each room's pots. Same owners, SECURITY DEFINER, search_path, executable by backoffice_app alone.
--
-- Live-safe as the game's tables go: the new columns come with a constant default (kept in the catalog: no rewrite); the keys, CHECKs and
-- foreign keys are built on tables of a few rows (jackpots, boards) and on Bắn Cá's pops and pop orders (a row a pop, a row an order),
-- each scanned once; the award CHECK reads no row (NOT VALID). Every table it alters is locked until it commits — a batch that pops, an
-- admin's order wait for its short rest. Each lock is asked under the migrator's lock timeout (LiveMigration sets lock_timeout for every
-- migration): held by a host, the migration gives way (55P03) or is a deadlock's victim (40P01), is rolled back whole and tried again.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.banca_desk WHERE game_id = 2400 AND room_kind = 4) THEN
        RAISE EXCEPTION 'V605: a desk of Ban Ca 2400 room 4 exists; its room and jackpots come before any desk of it'
            USING ERRCODE = 'P0001';
    END IF;

    IF EXISTS (SELECT 1 FROM ledger.account WHERE kind = 40 AND owner_id IN (2400000079004, 2400000039004) AND entry_seq > 0) THEN
        RAISE EXCEPTION 'V605: a god''s jackpot of Ban Ca 2400 (owner 2400000079004 or 2400000039004) holds entries before its row'
            USING ERRCODE = 'P0001';
    END IF;
END
$$;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The foreign keys that name a jackpot by its room go first: each comes back below on (game_id, room_kind, pot_kind).
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_pop DROP CONSTRAINT fk_banca_pop_jackpot;
ALTER TABLE game.banca_pop DROP CONSTRAINT fk_banca_pop_order;
ALTER TABLE game.banca_pop_order DROP CONSTRAINT fk_banca_pop_order_jackpot;
ALTER TABLE game.banca_virtual_board DROP CONSTRAINT fk_banca_virtual_board_jackpot;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The jackpots: one a version's room's pot; the gods' two of 2400's room 4 alone, each with its ceiling above its seed.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_jackpot ADD COLUMN pot_kind smallint NOT NULL DEFAULT 0;
ALTER TABLE game.banca_jackpot ADD COLUMN full_at bigint;
ALTER TABLE game.banca_jackpot DROP CONSTRAINT banca_jackpot_pkey;
ALTER TABLE game.banca_jackpot ADD CONSTRAINT banca_jackpot_pkey PRIMARY KEY (game_id, room_kind, pot_kind);
ALTER TABLE game.banca_jackpot ADD CONSTRAINT ck_banca_jackpot_pot CHECK (
    (pot_kind = 0 AND full_at IS NULL AND NOT (game_id = 2400 AND room_kind = 4))
    OR (pot_kind IN (39, 79) AND game_id = 2400 AND room_kind = 4 AND full_at > seed AND full_at <= 9007199254740991));

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The virtual pops' switch: one a jackpot.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_virtual_board ADD COLUMN pot_kind smallint NOT NULL DEFAULT 0;
ALTER TABLE game.banca_virtual_board DROP CONSTRAINT banca_virtual_board_pkey;
ALTER TABLE game.banca_virtual_board ADD CONSTRAINT banca_virtual_board_pkey PRIMARY KEY (game_id, room_kind, pot_kind);
ALTER TABLE game.banca_virtual_board ADD CONSTRAINT fk_banca_virtual_board_jackpot
    FOREIGN KEY (game_id, room_kind, pot_kind) REFERENCES game.banca_jackpot (game_id, room_kind, pot_kind);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The admin's pop orders: of a jackpot, one pending a jackpot.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_pop_order ADD COLUMN pot_kind smallint NOT NULL DEFAULT 0;
ALTER TABLE game.banca_pop_order ADD CONSTRAINT fk_banca_pop_order_jackpot
    FOREIGN KEY (game_id, room_kind, pot_kind) REFERENCES game.banca_jackpot (game_id, room_kind, pot_kind);
ALTER TABLE game.banca_pop_order DROP CONSTRAINT uq_banca_pop_order_room;
ALTER TABLE game.banca_pop_order ADD CONSTRAINT uq_banca_pop_order_room UNIQUE (id, game_id, room_kind, pot_kind);
DROP INDEX game.uq_banca_pop_order_pending;
CREATE UNIQUE INDEX uq_banca_pop_order_pending ON game.banca_pop_order (game_id, room_kind, pot_kind) WHERE status = 1;

-- What an order was made with never changes — its pot now among it.
CREATE OR REPLACE FUNCTION game.banca_pop_order_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.room_kind, NEW.pot_kind, NEW.player_id, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.room_kind, OLD.pot_kind, OLD.player_id, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'banca pop order %: what it was made with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_pop_order_guard';
    END IF;

    IF OLD.status <> 1 AND (NEW.status, NEW.session_id, NEW.done_at) IS DISTINCT FROM (OLD.status, OLD.session_id, OLD.done_at) THEN
        RAISE EXCEPTION 'banca pop order %: an order moves once', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_pop_order_guard';
    END IF;

    RETURN NEW;
END;
$$;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The pops: of their jackpot; the order one carries out, of the same jackpot; a cause of its pot; a god's visit once a desk.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_pop ADD COLUMN pot_kind smallint NOT NULL DEFAULT 0;
ALTER TABLE game.banca_pop ADD CONSTRAINT fk_banca_pop_jackpot
    FOREIGN KEY (game_id, room_kind, pot_kind) REFERENCES game.banca_jackpot (game_id, room_kind, pot_kind);
ALTER TABLE game.banca_pop ADD CONSTRAINT fk_banca_pop_order
    FOREIGN KEY (pop_order, game_id, room_kind, pot_kind) REFERENCES game.banca_pop_order (id, game_id, room_kind, pot_kind);
-- 1 the dragon's seventh ball · 2 the frog's last stage · 3 the frog's critical shot · 4 the golden god · 5 the silver god. Which version
-- has which is the foreign key's: 2400 has no pot 0 in room 4 (no frog), 400 no god's pot.
ALTER TABLE game.banca_pop DROP CONSTRAINT ck_banca_pop_cause;
ALTER TABLE game.banca_pop ADD CONSTRAINT ck_banca_pop_cause CHECK (
    (room_kind = 3 AND cause = 1 AND pot_kind = 0)
    OR (room_kind = 4 AND cause IN (2, 3) AND pot_kind = 0)
    OR (room_kind = 4 AND cause = 4 AND pot_kind = 79)
    OR (room_kind = 4 AND cause = 5 AND pot_kind = 39));
-- A god's visit pops once a desk, as the dragon's (uq_banca_pop_dragon): the second seat's pop of it stands not (ON CONFLICT DO NOTHING).
CREATE UNIQUE INDEX uq_banca_pop_god ON game.banca_pop (desk_id, boss_fish_id) WHERE cause IN (4, 5);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The awards: kind 5, a golden god's item (V601's kinds as they were).
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_award
    DROP CONSTRAINT ck_banca_award_kind,
    ADD CONSTRAINT ck_banca_award_kind CHECK (
        (kind = 1 AND ordinal BETWEEN 1 AND 6 AND chance_bp BETWEEN 1 AND 10000 AND rtp_bp BETWEEN 0 AND 10000 AND multiplier IS NULL
                  AND won = (rtp_bp * bet) / chance_bp)
        OR (kind = 2 AND ordinal = 1 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier BETWEEN 3 AND 5 AND won = bet * multiplier)
        OR (kind = 3 AND ordinal = 1 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 60 AND won = 0)
        OR (kind = 3 AND ordinal = 2 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 140 AND won = bet * multiplier)
        OR (kind = 3 AND ordinal = 3 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 220 AND won = bet * multiplier)
        OR (kind = 4 AND chance_bp IS NULL AND rtp_bp IS NULL AND won = bet * multiplier
                     AND ((ordinal = 1 AND multiplier BETWEEN 2 AND 10) OR (ordinal = 5 AND multiplier = 120) OR (ordinal = 4 AND multiplier = 90)
                          OR (ordinal = 2 AND multiplier = 60) OR (ordinal = 3 AND multiplier = 30)))
        OR (kind = 5 AND chance_bp IS NULL AND rtp_bp IS NULL AND won = bet * multiplier AND ordinal BETWEEN 1 AND 7
                     AND multiplier = (ARRAY[2, 4, 10, 20, 40, 60, 100])[ordinal])) NOT VALID;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- 2400's room 4: its levels as its room 3's, written as values (V600); its two gods' jackpots and their boards (off).
-- ---------------------------------------------------------------------------------------------------------------------------------

INSERT INTO game.banca_room (game_id, room_kind, bets, rtp_bp, updated_at)
VALUES (2400, 4, '{1000,2000,5000,10000,20000,50000,100000}', 9600, now());

INSERT INTO game.banca_jackpot (game_id, room_kind, pot_kind, seed, contribute_bp, full_at)
VALUES (2400, 4, 79, 10000000, 100, 80000000),
       (2400, 4, 39, 2000000, 100, 10000000);

INSERT INTO game.banca_virtual_board (game_id, room_kind, pot_kind, enabled, changed_at, changed_by)
VALUES (2400, 4, 79, false, now(), 'migration V605'),
       (2400, 4, 39, false, now(), 'migration V605');

-- ---------------------------------------------------------------------------------------------------------------------------------
-- Privileges: the pot where a role reads or writes a row by its key.
-- ---------------------------------------------------------------------------------------------------------------------------------

-- The runtime writes a pop's pot (it reads the jackpots, the boards and the orders whole: V343, V346, V347).
GRANT INSERT (pot_kind) ON game.banca_pop TO platform_app;
-- The levers' setter and the orders' writer: a jackpot by its pot.
GRANT SELECT (pot_kind) ON game.banca_jackpot TO result_setter;
GRANT SELECT (pot_kind) ON game.banca_jackpot TO jackpot_asker;
GRANT SELECT (pot_kind), INSERT (pot_kind) ON game.banca_pop_order TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The admin's levers (V591's signatures: pot 0, what the page knows; ON CONFLICT on the new keys). A room whose only jackpots are gods'
-- has no pot 0: refused by name, as a room without a jackpot.
-- ---------------------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.admin_order_banca_pop(p_game smallint, p_room smallint, p_player bigint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room AND j.pot_kind = 0) THEN
        RAISE EXCEPTION 'banca game % has no jackpot room %', p_game, p_room USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    INSERT INTO game.banca_pop_order (game_id, room_kind, pot_kind, player_id, created_by, note)
    VALUES (p_game, p_room, 0, p_player, p_by, p_note)
    ON CONFLICT (game_id, room_kind, pot_kind) WHERE status = 1 DO NOTHING
    RETURNING id INTO v_id;
    RETURN v_id;
END;
$$;

CREATE OR REPLACE FUNCTION game.admin_cancel_banca_pop(p_game smallint, p_room smallint)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room AND j.pot_kind = 0) THEN
        RAISE EXCEPTION 'banca game % has no jackpot room %', p_game, p_room USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    UPDATE game.banca_pop_order SET status = 3, done_at = clock_timestamp()
     WHERE game_id = p_game AND room_kind = p_room AND pot_kind = 0 AND status = 1
    RETURNING id INTO v_id;
    RETURN v_id;
END;
$$;

CREATE OR REPLACE FUNCTION game.admin_set_banca_virtual_board(p_game smallint, p_room smallint, p_enabled boolean, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room AND j.pot_kind = 0) THEN
        RAISE EXCEPTION 'banca game % has no jackpot room %', p_game, p_room USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    INSERT INTO game.banca_virtual_board (game_id, room_kind, pot_kind, enabled, changed_at, changed_by)
    VALUES (p_game, p_room, 0, p_enabled, clock_timestamp(), p_by)
    ON CONFLICT (game_id, room_kind, pot_kind) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by;
    RETURN true;
END;
$$;

-- The same levers on a jackpot named by its pot (a god's: 79, 39; or 0), refused by name when the version's room has no such pot.
CREATE FUNCTION game.admin_order_banca_pop(p_game smallint, p_room smallint, p_pot smallint, p_player bigint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room AND j.pot_kind = p_pot) THEN
        RAISE EXCEPTION 'banca game % room % has no jackpot %', p_game, p_room, p_pot USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    INSERT INTO game.banca_pop_order (game_id, room_kind, pot_kind, player_id, created_by, note)
    VALUES (p_game, p_room, p_pot, p_player, p_by, p_note)
    ON CONFLICT (game_id, room_kind, pot_kind) WHERE status = 1 DO NOTHING
    RETURNING id INTO v_id;
    RETURN v_id;
END;
$$;

CREATE FUNCTION game.admin_cancel_banca_pop(p_game smallint, p_room smallint, p_pot smallint)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room AND j.pot_kind = p_pot) THEN
        RAISE EXCEPTION 'banca game % room % has no jackpot %', p_game, p_room, p_pot USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    UPDATE game.banca_pop_order SET status = 3, done_at = clock_timestamp()
     WHERE game_id = p_game AND room_kind = p_room AND pot_kind = p_pot AND status = 1
    RETURNING id INTO v_id;
    RETURN v_id;
END;
$$;

CREATE FUNCTION game.admin_set_banca_virtual_board(p_game smallint, p_room smallint, p_pot smallint, p_enabled boolean, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = p_room AND j.pot_kind = p_pot) THEN
        RAISE EXCEPTION 'banca game % room % has no jackpot %', p_game, p_room, p_pot USING ERRCODE = 'no_data_found', CONSTRAINT = 'banca_room_of_game';
    END IF;

    INSERT INTO game.banca_virtual_board (game_id, room_kind, pot_kind, enabled, changed_at, changed_by)
    VALUES (p_game, p_room, p_pot, p_enabled, clock_timestamp(), p_by)
    ON CONFLICT (game_id, room_kind, pot_kind) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by;
    RETURN true;
END;
$$;

REVOKE ALL ON FUNCTION game.admin_order_banca_pop(smallint, smallint, smallint, bigint, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_cancel_banca_pop(smallint, smallint, smallint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_banca_virtual_board(smallint, smallint, smallint, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_banca_pop(smallint, smallint, smallint, bigint, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_cancel_banca_pop(smallint, smallint, smallint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_banca_virtual_board(smallint, smallint, smallint, boolean, text) TO backoffice_app;
ALTER FUNCTION game.admin_order_banca_pop(smallint, smallint, smallint, bigint, text, text) OWNER TO jackpot_asker;
ALTER FUNCTION game.admin_cancel_banca_pop(smallint, smallint, smallint) OWNER TO jackpot_asker;
ALTER FUNCTION game.admin_set_banca_virtual_board(smallint, smallint, smallint, boolean, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The readers (V591's signatures): each room's jackpots by pot. A room keeps its 'jackpot' and 'seed' of pot 0 (null in a room whose
-- jackpots are gods'), and gains 'pots': each of its jackpots with its pot, what its account holds, its seed and its ceiling.
-- ---------------------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.admin_banca_virtual_board(p_game smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'room', v.room_kind,
               'pot', v.pot_kind,
               'enabled', v.enabled,
               'changedAt', v.changed_at,
               'changedBy', v.changed_by) ORDER BY v.room_kind, v.pot_kind), '[]'::jsonb)
      FROM game.banca_virtual_board AS v
     WHERE v.game_id = p_game;
$$;

CREATE OR REPLACE FUNCTION game.banca_admin_board(p_game smallint, p_day date, p_from timestamp with time zone, p_levers boolean)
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
                     'seed', (SELECT j.seed FROM game.banca_jackpot AS j WHERE j.game_id = p_game AND j.room_kind = r.room_kind AND j.pot_kind = 0),
                     'pots', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                 'pot', j.pot_kind,
                                 'jackpot', (SELECT a.balance FROM ledger.account AS a
                                              WHERE a.kind = 40 AND a.owner_id = p_game::bigint * 1000000000 + j.pot_kind::bigint * 1000 + j.room_kind),
                                 'seed', j.seed,
                                 'fullAt', j.full_at) ORDER BY j.pot_kind), '[]'::jsonb)
                                FROM game.banca_jackpot AS j
                               WHERE j.game_id = p_game AND j.room_kind = r.room_kind)) ORDER BY r.room_kind), '[]'::jsonb)
                    FROM game.banca_room AS r
                   WHERE r.game_id = p_game),
        'orders', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                      'id', o.id, 'room', o.room_kind, 'pot', o.pot_kind, 'playerId', o.player_id, 'player', p.display_name, 'status', o.status,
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
                    'id', x.id, 'room', x.room_kind, 'pot', x.pot_kind, 'cause', x.cause, 'player', p.display_name, 'bet', x.bet, 'amount', x.amount,
                    'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id DESC), '[]'::jsonb)
                   FROM (SELECT * FROM game.banca_pop WHERE game_id = p_game ORDER BY id DESC LIMIT 20) AS x
                   JOIN game.banca_session AS s ON s.id = x.session_id
                   JOIN identity.player AS p ON p.id = s.player_id));
$$;

CREATE OR REPLACE FUNCTION game.banca_admin_day(p_game smallint, p_from timestamp with time zone, p_to timestamp with time zone)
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
                       'id', x.id, 'room', x.room_kind, 'pot', x.pot_kind, 'cause', x.cause, 'sessionId', x.session_id, 'playerId', p.id,
                       'player', p.display_name, 'username', p.username, 'bet', x.bet, 'amount', x.amount, 'ordered', x.pop_order IS NOT NULL,
                       'at', x.popped_at) ORDER BY x.id DESC), '[]'::jsonb)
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
                       'pot', j.pot_kind,
                       'amount', (SELECT a.balance FROM ledger.account AS a
                                   WHERE a.kind = 40 AND a.owner_id = p_game::bigint * 1000000000 + j.pot_kind::bigint * 1000 + j.room_kind),
                       'seed', j.seed,
                       'fullAt', j.full_at,
                       'contributeBp', j.contribute_bp) ORDER BY j.room_kind, j.pot_kind), '[]'::jsonb)
              FROM game.banca_jackpot AS j
             WHERE j.game_id = p_game
        ));
$$;
