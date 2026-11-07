-- Chan (the game family, gid 408, cc30 service "7992"): its lobby (halls, the rules each offers, the stakes, the table groups), its
-- tables - public ones in a group, private ones joined by a four-digit code - their seats, the rounds and their moves, the seats of
-- each round, the table's memory between rounds, the escrow kind of its rounds, its lease row and its switch - inserted CLOSED
-- (docs/THIET-KE-CHAN.md sections 5-6, owner approved 2026-11-07).
--
-- A person-to-person card game: the round is a pure state machine (Games.Chan.Round) REPLAYED from its setup - the shuffled deck,
-- the drawer, the streaks - and its moves, each stamped with the database clock in milliseconds. A move is one row; the round row only
-- counts them (moves) and says when the machine is next needed (deadline). Business decisions live in C#. This file declares what
-- must hold whatever the code does:
--   * a round moves only 1 -> 2 (settled) or 1 -> 3 (voided); its setup, its seats and their holds never change; it ends once
--     (ended_at), is settled once (nets, rakes) and only after it ended                              (CHECK, assert-only trigger)
--   * at most one live round (1) per table; game numbers are unique per game                     (partial unique index, UNIQUE)
--   * moves are numbered 1, 2, 3... with no gap, only while their round lives; a client command is applied once  (triggers, UNIQUE)
--   * a player sits at one table of the game at a time, one player per seat number           (partial unique indexes)
--   * a private table's code is unique among the open tables of the game                          (partial unique index)
-- Money never moves here: the hold at the deal, the settlement and voids are ledger transactions that write these rows in the same
-- database transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------------------------
-- The lobby: halls (the client's rl entries), the rules each offers, the stakes, the table groups (grn)
-- ---------------------------------------------------------------------------------------------------------------------

-- A hall entry of the lobby (rl/rln/lr): its type picks the client's name (HALL_TYPES 1 Nha tranh, 2 Mai ngoi, 3 Biet phu); one
-- entry per type and den lang (1 co - 2 khong, DEN_LANG). Its id is the groupId a created table names (PopupCreateTable7992.ts:354-365).
CREATE TABLE game.chan_hall (
    id         smallint PRIMARY KEY,
    hall_type  smallint NOT NULL,
    den_lang   smallint NOT NULL,
    enabled    boolean  NOT NULL DEFAULT true,
    CONSTRAINT uq_chan_hall UNIQUE (hall_type, den_lang),
    CONSTRAINT ck_chan_hall CHECK (id >= 1 AND hall_type BETWEEN 1 AND 3 AND den_lang IN (1, 2))
);

-- A rule a hall offers, at a table size: R = rule|capacity|most points|stake factor|least points (Director7992.ts:493-522) and the
-- entry range ("Tien vao ban x least - x most tien ban", hiln). Owner decision Q11 (2026-11-07).
CREATE TABLE game.chan_hall_rule (
    hall_id       smallint NOT NULL REFERENCES game.chan_hall (id),
    rule          smallint NOT NULL,
    capacity      smallint NOT NULL,
    most_points   smallint NOT NULL,
    least_points  smallint NOT NULL,
    entry_least   smallint NOT NULL,
    entry_most    smallint NOT NULL,
    PRIMARY KEY (hall_id, rule, capacity),
    CONSTRAINT ck_chan_hall_rule CHECK (
        rule BETWEEN 1 AND 4 AND capacity IN (2, 4) AND most_points BETWEEN 1 AND 30 AND least_points BETWEEN 0 AND most_points
        AND entry_least >= 1 AND entry_most >= entry_least AND entry_most <= 100)
);

-- The stakes (tien ban) of a hall: bln lists them per rule and den lang.
CREATE TABLE game.chan_hall_stake (
    hall_id  smallint NOT NULL REFERENCES game.chan_hall (id),
    stake    bigint   NOT NULL,
    PRIMARY KEY (hall_id, stake),
    CONSTRAINT ck_chan_hall_stake CHECK (stake BETWEEN 1000 AND 100000000000 AND stake % 1000 = 0)
);

-- A table group: a tile of the lobby (grn) - hall, rule, size, stake. A player joins a group (cjt) and is seated at one of its
-- public tables, made when none has room.
CREATE TABLE game.chan_group (
    id        bigint   GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    hall_id   smallint NOT NULL,
    rule      smallint NOT NULL,
    capacity  smallint NOT NULL,
    stake     bigint   NOT NULL,
    enabled   boolean  NOT NULL DEFAULT true,
    CONSTRAINT uq_chan_group UNIQUE (hall_id, rule, capacity, stake),
    CONSTRAINT fk_chan_group_rule FOREIGN KEY (hall_id, rule, capacity) REFERENCES game.chan_hall_rule (hall_id, rule, capacity),
    CONSTRAINT fk_chan_group_stake FOREIGN KEY (hall_id, stake) REFERENCES game.chan_hall_stake (hall_id, stake)
);

-- ---------------------------------------------------------------------------------------------------------------------
-- Tables and seats
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.chan_table (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (408): the family's tables of every version, told apart by it.
    game_id       smallint    NOT NULL,
    -- 1 public (a group's) - 2 private (made by a player, joined by its code).
    kind          smallint    NOT NULL,
    group_id      bigint      REFERENCES game.chan_group (id),
    code          text,
    -- What the table is, copied from its hall when it is made: never changes.
    hall_id       smallint    NOT NULL REFERENCES game.chan_hall (id),
    hall_type     smallint    NOT NULL,
    rule          smallint    NOT NULL,
    den_lang      smallint    NOT NULL,
    stake         bigint      NOT NULL,
    capacity      smallint    NOT NULL,
    most_points   smallint    NOT NULL,
    least_points  smallint    NOT NULL,
    entry_least   smallint    NOT NULL,
    entry_most    smallint    NOT NULL,
    -- Bumped by every change the narrators of every host must tell (a seat, a ready, a move): they read the table again when it moves.
    seq           bigint      NOT NULL DEFAULT 0,
    created_at    timestamptz NOT NULL DEFAULT now(),
    closed_at     timestamptz,
    CONSTRAINT ck_chan_table_kind CHECK ((kind = 1 AND group_id IS NOT NULL AND code IS NULL) OR (kind = 2 AND group_id IS NULL AND code ~ '^[0-9]{4}$')),
    CONSTRAINT ck_chan_table_terms CHECK (
        hall_type BETWEEN 1 AND 3 AND rule BETWEEN 1 AND 4 AND den_lang IN (1, 2) AND capacity IN (2, 4)
        AND stake BETWEEN 1000 AND 100000000000 AND most_points BETWEEN 1 AND 30 AND least_points BETWEEN 0 AND most_points
        AND entry_least >= 1 AND entry_most >= entry_least AND entry_most <= 100),
    CONSTRAINT ck_chan_table_seq CHECK (seq >= 0),
    CONSTRAINT ck_chan_table_closed CHECK (closed_at IS NULL OR closed_at >= created_at)
);

CREATE UNIQUE INDEX uq_chan_table_code ON game.chan_table (game_id, code) WHERE kind = 2 AND closed_at IS NULL;
CREATE INDEX ix_chan_table_group ON game.chan_table (group_id) WHERE closed_at IS NULL;

-- What a table is never changes; its seq only grows; it closes once.
CREATE FUNCTION game.chan_table_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.kind, NEW.group_id, NEW.code, NEW.hall_id, NEW.hall_type, NEW.rule, NEW.den_lang, NEW.stake, NEW.capacity,
        NEW.most_points, NEW.least_points, NEW.entry_least, NEW.entry_most, NEW.created_at)
       IS DISTINCT FROM
       (OLD.id, OLD.game_id, OLD.kind, OLD.group_id, OLD.code, OLD.hall_id, OLD.hall_type, OLD.rule, OLD.den_lang, OLD.stake, OLD.capacity,
        OLD.most_points, OLD.least_points, OLD.entry_least, OLD.entry_most, OLD.created_at)
       OR NEW.seq < OLD.seq OR (OLD.closed_at IS NOT NULL AND NEW.closed_at IS DISTINCT FROM OLD.closed_at) THEN
        RAISE EXCEPTION 'chan table % keeps what it is; only its seq grows and it closes once', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_chan_table_assert_update
    BEFORE UPDATE ON game.chan_table
    FOR EACH ROW EXECUTE FUNCTION game.chan_table_assert_update();

-- A player at a table, at a seat number 1-4 (the client's BESeat), from joining to leaving.
CREATE TABLE game.chan_seat (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id        bigint      NOT NULL REFERENCES game.chan_table (id),
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    seat_no         smallint    NOT NULL,
    joined_at       timestamptz NOT NULL,
    -- Refreshed while a socket of the player watches the table.
    last_seen_at    timestamptz NOT NULL,
    -- Ready for the next round (pr); cleared when a round deals the seat and when a round ends.
    ready           boolean     NOT NULL DEFAULT false,
    -- When it became ready: the owner's wait to start runs from the last seat that did (0052).
    ready_at        timestamptz,
    -- Rounds in a row the seat only watched (0056: "ngoi xem 2 van lien tiep").
    watched_rounds  smallint    NOT NULL DEFAULT 0,
    left_at         timestamptz,
    -- The game ended the seat: the code its player is told (51 not ready, 52 the owner did not start, 53 alone too long, 56 watched two
    -- rounds); NULL when the player left, or the seat was released after its socket went.
    left_reason     smallint,
    CONSTRAINT ck_chan_seat_no CHECK (seat_no BETWEEN 1 AND 4),
    CONSTRAINT ck_chan_seat_ready CHECK (ready = (ready_at IS NOT NULL)),
    CONSTRAINT ck_chan_seat_reason CHECK (left_reason IS NULL OR (left_at IS NOT NULL AND left_reason IN (51, 52, 53, 56))),
    CONSTRAINT ck_chan_seat_left CHECK (left_at IS NULL OR left_at >= joined_at),
    CONSTRAINT ck_chan_seat_watched CHECK (watched_rounds >= 0)
);

CREATE UNIQUE INDEX uq_chan_seat_player ON game.chan_seat (player_id) WHERE left_at IS NULL;
CREATE UNIQUE INDEX uq_chan_seat_no ON game.chan_seat (table_id, seat_no) WHERE left_at IS NULL;

CREATE FUNCTION game.chan_seat_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.table_id, NEW.player_id, NEW.seat_no, NEW.joined_at) IS DISTINCT FROM (OLD.id, OLD.table_id, OLD.player_id, OLD.seat_no, OLD.joined_at)
       OR (OLD.left_at IS NOT NULL AND NEW IS DISTINCT FROM OLD) THEN
        RAISE EXCEPTION 'chan seat % keeps its table, its player, its number and its joining, and a left seat changes no more', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_chan_seat_assert_update
    BEFORE UPDATE ON game.chan_seat
    FOR EACH ROW EXECUTE FUNCTION game.chan_seat_assert_update();

-- A table's memory between its rounds: who won the last, and whether the call was right (Thong, the next round's drawer).
CREATE TABLE game.chan_memory (
    table_id        bigint      PRIMARY KEY REFERENCES game.chan_table (id),
    last_winner_id  bigint      REFERENCES identity.player (id),
    last_right      boolean     NOT NULL DEFAULT false,
    updated_at      timestamptz NOT NULL
);

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds, their seats and their moves
-- ---------------------------------------------------------------------------------------------------------------------

