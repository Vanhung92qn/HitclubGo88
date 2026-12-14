-- Bắn Cá's rooms, jackpots and levers keyed by VERSION (step B2a of the lane's plan; docs/cong/go88/HOP-DONG-BAN-CA.md): beside Thiềm Thừ
-- (400, Sunwin's) comes Hải Thần (2400, the gen-B portals' ktek_fish_1999; the canonical id the lead registered, docs/cong/README.md §5).
-- The family's tables are one for every version (CLAUDE.md §2: the family's tables carry game_id); until now the rooms, their jackpots,
-- the pop orders, the virtual pops' switch and the guests' switch were one row a room — or one row — for 400 alone. V590's stamp
-- (20261214060000) comes from the portal lead's reserve, after Phỏm's V579 (20261214055000): test databases apply them in production's order.
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals (CLAUDE.md §9). Version 2400 comes in CLOSED (its switch): no
-- host serves it yet (its rules come with step B3, its wire with step B4), and a session's INSERT asks the switch in the same statement.
--
-- What it brings:
--   * game_id on game.banca_room, banca_jackpot, banca_virtual_board, banca_bot_settings (their keys become (game_id, room_kind), the
--     guests' switch one row a version), banca_pop_order, banca_pop and banca_pop_kept; the existing rows are 400's.
--   * Each row bound to its version by the database, not by the code: a desk's room is its version's (desk → room), a jackpot its
--     version's room's, an order, a pop and a virtual board their version's jackpot's; a session and a pop are of their desk's version
--     (session (desk_id, game_id) and pop (desk_id, game_id) → desk (id, game_id), which a UNIQUE (id, game_id) makes a key), a pop that
--     carries out an order is of the order's version and room. A desk never changes its version: trg_banca_desk_guard (V340).
--   * Version 2400's rows: rooms 1 and 3, room 3's jackpot, its virtual board and the guests' switch — each the SAME as 400's in every
--     column a host reads, game_id aside (and the guests' switch's id, below); their marks of who changed them and when are this
--     migration's, not a copy of an operator's word on 400 (the review of V590). No room 4 for 2400: its desks there are refused (desk → room) until room
--     4 (Đón Lộc Thần Tiền) has its own design. Its seven bullet levels (the gen-B client's) come with step B3, in a migration of their
--     own. Its switch, closed, and its row of game.session_game.
--   * The admin's functions (V346–V349) replaced with 400 PINNED: what the admin page reads and sets stays Thiềm Thừ's. Version 2400 on
--     the page is step B2b's.
--   * ledger.compact_rounds replaced: a batch keeps its pops' version in game.banca_pop_kept.
--
-- The deploy's window: while this migrates and until every host runs B2a's code, the hosts of the code before it run beside it. They
-- read these tables by room alone, never by version: each 2400 row is a copy of 400's, so whichever of the two such a read finds says
-- the same; no 2400 desk, session, order or pop can exist (the switch is closed, the admin's functions pin 400); a pop an old host
-- writes names no version and is 400's (banca_pop.game_id DEFAULT 400; the foreign key to its desk holds it); the old hosts read the
-- guests' switch by id 1, which 400's row keeps (2400's has none). The lane's list of those reads, statement by statement, and what each
-- does with two rows, is in docs/NHAT-KY.md (B2a). What stays only for that window — the DEFAULT on banca_pop.game_id and the column
-- id of banca_bot_settings — goes with V591, in a deploy of its own after this one.
--
-- Not while a compaction runs (as V509, V555, V581): the compactor's advisory lock (LedgerCompactor.LockKey), taken FIRST, makes this
-- wait for a run in progress and refuses one that would start meanwhile, until this commits — it adds a column to game.banca_pop_kept and
-- replaces ledger.compact_rounds.
--
-- Live-safe as the game's tables go: no table is rewritten (the columns come with a constant default, which PostgreSQL keeps in the
-- catalog); the keys, CHECKs and foreign keys are built on tables of a few rows (rooms, jackpots, boards, the switch) and on Bắn Cá's
-- desks, sessions, pops and orders, each scanned once. Every table it alters is locked until it commits: a batch, an opening or a close
-- of a session waits for its short rest. Each lock is asked under the migrator's lock timeout (LiveMigration): held by a host, the
-- migration gives way (55P03) or is a deadlock's victim (40P01), is rolled back whole and tried again.
SELECT pg_advisory_xact_lock(4850180330788967473);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The keys that name a room alone go first: each comes back below on (game_id, room_kind).
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_pop DROP CONSTRAINT banca_pop_room_kind_fkey;
ALTER TABLE game.banca_pop DROP CONSTRAINT fk_banca_pop_order;
ALTER TABLE game.banca_pop_order DROP CONSTRAINT banca_pop_order_room_kind_fkey;
ALTER TABLE game.banca_virtual_board DROP CONSTRAINT banca_virtual_board_room_kind_fkey;
ALTER TABLE game.banca_jackpot DROP CONSTRAINT banca_jackpot_room_kind_fkey;
ALTER TABLE game.banca_desk DROP CONSTRAINT banca_desk_room_kind_fkey;
ALTER TABLE game.banca_session DROP CONSTRAINT banca_session_desk_id_fkey;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The rooms: one row a version's room.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_room ADD COLUMN game_id smallint NOT NULL DEFAULT 400;
ALTER TABLE game.banca_room ALTER COLUMN game_id DROP DEFAULT;
ALTER TABLE game.banca_room DROP CONSTRAINT banca_room_pkey;
ALTER TABLE game.banca_room ADD CONSTRAINT banca_room_pkey PRIMARY KEY (game_id, room_kind);
ALTER TABLE game.banca_room ADD CONSTRAINT ck_banca_room_game CHECK (game_id IN (400, 2400));

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The desks: of their version's room; (id, game_id) a key the session and the pop name.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_desk DROP CONSTRAINT ck_banca_desk_game;
ALTER TABLE game.banca_desk ADD CONSTRAINT ck_banca_desk_game CHECK (game_id IN (400, 2400));
ALTER TABLE game.banca_desk ADD CONSTRAINT fk_banca_desk_room FOREIGN KEY (game_id, room_kind) REFERENCES game.banca_room (game_id, room_kind);
ALTER TABLE game.banca_desk ADD CONSTRAINT uq_banca_desk_game UNIQUE (id, game_id);

-- A session is of its desk's version: the store's INSERT takes the desk's (BanCaSessionStore), and the key holds it.
ALTER TABLE game.banca_session DROP CONSTRAINT ck_banca_session_game;
ALTER TABLE game.banca_session ADD CONSTRAINT ck_banca_session_game CHECK (game_id IN (400, 2400));
ALTER TABLE game.banca_session ADD CONSTRAINT fk_banca_session_desk FOREIGN KEY (desk_id, game_id) REFERENCES game.banca_desk (id, game_id);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The jackpots: one a version's jackpot room, of that version's room.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_jackpot ADD COLUMN game_id smallint NOT NULL DEFAULT 400;
ALTER TABLE game.banca_jackpot ALTER COLUMN game_id DROP DEFAULT;
ALTER TABLE game.banca_jackpot DROP CONSTRAINT banca_jackpot_pkey;
ALTER TABLE game.banca_jackpot ADD CONSTRAINT banca_jackpot_pkey PRIMARY KEY (game_id, room_kind);
ALTER TABLE game.banca_jackpot ADD CONSTRAINT fk_banca_jackpot_room FOREIGN KEY (game_id, room_kind) REFERENCES game.banca_room (game_id, room_kind);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The virtual pops' switch (V347): one a version's jackpot.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_virtual_board ADD COLUMN game_id smallint NOT NULL DEFAULT 400;
ALTER TABLE game.banca_virtual_board ALTER COLUMN game_id DROP DEFAULT;
ALTER TABLE game.banca_virtual_board DROP CONSTRAINT banca_virtual_board_pkey;
ALTER TABLE game.banca_virtual_board ADD CONSTRAINT banca_virtual_board_pkey PRIMARY KEY (game_id, room_kind);
ALTER TABLE game.banca_virtual_board ADD CONSTRAINT fk_banca_virtual_board_jackpot
    FOREIGN KEY (game_id, room_kind) REFERENCES game.banca_jackpot (game_id, room_kind);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The guests' switch (V349): one row a version. 400's keeps its id 1 for the deploy's window — the hosts before B2a read it by id —;
-- another version's has none. V591 drops the column, and with it this CHECK.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_bot_settings ADD COLUMN game_id smallint NOT NULL DEFAULT 400;
ALTER TABLE game.banca_bot_settings ALTER COLUMN game_id DROP DEFAULT;
ALTER TABLE game.banca_bot_settings DROP CONSTRAINT banca_bot_settings_pkey;
ALTER TABLE game.banca_bot_settings DROP CONSTRAINT ck_banca_bot_settings_one;
ALTER TABLE game.banca_bot_settings ALTER COLUMN id DROP NOT NULL;
ALTER TABLE game.banca_bot_settings ADD CONSTRAINT banca_bot_settings_pkey PRIMARY KEY (game_id);
ALTER TABLE game.banca_bot_settings ADD CONSTRAINT ck_banca_bot_settings_game CHECK (game_id IN (400, 2400));
ALTER TABLE game.banca_bot_settings ADD CONSTRAINT ck_banca_bot_settings_one
    CHECK ((game_id = 400 AND id IS NOT DISTINCT FROM 1) OR (game_id <> 400 AND id IS NULL));

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The admin's pop orders (V346): of a version's jackpot, one pending a version's room.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_pop_order ADD COLUMN game_id smallint NOT NULL DEFAULT 400;
ALTER TABLE game.banca_pop_order ALTER COLUMN game_id DROP DEFAULT;
ALTER TABLE game.banca_pop_order ADD CONSTRAINT fk_banca_pop_order_jackpot
    FOREIGN KEY (game_id, room_kind) REFERENCES game.banca_jackpot (game_id, room_kind);
ALTER TABLE game.banca_pop_order ADD CONSTRAINT uq_banca_pop_order_room UNIQUE (id, game_id, room_kind);
DROP INDEX game.uq_banca_pop_order_pending;
CREATE UNIQUE INDEX uq_banca_pop_order_pending ON game.banca_pop_order (game_id, room_kind) WHERE status = 1;

-- What an order was made with never changes — its version now among it.
CREATE OR REPLACE FUNCTION game.banca_pop_order_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.room_kind, NEW.player_id, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.room_kind, OLD.player_id, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'banca pop order %: what it was made with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_pop_order_guard';
    END IF;

    IF OLD.status <> 1 AND (NEW.status, NEW.session_id, NEW.done_at) IS DISTINCT FROM (OLD.status, OLD.session_id, OLD.done_at) THEN
        RAISE EXCEPTION 'banca pop order %: an order moves once', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_pop_order_guard';
    END IF;

    RETURN NEW;
END;
$$;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The pops: of their desk's version, its jackpot's; the order one carries out, of the same version and room. The DEFAULT stays for
-- the deploy's window — the hosts before B2a insert a pop without its version, always 400's (the foreign key to its desk holds it) —
-- and goes with V591.
-- ---------------------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.banca_pop ADD COLUMN game_id smallint NOT NULL DEFAULT 400;
ALTER TABLE game.banca_pop ADD CONSTRAINT fk_banca_pop_jackpot FOREIGN KEY (game_id, room_kind) REFERENCES game.banca_jackpot (game_id, room_kind);
ALTER TABLE game.banca_pop ADD CONSTRAINT fk_banca_pop_desk_game FOREIGN KEY (desk_id, game_id) REFERENCES game.banca_desk (id, game_id);
ALTER TABLE game.banca_pop ADD CONSTRAINT fk_banca_pop_order
    FOREIGN KEY (pop_order, game_id, room_kind) REFERENCES game.banca_pop_order (id, game_id, room_kind);
DROP INDEX game.ix_banca_pop_room;
CREATE INDEX ix_banca_pop_room ON game.banca_pop (game_id, room_kind, id DESC);

-- The pops a compaction kept (V509): their version, as their pop's.
ALTER TABLE game.banca_pop_kept ADD COLUMN game_id smallint NOT NULL DEFAULT 400;
ALTER TABLE game.banca_pop_kept ALTER COLUMN game_id DROP DEFAULT;
DROP INDEX game.ix_banca_pop_kept_room;
CREATE INDEX ix_banca_pop_kept_room ON game.banca_pop_kept (game_id, room_kind, pop_id DESC);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- Hải Thần's rows (2400): each a copy of 400's in every column a host reads (bets, rtp_bp, seed, contribute_bp, enabled, most_per_desk)
-- — the hosts before B2a, reading by room, find the same whichever they read. Who changed a row and when is not a host's read: on
-- 2400's rows it is this migration, now (as its switch's row), not the operator who last set 400's. Its own bullet levels are B3's.
-- ---------------------------------------------------------------------------------------------------------------------------------

INSERT INTO game.banca_room (game_id, room_kind, bets, rtp_bp, updated_at)
SELECT 2400, r.room_kind, r.bets, r.rtp_bp, now()
  FROM game.banca_room AS r
 WHERE r.game_id = 400 AND r.room_kind IN (1, 3);

INSERT INTO game.banca_jackpot (game_id, room_kind, seed, contribute_bp)
SELECT 2400, j.room_kind, j.seed, j.contribute_bp
  FROM game.banca_jackpot AS j
 WHERE j.game_id = 400 AND j.room_kind = 3;

INSERT INTO game.banca_virtual_board (game_id, room_kind, enabled, changed_at, changed_by)
SELECT 2400, v.room_kind, v.enabled, now(), 'migration V590'
  FROM game.banca_virtual_board AS v
 WHERE v.game_id = 400 AND v.room_kind = 3;

INSERT INTO game.banca_bot_settings (game_id, id, enabled, most_per_desk, changed_at, changed_by)
SELECT 2400, NULL, b.enabled, b.most_per_desk, now(), 'migration V590'
  FROM game.banca_bot_settings AS b
 WHERE b.game_id = 400;

-- The switch, CLOSED: an operator opens it (game-switch 2400 open) once its rules and wire are in. No lease, no round: each player's
-- session serves it, as 400.
INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2400, false, now(), 'migration V590', 'Ban Ca Hai Than (gen-B portals) is brought in closed: it opens with game-switch 2400 open');

INSERT INTO game.session_game (game_id) VALUES (2400);

-- ---------------------------------------------------------------------------------------------------------------------------------
-- Privileges: the version where a role reads or writes a row by its key.
-- ---------------------------------------------------------------------------------------------------------------------------------

-- The runtime writes a pop's version (B2a's hosts; the DEFAULT serves the ones before them).
GRANT INSERT (game_id) ON game.banca_pop TO platform_app;
-- A compaction keeps a pop's version.
GRANT SELECT (game_id) ON game.banca_pop TO ledger_compactor;
-- The admin's board reads the desks of 400.
GRANT SELECT (game_id) ON game.banca_desk TO admin_board_reader;
-- The levers' setter: 400's room and jackpot.
GRANT SELECT (game_id) ON game.banca_room TO result_setter;
GRANT SELECT (game_id) ON game.banca_jackpot TO result_setter;
-- The pop orders' writer: 400's.
GRANT SELECT (game_id), INSERT (game_id) ON game.banca_pop_order TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The admin's functions (V346–V349), replaced under the same signatures (owner, definer and who may execute stay): 400 PINNED in each,
-- as the page knows only Thiềm Thừ until step B2b. The hosts before B2a call these too: they act on 400's rows only.
-- ---------------------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.admin_set_banca_rtp(p_room smallint, p_rtp_bp integer)
    RETURNS integer
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.banca_room SET rtp_bp = p_rtp_bp WHERE game_id = 400 AND room_kind = p_room RETURNING rtp_bp;
$$;