-- The game numbers players see ("#" + gn): one sequence for the family's tables.
CREATE SEQUENCE game.chan_round_gn AS bigint;

CREATE TABLE game.chan_round (
    -- Drawn by the store before the hold (nextval of the identity's sequence): the escrow and the ledger keys name it.
    id            bigint      GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    game_id       smallint    NOT NULL,
    table_id      bigint      NOT NULL REFERENCES game.chan_table (id),
    gn            bigint      NOT NULL,
    -- 1 playing - 2 settled - 3 voided.
    status        smallint    NOT NULL DEFAULT 1,
    -- The table's terms when it was dealt.
    rule          smallint    NOT NULL,
    den_lang      smallint    NOT NULL,
    stake         bigint      NOT NULL,
    most_points   smallint    NOT NULL,
    rake_bp       smallint    NOT NULL,
    -- The cap C: the smallest wallet within the entry range ("Ban choi thang toi da", ram).
    cap           bigint      NOT NULL,
    -- The setup Games.Chan.Round replays: seats in playing order (index = place), their players and holds, the drawer, the
    -- streaks, the shuffled deck (card ids 0-99). Never on the wire.
    player_ids    bigint[]    NOT NULL,
    holds         bigint[]    NOT NULL,
    drawer        smallint    NOT NULL,
    streaks       boolean[]   NOT NULL,
    deck          smallint[]  NOT NULL,
    -- The engine's clock origin: Round.Start was given started_ms, milliseconds of the database clock, as the moves are.
    started_at    timestamptz NOT NULL,
    started_ms    bigint      NOT NULL,
    -- Moves applied so far, and when the machine is next needed (a clock running out).
    moves         integer     NOT NULL DEFAULT 0,
    deadline      timestamptz,
    -- When the round's play ended (won and called, or drawn): the result phases are shown from here.
    ended_at      timestamptz,
    winner        smallint,
    nets          bigint[],
    rakes         bigint[],
    settled_at    timestamptz,
    voided_at     timestamptz,
    CONSTRAINT uq_chan_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_chan_round_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_chan_round_terms CHECK (
        rule BETWEEN 1 AND 4 AND den_lang IN (1, 2) AND stake >= 1000 AND most_points BETWEEN 1 AND 30 AND rake_bp BETWEEN 0 AND 10000
        AND cap >= stake),
    CONSTRAINT ck_chan_round_setup CHECK (
        array_ndims(player_ids) = 1 AND cardinality(player_ids) BETWEEN 2 AND 4
        AND cardinality(holds) = cardinality(player_ids) AND cardinality(streaks) = cardinality(player_ids)
        AND 0 <= ALL (holds) AND drawer BETWEEN 0 AND cardinality(player_ids) - 1
        AND cardinality(deck) = 100 AND 0 <= ALL (deck) AND 99 >= ALL (deck)),
    CONSTRAINT ck_chan_round_moves CHECK (moves >= 0),
    CONSTRAINT ck_chan_round_winner CHECK (winner IS NULL OR (ended_at IS NOT NULL AND winner BETWEEN 0 AND cardinality(player_ids) - 1)),
    CONSTRAINT ck_chan_round_settled CHECK (
        (settled_at IS NULL) = (status <> 2) AND (nets IS NULL) = (status <> 2) AND (rakes IS NULL) = (status <> 2)
        AND (status <> 2 OR (ended_at IS NOT NULL AND cardinality(nets) = cardinality(player_ids) AND cardinality(rakes) = cardinality(player_ids)))),
    CONSTRAINT ck_chan_round_voided CHECK ((voided_at IS NULL) = (status <> 3))
);

CREATE UNIQUE INDEX uq_chan_round_live ON game.chan_round (table_id) WHERE status = 1;
CREATE INDEX ix_chan_round_table ON game.chan_round (table_id, id DESC);
CREATE INDEX ix_chan_round_due ON game.chan_round (deadline) WHERE status = 1;

-- Every UPDATE of a round is a transition or what its play may write. Assert-only.
CREATE FUNCTION game.chan_round_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.table_id, NEW.gn, NEW.rule, NEW.den_lang, NEW.stake, NEW.most_points, NEW.rake_bp, NEW.cap,
        NEW.player_ids, NEW.holds, NEW.drawer, NEW.streaks, NEW.deck, NEW.started_at, NEW.started_ms)
       IS DISTINCT FROM
       (OLD.id, OLD.game_id, OLD.table_id, OLD.gn, OLD.rule, OLD.den_lang, OLD.stake, OLD.most_points, OLD.rake_bp, OLD.cap,
        OLD.player_ids, OLD.holds, OLD.drawer, OLD.streaks, OLD.deck, OLD.started_at, OLD.started_ms) THEN
        RAISE EXCEPTION 'chan round % keeps its setup and its terms', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'chan round % is over (status %): it changes no more', OLD.id, OLD.status
            USING ERRCODE = 'GAM03';
    END IF;

    IF NEW.moves < OLD.moves OR (OLD.ended_at IS NOT NULL AND (NEW.ended_at, NEW.winner, NEW.moves) IS DISTINCT FROM (OLD.ended_at, OLD.winner, OLD.moves)) THEN
        RAISE EXCEPTION 'chan round %: moves only grow, and an ended round takes no more', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.status = 2 AND OLD.ended_at IS NULL THEN
        RAISE EXCEPTION 'chan round % is settled only once it ended', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_chan_round_assert_update
    BEFORE UPDATE ON game.chan_round
    FOR EACH ROW EXECUTE FUNCTION game.chan_round_assert_update();