CREATE OR REPLACE FUNCTION game.admin_order_banca_pop(p_room smallint, p_player bigint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.banca_pop_order (game_id, room_kind, player_id, created_by, note)
    VALUES (400, p_room, p_player, p_by, p_note)
    ON CONFLICT (game_id, room_kind) WHERE status = 1 DO NOTHING
    RETURNING id;
$$;

CREATE OR REPLACE FUNCTION game.admin_cancel_banca_pop(p_room smallint)
    RETURNS bigint
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.banca_pop_order SET status = 3, done_at = clock_timestamp() WHERE game_id = 400 AND room_kind = p_room AND status = 1 RETURNING id;
$$;

CREATE OR REPLACE FUNCTION game.admin_set_banca_virtual_board(p_room smallint, p_enabled boolean, p_by text)
    RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.banca_virtual_board (game_id, room_kind, enabled, changed_at, changed_by)
    SELECT 400, p_room, p_enabled, clock_timestamp(), p_by
     WHERE EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.game_id = 400 AND j.room_kind = p_room)
    ON CONFLICT (game_id, room_kind) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by
    RETURNING true;
$$;

CREATE OR REPLACE FUNCTION game.admin_banca_virtual_board()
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
     WHERE v.game_id = 400;
$$;

CREATE OR REPLACE FUNCTION game.admin_set_banca_bots(p_enabled boolean, p_most smallint, p_by text)
    RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.banca_bot_settings
       SET enabled = p_enabled, most_per_desk = p_most, changed_at = clock_timestamp(), changed_by = p_by
     WHERE game_id = 400 AND p_most BETWEEN 0 AND 3
    RETURNING true;
$$;

CREATE OR REPLACE FUNCTION game.admin_banca_bots()
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object('enabled', b.enabled, 'mostPerDesk', b.most_per_desk, 'changedAt', b.changed_at, 'changedBy', b.changed_by)
      FROM game.banca_bot_settings AS b
     WHERE b.game_id = 400;
$$;

CREATE OR REPLACE FUNCTION game.banca_admin_board(p_day date, p_from timestamp with time zone, p_levers boolean)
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
                     'seed', (SELECT j.seed FROM game.banca_jackpot AS j WHERE j.game_id = 400 AND j.room_kind = r.room_kind)) ORDER BY r.room_kind), '[]'::jsonb)
                    FROM game.banca_room AS r
                   WHERE r.game_id = 400),
        'orders', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                      'id', o.id, 'room', o.room_kind, 'playerId', o.player_id, 'player', p.display_name, 'status', o.status,
                      'createdBy', o.created_by, 'note', o.note, 'createdAt', o.created_at, 'doneAt', o.done_at) ORDER BY o.id DESC), '[]'::jsonb)
                     FROM (SELECT * FROM game.banca_pop_order WHERE game_id = 400 ORDER BY id DESC LIMIT 20) AS o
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
                   WHERE d.game_id = 400 AND d.closed_at IS NULL AND EXISTS (SELECT 1 FROM game.banca_session AS s WHERE s.desk_id = d.id AND s.status = 1)),
        'today', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                     'room', t.room_kind, 'sessions', t.sessions, 'players', t.players, 'staked', t.staked, 'won', t.won,
                     'houseNet', t.staked - t.won) ORDER BY t.room_kind), '[]'::jsonb)
                    FROM (SELECT d.room_kind, count(*) AS sessions, count(DISTINCT s.player_id) AS players,
                                 coalesce(sum(s.staked - s.refunded), 0)::bigint AS staked, coalesce(sum(s.won), 0)::bigint AS won
                            FROM game.banca_session AS s
                            JOIN game.banca_desk AS d ON d.id = s.desk_id
                            JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
                           WHERE s.game_id = 400 AND s.opened_at >= p_from AND s.opened_at < p_from + interval '1 day'
                           GROUP BY d.room_kind) AS t),
        'pops', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                    'id', x.id, 'room', x.room_kind, 'cause', x.cause, 'player', p.display_name, 'bet', x.bet, 'amount', x.amount,
                    'ordered', x.pop_order IS NOT NULL, 'at', x.popped_at) ORDER BY x.id DESC), '[]'::jsonb)
                   FROM (SELECT * FROM game.banca_pop WHERE game_id = 400 ORDER BY id DESC LIMIT 20) AS x
                   JOIN game.banca_session AS s ON s.id = x.session_id
                   JOIN identity.player AS p ON p.id = s.player_id));