-- A seat of a round: its place in the playing order, its player, its hold; its net and rake written by the settlement.
CREATE TABLE game.chan_round_seat (
    round_id   bigint   NOT NULL REFERENCES game.chan_round (id),
    place      smallint NOT NULL,
    seat_no    smallint NOT NULL,
    player_id  bigint   NOT NULL REFERENCES identity.player (id),
    hold       bigint   NOT NULL,
    net        bigint,
    rake       bigint,
    PRIMARY KEY (round_id, place),
    CONSTRAINT uq_chan_round_seat_player UNIQUE (round_id, player_id),
    CONSTRAINT ck_chan_round_seat CHECK (
        place BETWEEN 0 AND 3 AND seat_no BETWEEN 1 AND 4 AND hold BETWEEN 0 AND 9007199254740991
        AND (net IS NULL) = (rake IS NULL) AND (net IS NULL OR (net >= -hold AND rake >= 0)))
);

CREATE INDEX ix_chan_round_seat_player ON game.chan_round_seat (player_id, round_id DESC);

-- A seat's result is written once, by the settlement, after the round moved to settled in the same transaction.
CREATE FUNCTION game.chan_round_seat_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    SELECT r.status INTO round_status FROM game.chan_round AS r WHERE r.id = NEW.round_id;
    IF (NEW.round_id, NEW.place, NEW.seat_no, NEW.player_id, NEW.hold) IS DISTINCT FROM (OLD.round_id, OLD.place, OLD.seat_no, OLD.player_id, OLD.hold)
       OR OLD.net IS NOT NULL OR NEW.net IS NULL OR round_status <> 2 THEN
        RAISE EXCEPTION 'the seat % of chan round % is written once, by its settlement', OLD.place, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_chan_round_seat_assert_update
    BEFORE UPDATE ON game.chan_round_seat
    FOR EACH ROW EXECUTE FUNCTION game.chan_round_seat_assert_update();