$$;

CREATE OR REPLACE FUNCTION game.banca_admin_day(p_from timestamp with time zone, p_to timestamp with time zone)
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
         WHERE s.game_id = 400 AND s.opened_at < p_to AND (s.closed_at IS NULL OR s.closed_at >= p_from)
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
             WHERE r.game_id = 400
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
             WHERE x.game_id = 400 AND x.popped_at >= p_from AND x.popped_at < p_to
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
                     WHERE ss.game_id = 400 AND ss.status = 1
                     GROUP BY d.room_kind) AS l
        ),
        'jackpots', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'room', j.room_kind,
                       'amount', (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 40 AND a.owner_id = 400000000000 + j.room_kind),
                       'seed', j.seed,
                       'contributeBp', j.contribute_bp) ORDER BY j.room_kind), '[]'::jsonb)
              FROM game.banca_jackpot AS j
             WHERE j.game_id = 400
        ));
$$;

CREATE OR REPLACE FUNCTION game.banca_admin_sessions(p_from date, p_to date, p_room smallint, p_search text, p_offset integer, p_limit integer)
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
         WHERE s.game_id = 400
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

CREATE OR REPLACE FUNCTION game.banca_admin_session(p_id bigint)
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
     WHERE s.id = p_id AND s.game_id = 400;
$$;

CREATE OR REPLACE FUNCTION game.banca_admin_stats(p_from date, p_to date)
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
         WHERE s.game_id = 400 AND s.business_day BETWEEN p_from AND p_to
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

CREATE OR REPLACE FUNCTION game.banca_admin_players(p_from date, p_to date, p_search text, p_offset integer, p_limit integer)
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
         WHERE s.game_id = 400 AND s.business_day BETWEEN p_from AND p_to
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

-- ---------------------------------------------------------------------------------------------------------------------------------
-- P7b: a batch keeps its pops' version
-- ---------------------------------------------------------------------------------------------------------------------------------

-- The latest definition of ledger.compact_rounds is V590's: whoever redefines the function copies it from HERE, never from V581.
-- It is V581's but for one edit: the pops kept (game.banca_pop_kept) carry their pop's version (game_id). A test
-- (BanCaVersionMigrationTests) reads every migration in the order EF applies them and compares this definition with V581's but for that
-- edit. The same signature: the owner (ledger_compactor), SECURITY DEFINER, search_path and who may execute it stay as they were.
CREATE OR REPLACE FUNCTION ledger.compact_rounds(p_run bigint, p_reference_kind smallint, p_round_ids bigint[])
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run            ledger.compaction_run;
    asked          integer := coalesce(cardinality(p_round_ids), 0);
    allowed        integer;
    escrow_kind    smallint := CASE p_reference_kind WHEN 2 THEN 20 WHEN 5 THEN 21 WHEN 6 THEN 22 WHEN 7 THEN 23 WHEN 12 THEN 25 WHEN 13 THEN 26 WHEN 16 THEN 29 WHEN 11 THEN 24 WHEN 14 THEN 27 WHEN 17 THEN 60 WHEN 18 THEN 61 WHEN 19 THEN 62 WHEN 20 THEN 63 WHEN 21 THEN 64 WHEN 22 THEN 65 WHEN 26 THEN 68 WHEN 23 THEN 66 WHEN 28 THEN 70 WHEN 29 THEN 71 WHEN 30 THEN 72 WHEN 32 THEN 73 END;
    bad_escrow     bigint;
    bad            record;
    n_transactions integer;
    n_entries      integer;
    n_escrow_entries integer;
    n_escrows      integer;
    first_round    bigint;
    last_round     bigint;
    ended_from     timestamptz;
    ended_until    timestamptz;
    game_rows      jsonb;
    batch          bigint;
    imbalance      numeric;
    recorded       bigint;
    deleted        integer;
    counted        integer;
    game_table     text;