-- A move: a seat's (kind 1, with the client's command id when a client sent it) or the clock's (kind 2: the machine played every
-- clock run out at that time). The round is the replay of its setup and these, in order. The client sends a command again - the same
-- id - while no answer came (up to 100 times, GameState7992.ts:765-789): the command is found here and applied once.
CREATE TABLE game.chan_move (
    round_id    bigint   NOT NULL REFERENCES game.chan_round (id),
    seq         integer  NOT NULL,
    kind        smallint NOT NULL,
    place       smallint,
    player_id   bigint,
    command_id  text,
    -- Games.Chan.MoveText: "draw", "eat:42", "call:12,2,3"...
    move        text,
    -- Milliseconds of the database clock: what Round.Apply / Round.Elapse were given.
    at_ms       bigint   NOT NULL,
    PRIMARY KEY (round_id, seq),
    CONSTRAINT uq_chan_move_command UNIQUE (round_id, player_id, command_id),
    CONSTRAINT ck_chan_move_seq CHECK (seq >= 1),
    CONSTRAINT ck_chan_move_kind CHECK (
        (kind = 1 AND place BETWEEN 0 AND 3 AND player_id IS NOT NULL AND move IS NOT NULL)
        OR (kind = 2 AND place IS NULL AND player_id IS NULL AND command_id IS NULL AND move IS NULL)),
    CONSTRAINT ck_chan_move_command CHECK (command_id IS NULL OR command_id ~ '^[A-Za-z0-9_-]{1,64}$')
);

-- Moves are numbered without a gap and written only while their round plays. The round is read FOR SHARE.
CREATE FUNCTION game.chan_move_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    SELECT r.status, r.ended_at INTO seen FROM game.chan_round AS r WHERE r.id = NEW.round_id FOR SHARE;
    IF seen.status <> 1 OR seen.ended_at IS NOT NULL THEN
        RAISE EXCEPTION 'chan round % takes no more moves', NEW.round_id
            USING ERRCODE = 'GAM03';
    END IF;

    IF NEW.seq <> 1 AND NOT EXISTS (SELECT 1 FROM game.chan_move AS m WHERE m.round_id = NEW.round_id AND m.seq = NEW.seq - 1) THEN
        RAISE EXCEPTION 'chan round %: move % follows no move %', NEW.round_id, NEW.seq, NEW.seq - 1
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_chan_move_assert_insert
    BEFORE INSERT ON game.chan_move
    FOR EACH ROW EXECUTE FUNCTION game.chan_move_assert_insert();

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a Chan round's escrow, owned by its game.chan_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.ChanRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (70, 'chan_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The lobby as the owner approved it (Q11, 2026-11-07): three hall types, each with and without den lang; Suong and 4-7 without,
-- 4-11 with, Tu do both; tables of 2 and 4; entry x10 (Suong) or x10-x20; at most 20 points; 4 points least under 4-7 and 4-11.
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.chan_hall (id, hall_type, den_lang) VALUES (1, 1, 1), (2, 1, 2), (3, 2, 1), (4, 2, 2), (5, 3, 1), (6, 3, 2);