BEGIN
    SELECT * INTO run FROM ledger.compaction_run AS r WHERE r.id = p_run FOR UPDATE;
    IF NOT FOUND OR run.finished_at IS NOT NULL THEN
        RAISE EXCEPTION 'compaction run % is not open', p_run USING ERRCODE = 'LDG07';
    END IF;

    IF p_reference_kind NOT IN (2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30, 32) OR asked NOT BETWEEN 1 AND 10000
       OR (SELECT count(DISTINCT x) FROM unnest(p_round_ids) AS x) <> asked THEN
        RAISE EXCEPTION 'a batch is 1 to 10000 distinct rounds of kind 2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30 or 32 (asked: % of kind %)', asked, p_reference_kind
            USING ERRCODE = 'LDG07';
    END IF;

    -- Every round asked is compactable now — or nothing is done.
    SELECT count(*), min(c.round_id), max(c.round_id), min(c.ended_at), max(c.ended_at)
      INTO allowed, first_round, last_round, ended_from, ended_until
      FROM ledger.compactable_rounds(ledger.compaction_limit(run.cutoff)) AS c
     WHERE c.reference_kind = p_reference_kind AND c.round_id = ANY (p_round_ids);
    IF allowed <> asked THEN
        RAISE EXCEPTION 'batch of run %: % of the % rounds of kind % asked may not be compacted (not ended, not before the limit %, or the newest of their game)',
                        p_run, asked - allowed, asked, p_reference_kind, ledger.compaction_limit(run.cutoff)
            USING ERRCODE = 'LDG08';
    END IF;

    -- A round's escrow goes with it only empty, and only with every entry it ever had among the batch's.
    IF escrow_kind IS NOT NULL THEN
        SELECT a.id INTO bad_escrow
          FROM ledger.account AS a
         WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids)
           AND (a.balance <> 0
                OR EXISTS (SELECT 1
                             FROM ledger.entry AS e
                             JOIN ledger.transaction AS t ON t.id = e.transaction_id
                            WHERE e.account_id = a.id
                              -- coalesce: a transaction with no reference must count as another's, not vanish in a NULL.
                              AND NOT coalesce(t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids), false)))
         LIMIT 1;
        IF FOUND THEN
            RAISE EXCEPTION 'batch of run %: the escrow account % of its rounds is not empty, or has entries of other transactions', p_run, bad_escrow
                USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    -- Coins minted against a round never go with it: minting stays recognisable (V002, coin_issue).
    SELECT t.reference_id AS round_id, t.id AS transaction_id INTO bad
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids) AND a.kind = 90
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % with an entry on coin_issuance — coins minted against a round are never compacted; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id
            USING ERRCODE = 'LDG08';
    END IF;

    -- Only the kinds a round of this kind posts: a bet, a settlement and a void (Tài Xỉu, Sicbo); a hold, a settlement and
    -- a void (card games, Chắn). Anything else that names the round is not the round's to take with it.
    SELECT t.reference_id AS round_id, t.id AS transaction_id, t.kind INTO bad
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND t.kind <> ALL (CASE p_reference_kind WHEN 3 THEN ARRAY[23, 21, 22] WHEN 28 THEN ARRAY[23, 21, 22] ELSE ARRAY[20, 21, 22] END::smallint[])
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % of kind %, which a round of reference kind % never posts; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id, bad.kind, p_reference_kind
            USING ERRCODE = 'LDG08';
    END IF;

    -- Each player's main account moved exactly as the batch's positions say, game by game: debited what it staked,
    -- credited what came back (staked + won - lost) — the identity N3 checks over the compacted part, checked here
    -- while the rows to judge by are still there. A batch that passes this can never turn N3 red.
    SELECT x.* INTO bad
      FROM (
        WITH posted AS (
            SELECT a.owner_id AS player_id, g.game_id,
                   coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0) AS debited,
                   coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) AS credited,
                   array_agg(DISTINCT t.reference_id ORDER BY t.reference_id) AS rounds
              FROM ledger.transaction AS t
              JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.live_bet_round AS r WHERE p_reference_kind = 32 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
                ON g.id = t.reference_id
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 1
             WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
             GROUP BY a.owner_id, g.game_id
        ), said AS (
            SELECT p.player_id, p.game_id, sum(p.staked) AS staked, sum(p.staked + p.won - p.lost) AS returned,
                   array_agg(DISTINCT p.round_id ORDER BY p.round_id) AS rounds
              FROM report.round_positions('-infinity'::timestamptz, 'infinity'::timestamptz) AS p
             WHERE p.reference_kind = p_reference_kind AND p.round_id = ANY (p_round_ids)
             GROUP BY p.player_id, p.game_id
        )
        SELECT coalesce(o.player_id, s.player_id) AS player_id, coalesce(o.game_id, s.game_id) AS game_id,
               array_to_string(coalesce(o.rounds, s.rounds), ', ') AS rounds,
               coalesce(o.debited, 0) AS debited, coalesce(o.credited, 0) AS credited,
               coalesce(s.staked, 0) AS staked, coalesce(s.returned, 0) AS returned
          FROM posted AS o
          FULL JOIN said AS s ON s.player_id = o.player_id AND s.game_id = o.game_id
         WHERE coalesce(o.debited, 0) <> coalesce(s.staked, 0) OR coalesce(o.credited, 0) <> coalesce(s.returned, 0)
         ORDER BY 1, 2
         LIMIT 1) AS x;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: player %, game %, round(s) %: the rounds'' ledger transactions debited its main account % and credited it %, its positions say % staked and % returned — the money did not move as the rows say; nothing is compacted',
                        p_run, bad.player_id, bad.game_id, bad.rounds, bad.debited, bad.credited, bad.staked, bad.returned
            USING ERRCODE = 'LDG08';
    END IF;

    -- What will go, counted before anything goes.
    SELECT count(*) INTO n_transactions
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*), count(*) FILTER (WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids))
      INTO n_entries, n_escrow_entries
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*) INTO n_escrows
      FROM ledger.account AS a
     WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);

    IF p_reference_kind = 2 THEN
        SELECT jsonb_build_object(
                   'game.bet',          (SELECT count(*) FROM game.bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_player', (SELECT count(*) FROM game.round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_side',   (SELECT count(*) FROM game.round_side AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.crowd_chunk',  (SELECT count(*) FROM game.crowd_chunk AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.taixiu_md5_round', (SELECT count(*) FROM game.taixiu_md5_round AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 5 THEN
        SELECT jsonb_build_object(
                   'game.sicbo_bet',          (SELECT count(*) FROM game.sicbo_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_gate',   (SELECT count(*) FROM game.sicbo_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_player', (SELECT count(*) FROM game.sicbo_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 7 THEN
        SELECT jsonb_build_object(
                   'game.baucua_bet',          (SELECT count(*) FROM game.baucua_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_gate',   (SELECT count(*) FROM game.baucua_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_player', (SELECT count(*) FROM game.baucua_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 12 THEN
        SELECT jsonb_build_object(
                   'game.rongho_bet',          (SELECT count(*) FROM game.rongho_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_gate',   (SELECT count(*) FROM game.rongho_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_player', (SELECT count(*) FROM game.rongho_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 17 THEN
        SELECT jsonb_build_object(
                   'game.roulette_bet',          (SELECT count(*) FROM game.roulette_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_cancel',       (SELECT count(*) FROM game.roulette_cancel AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_gate',   (SELECT count(*) FROM game.roulette_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_player', (SELECT count(*) FROM game.roulette_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 11 THEN
        SELECT jsonb_build_object(
                   'game.baccarat_bet',          (SELECT count(*) FROM game.baccarat_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_gate',   (SELECT count(*) FROM game.baccarat_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_player', (SELECT count(*) FROM game.baccarat_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 14 THEN
        SELECT jsonb_build_object(
                   'game.blackjack_hand',         (SELECT count(*) FROM game.blackjack_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_pair_bet',     (SELECT count(*) FROM game.blackjack_pair_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round_player', (SELECT count(*) FROM game.blackjack_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 16 THEN
        SELECT jsonb_build_object(
                   'game.trenduoi_result_override', (SELECT count(*) FROM game.trenduoi_result_override AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_step',            (SELECT count(*) FROM game.trenduoi_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_session',         asked)
          INTO game_rows;
    ELSIF p_reference_kind = 18 THEN
        SELECT jsonb_build_object(
                   'game.aviator_bet',   (SELECT count(*) FROM game.aviator_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.aviator_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 22 THEN
        SELECT jsonb_build_object(
                   'game.xeng_bet',          (SELECT count(*) FROM game.xeng_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_gate',   (SELECT count(*) FROM game.xeng_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_player', (SELECT count(*) FROM game.xeng_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 20 THEN
        SELECT jsonb_build_object(
                   'game.sunrong_bet',          (SELECT count(*) FROM game.sunrong_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_gate',   (SELECT count(*) FROM game.sunrong_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_player', (SELECT count(*) FROM game.sunrong_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 23 THEN
        SELECT jsonb_build_object(
                   'game.xidach_bet',          (SELECT count(*) FROM game.xidach_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_guest_bet',    (SELECT count(*) FROM game.xidach_guest_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_move',         (SELECT count(*) FROM game.xidach_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_hand',         (SELECT count(*) FROM game.xidach_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round_player', (SELECT count(*) FROM game.xidach_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 26 THEN
        SELECT jsonb_build_object(
                   'game.qilin_bet',          (SELECT count(*) FROM game.qilin_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_gate',   (SELECT count(*) FROM game.qilin_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_player', (SELECT count(*) FROM game.qilin_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 29 THEN
        SELECT jsonb_build_object(
                   'game.coup_move',  (SELECT count(*) FROM game.coup_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.coup_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 21 THEN
        SELECT jsonb_build_object(
                   'game.keno_bet',          (SELECT count(*) FROM game.keno_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_ticket',       (SELECT count(*) FROM game.keno_ticket AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_gate',   (SELECT count(*) FROM game.keno_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_player', (SELECT count(*) FROM game.keno_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 13 THEN
        SELECT jsonb_build_object(
                   'game.lode_result_override', (SELECT count(*) FROM game.lode_result_override AS x WHERE x.draw_id = ANY (p_round_ids)),
                   'game.lode_ticket',          (SELECT count(*) FROM game.lode_ticket AS x WHERE x.draw_id = ANY (p_round_ids)),
                   'game.lode_draw',            asked)
          INTO game_rows;
    ELSIF p_reference_kind = 15 THEN
        SELECT jsonb_build_object('game.slot_spin', asked) INTO game_rows;
    ELSIF p_reference_kind = 19 THEN
        SELECT jsonb_build_object(
                   'game.slot_gamble_step', (SELECT count(*) FROM game.slot_gamble_step AS x WHERE x.gamble_id = ANY (p_round_ids)),
                   'game.slot_gamble',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 25 THEN
        SELECT jsonb_build_object(
                   'game.cc30_slot_force',   (SELECT count(*) FROM game.cc30_slot_force AS x WHERE x.applied_session_id = ANY (p_round_ids)),
                   'game.cc30_slot_step',    (SELECT count(*) FROM game.cc30_slot_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.cc30_slot_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 28 THEN
        SELECT jsonb_build_object(
                   'game.chan_move',       (SELECT count(*) FROM game.chan_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_steer',      (SELECT count(*) FROM game.chan_steer AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round_seat', (SELECT count(*) FROM game.chan_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 30 THEN
        SELECT jsonb_build_object(
                   'game.banca_kill',    (SELECT count(*) FROM game.banca_kill AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_award',   (SELECT count(*) FROM game.banca_award AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_pop',     (SELECT count(*) FROM game.banca_pop AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon_shot', (SELECT count(*) FROM game.banca_cannon_shot AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon',  (SELECT count(*) FROM game.banca_cannon AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_bullet',  (SELECT count(*) FROM game.banca_bullet AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_batch',   (SELECT count(*) FROM game.banca_batch AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 32 THEN
        SELECT jsonb_build_object(
                   'game.live_bet',        (SELECT count(*) FROM game.live_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.live_bet_player', (SELECT count(*) FROM game.live_bet_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.live_bet_round',  asked)
          INTO game_rows;
    ELSIF p_reference_kind = 6 THEN
        SELECT jsonb_build_object(
                   'game.xocdia_bet',          (SELECT count(*) FROM game.xocdia_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_gate',   (SELECT count(*) FROM game.xocdia_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_player', (SELECT count(*) FROM game.xocdia_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round',        asked)
          INTO game_rows;
    ELSE
        SELECT jsonb_build_object(
                   'game.card_round_seat', (SELECT count(*) FROM game.card_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.card_round',      asked)
          INTO game_rows;
    END IF;

    INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until,
                                         transactions, entries, escrow_entries, escrows, rows_deleted)
    VALUES (p_run, p_reference_kind, asked, first_round, last_round, ended_from, ended_until,
            n_transactions, n_entries, n_escrow_entries, n_escrows, game_rows)
    RETURNING id INTO batch;

    -- What leaves each account, per game: the record that keeps balance = compacted + remaining entries.
    INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
    SELECT batch, e.account_id, g.game_id,
           coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0),
           coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0),
           count(*), min(e.account_seq), max(e.account_seq)
      FROM ledger.transaction AS t
      JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.live_bet_round AS r WHERE p_reference_kind = 32 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
        ON g.id = t.reference_id
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND NOT (a.kind IS NOT DISTINCT FROM escrow_kind AND a.owner_id = ANY (p_round_ids))
     GROUP BY e.account_id, g.game_id;

    -- Whole transactions sum to zero and every escrow that goes is empty: what is recorded sums to zero too.
    SELECT coalesce(sum(c.credited - c.debited), 0), coalesce(sum(c.entries), 0)
      INTO imbalance, recorded
      FROM ledger.compaction_account AS c
     WHERE c.batch_id = batch;
    IF imbalance <> 0 OR recorded + n_escrow_entries <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: what it records sums to % (entries recorded % + escrow % of %)',
                        batch, p_run, imbalance, recorded, n_escrow_entries, n_entries
            USING ERRCODE = 'LDG08';
    END IF;

    -- pops kept (V509): begin
    -- What a jackpot history shows of the batch's pops, kept before their rows go (docs/THIET-KE-VONG-DOI-DU-LIEU.md §5.5): each
    -- family by the very condition its history picks the pops among its raw rows with (SlotHistoryStore: jackpot_won > 0,
    -- Cc30SlotHistoryStore: jackpot_tier IS NOT NULL, BanCaSessionStore: every row of game.banca_pop), at its source's own instant.
    -- A pop kept twice breaks its primary key: nothing of the batch is done.
    IF p_reference_kind = 15 THEN
        INSERT INTO game.slot_pop_kept (spin_id, game_id, player_id, stake, jackpot_won, symbols, created_at, batch_id)
        SELECT s.id, s.game_id, s.player_id, s.stake, s.jackpot_won, s.symbols, s.created_at, batch
          FROM game.slot_spin AS s
         WHERE s.id = ANY (p_round_ids) AND s.jackpot_won > 0;
    ELSIF p_reference_kind = 25 THEN
        INSERT INTO game.cc30_slot_pop_kept (session_id, version, game_id, player_id, total_bet, jackpot_tier, jackpot_won, boost, created_at, batch_id)
        SELECT t.session_id, t.version, s.game_id, s.player_id, s.total_bet, t.jackpot_tier, t.jackpot_won, t.boost, t.created_at, batch
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
         WHERE t.session_id = ANY (p_round_ids) AND t.jackpot_tier IS NOT NULL;
    ELSIF p_reference_kind = 30 THEN
        INSERT INTO game.banca_pop_kept (pop_id, game_id, room_kind, session_id, player_id, bet, cause, amount, popped_at, batch_id)
        SELECT p.id, p.game_id, p.room_kind, p.session_id, s.player_id, p.bet, p.cause, p.amount, p.popped_at, batch
          FROM game.banca_pop AS p
          JOIN game.banca_session AS s ON s.id = p.session_id
         WHERE p.session_id = ANY (p_round_ids);
    END IF;
    -- pops kept (V509): end

    -- Then it goes: the game's rows (children first), the ledger's, the escrows, the rounds. Each delete removes
    -- exactly what was counted.
    FOR game_table, counted IN
        SELECT k, v::integer
          FROM jsonb_each_text(game_rows) AS j(k, v)
         ORDER BY CASE k WHEN 'game.bet' THEN 1 WHEN 'game.sicbo_bet' THEN 1 WHEN 'game.card_round_seat' THEN 1
                         WHEN 'game.baucua_bet' THEN 1 WHEN 'game.xocdia_bet' THEN 1 WHEN 'game.rongho_bet' THEN 1
                         WHEN 'game.baccarat_bet' THEN 1
                         WHEN 'game.blackjack_hand' THEN 1 WHEN 'game.blackjack_pair_bet' THEN 1
                         WHEN 'game.blackjack_round_player' THEN 3
                         WHEN 'game.roulette_bet' THEN 1 WHEN 'game.roulette_cancel' THEN 2 WHEN 'game.roulette_round_gate' THEN 3 WHEN 'game.roulette_round_player' THEN 4
                         WHEN 'game.aviator_bet' THEN 1
                         WHEN 'game.xeng_bet' THEN 1 WHEN 'game.xeng_round_gate' THEN 2 WHEN 'game.xeng_round_player' THEN 3
                         WHEN 'game.sunrong_bet' THEN 1 WHEN 'game.sunrong_round_gate' THEN 2 WHEN 'game.sunrong_round_player' THEN 3
                         WHEN 'game.xidach_bet' THEN 1 WHEN 'game.xidach_guest_bet' THEN 1 WHEN 'game.xidach_move' THEN 1 WHEN 'game.xidach_hand' THEN 1 WHEN 'game.xidach_round_player' THEN 2
                         WHEN 'game.chan_move' THEN 1 WHEN 'game.chan_round_seat' THEN 1 WHEN 'game.chan_steer' THEN 1
                         WHEN 'game.qilin_bet' THEN 1 WHEN 'game.qilin_round_gate' THEN 2 WHEN 'game.qilin_round_player' THEN 3
                         WHEN 'game.coup_move' THEN 1
                         WHEN 'game.keno_bet' THEN 1 WHEN 'game.keno_ticket' THEN 2 WHEN 'game.keno_round_gate' THEN 3 WHEN 'game.keno_round_player' THEN 4
                         WHEN 'game.lode_ticket' THEN 1
                         WHEN 'game.cc30_slot_force' THEN 1 WHEN 'game.cc30_slot_step' THEN 2
                         WHEN 'game.banca_kill' THEN 1 WHEN 'game.banca_award' THEN 1 WHEN 'game.banca_cannon_shot' THEN 2 WHEN 'game.banca_cannon' THEN 3
                         WHEN 'game.banca_pop' THEN 4 WHEN 'game.banca_bullet' THEN 5 WHEN 'game.banca_batch' THEN 6
                         WHEN 'game.round_player' THEN 2 WHEN 'game.sicbo_round_gate' THEN 2 WHEN 'game.baucua_round_gate' THEN 2 WHEN 'game.xocdia_round_gate' THEN 2 WHEN 'game.rongho_round_gate' THEN 2 WHEN 'game.baccarat_round_gate' THEN 2
                         WHEN 'game.round_side' THEN 3 WHEN 'game.sicbo_round_player' THEN 3 WHEN 'game.baucua_round_player' THEN 3 WHEN 'game.xocdia_round_player' THEN 3 WHEN 'game.rongho_round_player' THEN 3 WHEN 'game.baccarat_round_player' THEN 3
                         WHEN 'game.live_bet' THEN 1 WHEN 'game.live_bet_player' THEN 2
                         WHEN 'game.crowd_chunk' THEN 4
                         ELSE 9 END
    LOOP
        IF game_table IN ('game.round', 'game.sicbo_round', 'game.baucua_round', 'game.xocdia_round', 'game.rongho_round', 'game.lode_draw', 'game.baccarat_round', 'game.blackjack_round', 'game.slot_spin', 'game.trenduoi_session', 'game.roulette_round', 'game.aviator_round', 'game.slot_gamble', 'game.keno_round', 'game.xeng_round', 'game.sunrong_round', 'game.qilin_round', 'game.coup_round', 'game.xidach_round', 'game.cc30_slot_session', 'game.chan_round', 'game.banca_session', 'game.live_bet_round', 'game.card_round') THEN
            CONTINUE;  -- the rounds go last, after the ledger
        END IF;

        -- A Lô Đề ticket and set result (V555) name their draw by draw_id, Trên Dưới's rows, a cc30 slot's steps and a Bắn Cá session's catches, awards,
        -- frog guns and their shots, pops, bullets and batches their session by session_id, a cc30 slot's applied orders theirs by applied_session_id, an X2's picks their
        -- gamble by gamble_id; every other child its round by round_id.
        EXECUTE format('DELETE FROM %s AS x WHERE x.%I = ANY ($1)', game_table,
                       CASE game_table WHEN 'game.lode_ticket' THEN 'draw_id' WHEN 'game.lode_result_override' THEN 'draw_id' WHEN 'game.trenduoi_step' THEN 'session_id' WHEN 'game.trenduoi_result_override' THEN 'session_id' WHEN 'game.slot_gamble_step' THEN 'gamble_id' WHEN 'game.cc30_slot_step' THEN 'session_id' WHEN 'game.cc30_slot_force' THEN 'applied_session_id' WHEN 'game.banca_kill' THEN 'session_id' WHEN 'game.banca_award' THEN 'session_id' WHEN 'game.banca_pop' THEN 'session_id' WHEN 'game.banca_cannon_shot' THEN 'session_id' WHEN 'game.banca_cannon' THEN 'session_id' WHEN 'game.banca_bullet' THEN 'session_id' WHEN 'game.banca_batch' THEN 'session_id' ELSE 'round_id' END)
            USING p_round_ids;
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> counted THEN
            RAISE EXCEPTION 'batch % of run %: % rows of % deleted, % counted', batch, p_run, deleted, game_table, counted
                USING ERRCODE = 'LDG08';
        END IF;
    END LOOP;

    DELETE FROM ledger.entry AS e
     USING ledger.transaction AS t
     WHERE e.transaction_id = t.id AND t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: % entries deleted, % counted', batch, p_run, deleted, n_entries USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM ledger.transaction AS t WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_transactions THEN
        RAISE EXCEPTION 'batch % of run %: % transactions deleted, % counted', batch, p_run, deleted, n_transactions USING ERRCODE = 'LDG08';
    END IF;

    IF escrow_kind IS NOT NULL THEN
        DELETE FROM ledger.account AS a WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> n_escrows THEN
            RAISE EXCEPTION 'batch % of run %: % escrow accounts deleted, % counted', batch, p_run, deleted, n_escrows USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    IF p_reference_kind = 2 THEN
        DELETE FROM game.round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 5 THEN
        DELETE FROM game.sicbo_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 7 THEN
        DELETE FROM game.baucua_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 6 THEN
        DELETE FROM game.xocdia_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 12 THEN
        DELETE FROM game.rongho_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 17 THEN
        DELETE FROM game.roulette_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 11 THEN
        DELETE FROM game.baccarat_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 14 THEN
        DELETE FROM game.blackjack_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 16 THEN
        DELETE FROM game.trenduoi_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 18 THEN
        DELETE FROM game.aviator_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 22 THEN
        DELETE FROM game.xeng_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 20 THEN
        DELETE FROM game.sunrong_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 23 THEN
        DELETE FROM game.xidach_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 26 THEN
        DELETE FROM game.qilin_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 29 THEN
        DELETE FROM game.coup_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 21 THEN
        DELETE FROM game.keno_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 13 THEN
        DELETE FROM game.lode_draw AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 15 THEN
        DELETE FROM game.slot_spin AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 25 THEN
        DELETE FROM game.cc30_slot_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 19 THEN
        DELETE FROM game.slot_gamble AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 28 THEN
        DELETE FROM game.chan_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 30 THEN
        DELETE FROM game.banca_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 32 THEN
        DELETE FROM game.live_bet_round AS r WHERE r.id = ANY (p_round_ids);
    ELSE
        -- Its hold's answer stays: the tombstone that refuses the round id to a hold sent again (THIET-KE-P7B §3).
        DELETE FROM game.card_round AS r WHERE r.id = ANY (p_round_ids);
    END IF;
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> asked THEN
        RAISE EXCEPTION 'batch % of run %: % rounds deleted, % asked', batch, p_run, deleted, asked USING ERRCODE = 'LDG08';
    END IF;

    RETURN batch;
END
$$;