INSERT INTO game.chan_hall_rule (hall_id, rule, capacity, most_points, least_points, entry_least, entry_most)
SELECT h.id, r.rule, c.capacity, 20, r.least_points, 10, r.entry_most
  FROM game.chan_hall AS h
  JOIN (VALUES (1, 1, 0, 20), (1, 2, 4, 20), (2, 1, 0, 20), (2, 3, 0, 10), (2, 4, 4, 20)) AS r(den_lang, rule, least_points, entry_most)
    ON r.den_lang = h.den_lang
 CROSS JOIN (VALUES (2), (4)) AS c(capacity);

INSERT INTO game.chan_hall_stake (hall_id, stake)
SELECT h.id, s.stake
  FROM game.chan_hall AS h
  JOIN (VALUES (1, 1000), (1, 2000), (1, 5000), (2, 10000), (2, 20000), (2, 50000), (3, 100000), (3, 200000), (3, 500000)) AS s(hall_type, stake)
    ON s.hall_type = h.hall_type;

INSERT INTO game.chan_group (hall_id, rule, capacity, stake)
SELECT r.hall_id, r.rule, r.capacity, s.stake
  FROM game.chan_hall_rule AS r
  JOIN game.chan_hall_stake AS s ON s.hall_id = r.hall_id
 ORDER BY r.hall_id, r.rule, s.stake, r.capacity DESC;

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 408 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (408);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (408, false, now(), 'migration V320', 'Chan is brought in closed: it opens with game-switch 408 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.chan_hall, game.chan_hall_rule, game.chan_hall_stake, game.chan_group, game.chan_table, game.chan_seat,
                game.chan_memory, game.chan_round, game.chan_round_seat, game.chan_move TO platform_app;

GRANT INSERT (game_id, kind, group_id, code, hall_id, hall_type, rule, den_lang, stake, capacity, most_points, least_points, entry_least, entry_most)
    ON game.chan_table TO platform_app;
GRANT UPDATE (seq, closed_at) ON game.chan_table TO platform_app;

GRANT INSERT (table_id, player_id, seat_no, joined_at, last_seen_at) ON game.chan_seat TO platform_app;
GRANT UPDATE (last_seen_at, ready, ready_at, watched_rounds, left_at, left_reason) ON game.chan_seat TO platform_app;

GRANT INSERT (table_id, last_winner_id, last_right, updated_at) ON game.chan_memory TO platform_app;
GRANT UPDATE (last_winner_id, last_right, updated_at) ON game.chan_memory TO platform_app;

GRANT USAGE ON SEQUENCE game.chan_round_gn TO platform_app;
GRANT USAGE ON SEQUENCE game.chan_round_id_seq TO platform_app;
GRANT INSERT (id, game_id, table_id, gn, rule, den_lang, stake, most_points, rake_bp, cap, player_ids, holds, drawer, streaks, deck, started_at, started_ms, deadline)
    ON game.chan_round TO platform_app;
GRANT UPDATE (status, moves, deadline, ended_at, winner, nets, rakes, settled_at, voided_at) ON game.chan_round TO platform_app;

GRANT INSERT (round_id, place, seat_no, player_id, hold) ON game.chan_round_seat TO platform_app;
GRANT UPDATE (net, rake) ON game.chan_round_seat TO platform_app;

GRANT INSERT (round_id, seq, kind, place, player_id, command_id, move, at_ms) ON game.chan_move TO platform_app;
