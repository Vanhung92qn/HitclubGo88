-- Co Up (the game family; its only version is gid 402, cc30 service "7993"): its tables - public ones made for a lobby group (a stake
-- and a clock), private ones behind a four-digit code - their seats, the players' auto-ready setting, the rounds with the secret
-- arrangement of their face-down pieces, the moves, the escrow kind of its rounds, its lease row and its switch - inserted CLOSED
-- (docs/THIET-KE-CO-UP.md section 6, owner approved 2026-11-07).
--
-- Two players, no house in the game: the loser pays the winner, the house takes a 2% rake. Business decisions - which moves are
-- legal, how a round ends, what it pays - live in C# (Games.CoUp, Platform.Infrastructure.Games.CoUp). This file declares what must
-- hold whatever the code does:
--   * a round moves only 1 -> 2 -> 3, 1 -> 4 or 2 -> 4; its players, stake, clock and arrangement never change; its result and money
--     are written once, when it ends; its banks never grow; its ply grows one move at a time, only while it is played
--     (CHECK, assert-only trigger)
--   * at most one live round (1 or 2) per table; game numbers are unique per game                        (partial unique index, UNIQUE)
--   * a move is written with its round's ply, once, and never changes; a client's command is applied once  (PRIMARY KEY, UNIQUE)
--   * a player sits at one Co Up table at a time; a private code is unique among the open tables         (partial unique indexes)
-- Money never moves here: the escrow at the start, the settlement and voids are ledger transactions that write these rows in the
-- same database transaction (PostgresLedger.PostWithinLockedAsync).
--
-- The arrangement is the round's secret (docs/THIET-KE-CO-UP.md section 9): nothing but the store reads it, no view selects it.

-- ---------------------------------------------------------------------------------------------------------------------
-- Tables, seats, settings
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.coup_table (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (402): the family's tables of every version, told apart by it.
    game_id      smallint    NOT NULL,
    -- 1 public (a lobby group's: anybody who picks the group may sit) - 2 private (behind its code).
    kind         smallint    NOT NULL,
    -- The private table's code, four digits ("Ma ban", PASSWORD_LENGTH 4); none for a public table.
    code         text,
    -- The stake ("tien ban", whole coins) and the clock: 5 minutes (30 s a move, x2 after) or 10 (60 s, x3).
    stake        bigint      NOT NULL,
    minutes      smallint    NOT NULL,
    -- The client's phase: 0 waiting, 9 confirming ready, 7 preparing, 1 playing, 5 showing the result, 6 finished.
    phase        smallint    NOT NULL DEFAULT 0,
    phase_at     timestamptz NOT NULL,
    -- When the driver moves the phase on (or sends away who did not act): none while a round is played - its clock rules.
    phase_until  timestamptz,
    -- Who moves first in the next round: the loser of the last, the other player after a draw; none - drawn by lot.
    next_red     bigint      REFERENCES identity.player (id),
    -- Bumped by every change the narrators of every host must tell: they read the table again when it moves.
    seq          bigint      NOT NULL DEFAULT 0,
    created_at   timestamptz NOT NULL DEFAULT now(),
    -- A table closes when its last player leaves; a closed table never opens again.
    closed_at    timestamptz,
    CONSTRAINT ck_coup_table_kind CHECK (kind IN (1, 2)),
    CONSTRAINT ck_coup_table_code CHECK ((kind = 2) = (code IS NOT NULL) AND (code IS NULL OR code ~ '^[0-9]{4}$')),
    -- Ten stakes is the most a round moves: within the client's 2^53 - 1.
    CONSTRAINT ck_coup_table_stake CHECK (stake >= 1000 AND stake <= 900719925474099),
    CONSTRAINT ck_coup_table_minutes CHECK (minutes IN (5, 10)),
    CONSTRAINT ck_coup_table_phase CHECK (phase IN (0, 9, 7, 1, 5, 6)),
    CONSTRAINT ck_coup_table_seq CHECK (seq >= 0),
    CONSTRAINT ck_coup_table_closed CHECK (closed_at IS NULL OR closed_at >= created_at)
);

-- A code names one open table of the game.
CREATE UNIQUE INDEX uq_coup_table_code ON game.coup_table (game_id, code) WHERE kind = 2 AND closed_at IS NULL;
CREATE INDEX ix_coup_table_open ON game.coup_table (game_id, stake, minutes) WHERE closed_at IS NULL;

-- What a table is never changes; its seq only grows; a closed table changes no more. Assert-only (CLAUDE.md section 8).
CREATE FUNCTION game.coup_table_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.kind, NEW.code, NEW.stake, NEW.minutes, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.kind, OLD.code, OLD.stake, OLD.minutes, OLD.created_at)
       OR NEW.seq <= OLD.seq
       OR OLD.closed_at IS NOT NULL THEN
        RAISE EXCEPTION 'coup table % keeps what it is, its seq only grows, and a closed table changes no more', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_coup_table_assert_update
    BEFORE UPDATE ON game.coup_table
    FOR EACH ROW EXECUTE FUNCTION game.coup_table_assert_update();

-- A player at a table: from sitting to leaving (and why it left, for the message its client shows).
CREATE TABLE game.coup_seat (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id      bigint      NOT NULL REFERENCES game.coup_table (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    -- The table's host (pi[5]): who made it or sat first; the other becomes host when the host leaves.
    host          boolean     NOT NULL,
    ready         boolean     NOT NULL DEFAULT false,
    confirmed     boolean     NOT NULL DEFAULT false,
    -- After a round: 0 not decided, 1 plays again, 2 does not.
    rematch       smallint    NOT NULL DEFAULT 0,
    auto_rematch  boolean     NOT NULL DEFAULT false,
    joined_at     timestamptz NOT NULL,
    -- Refreshed while a socket of the player watches the table: a waiting seat nobody watches is closed.
    last_seen_at  timestamptz NOT NULL,
    left_at       timestamptz,
    -- Why it left: 0 asked to; otherwise the reason the client is told (CoUpLeave).
    left_reason   smallint,
    CONSTRAINT ck_coup_seat_rematch CHECK (rematch IN (0, 1, 2)),
    CONSTRAINT ck_coup_seat_left CHECK ((left_at IS NULL) = (left_reason IS NULL) AND (left_at IS NULL OR left_at >= joined_at))
);

-- A player sits at one Co Up table at a time.
CREATE UNIQUE INDEX uq_coup_seat_player ON game.coup_seat (player_id) WHERE left_at IS NULL;
CREATE INDEX ix_coup_seat_table ON game.coup_seat (table_id) WHERE left_at IS NULL;
CREATE INDEX ix_coup_seat_left ON game.coup_seat (player_id, left_at DESC) WHERE left_at IS NOT NULL;

CREATE FUNCTION game.coup_seat_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.table_id, NEW.player_id, NEW.joined_at) IS DISTINCT FROM (OLD.id, OLD.table_id, OLD.player_id, OLD.joined_at)
       OR (OLD.left_at IS NOT NULL AND NEW IS DISTINCT FROM OLD) THEN
        RAISE EXCEPTION 'coup seat % keeps its table, its player and its joining, and a left seat changes no more', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_coup_seat_assert_update
    BEFORE UPDATE ON game.coup_seat
    FOR EACH ROW EXECUTE FUNCTION game.coup_seat_assert_update();

-- The player's "tu dong san sang" (auto ready) setting: told back in sard, kept across tables (the client's default is on).
CREATE TABLE game.coup_setting (
    player_id   bigint      PRIMARY KEY REFERENCES identity.player (id),
    auto_ready  boolean     NOT NULL,
    updated_at  timestamptz NOT NULL
);

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds and moves
-- ---------------------------------------------------------------------------------------------------------------------

-- The game numbers players see, and the rounds' ids: both drawn before the ledger transaction that opens a round, outside its retries
-- (the idempotency key names the id; a second try with a new id would meet the live round of the table and write nothing).
CREATE SEQUENCE game.coup_round_gn AS bigint;
CREATE SEQUENCE game.coup_round_id AS bigint;

CREATE TABLE game.coup_round (
    id              bigint      PRIMARY KEY,
    game_id         smallint    NOT NULL,
    table_id        bigint      NOT NULL REFERENCES game.coup_table (id),
    gn              bigint      NOT NULL,
    -- Red moves first (team 1 on the wire); both are fixed when the round opens.
    red_player      bigint      NOT NULL REFERENCES identity.player (id),
    black_player    bigint      NOT NULL REFERENCES identity.player (id),
    stake           bigint      NOT NULL,
    bank_ms         bigint      NOT NULL,
    turn_ms         bigint      NOT NULL,
    speed_rate      smallint    NOT NULL,
    -- THE SECRET: what each face-down piece really is, 15 digits for Red then 15 for Black (Games.CoUp.Arrangement).
    arrangement     text        NOT NULL,
    -- 1 playing - 2 ended (its result written, its money not yet) - 3 settled - 4 voided (both escrows back).
    status          smallint    NOT NULL DEFAULT 1,
    started_at      timestamptz NOT NULL,
    -- When the turn of the side to move began (the first turn starts after the preparing phase).
    turn_at         timestamptz NOT NULL,
    ply             integer     NOT NULL DEFAULT 0,
    red_bank_ms     bigint      NOT NULL,
    black_bank_ms   bigint      NOT NULL,
    -- A draw offer waiting for an answer, and who has offered in this round (once each, the rules image LC3).
    offer_by        bigint      REFERENCES identity.player (id),
    offer_at        timestamptz,
    red_offered     boolean     NOT NULL DEFAULT false,
    black_offered   boolean     NOT NULL DEFAULT false,
    -- The last answer to an offer (1 accepted, 2 not - a move or the offer's time running out counts as not), told to its maker once.
    offer_answer    smallint,
    offer_answer_at timestamptz,
    -- The result, written once when the round ends: 1 Red, 2 Black, none a draw; the reason (Games.CoUp.EndReason).
    ended_at        timestamptz,
    winner          smallint,
    reason          smallint,
    -- Its money (Games.CoUp.Payout): who gains, what moves, the rake, the parts the result screen shows, the check detail (tn).
    gainer          smallint,
    amount          bigint,
    rake            bigint,
    table_money     bigint,
    capture_money   bigint,
    check_money     bigint,
    red_capture_net bigint,
    protected       boolean,
    check_detail    text,
    settled_at      timestamptz,
    voided_at       timestamptz,
    CONSTRAINT ck_coup_round_players CHECK (red_player <> black_player),
    CONSTRAINT ck_coup_round_status CHECK (status IN (1, 2, 3, 4)),
    CONSTRAINT ck_coup_round_stake CHECK (stake >= 1000 AND stake <= 900719925474099),
    CONSTRAINT ck_coup_round_clock CHECK (bank_ms > 0 AND turn_ms > 0 AND speed_rate >= 1),
    CONSTRAINT ck_coup_round_arrangement CHECK (arrangement ~ '^[1-6]{30}$'),
    CONSTRAINT ck_coup_round_ply CHECK (ply >= 0),
    CONSTRAINT ck_coup_round_banks CHECK (red_bank_ms >= 0 AND black_bank_ms >= 0 AND red_bank_ms <= bank_ms AND black_bank_ms <= bank_ms),
    CONSTRAINT ck_coup_round_offer CHECK ((offer_by IS NULL) = (offer_at IS NULL) AND (offer_answer IS NULL) = (offer_answer_at IS NULL)
                                          AND (offer_answer IS NULL OR offer_answer IN (1, 2))),
    CONSTRAINT ck_coup_round_result CHECK (
        (status = 1 AND ended_at IS NULL AND reason IS NULL AND winner IS NULL AND amount IS NULL)
        OR (status IN (2, 3) AND ended_at IS NOT NULL AND reason BETWEEN 1 AND 7 AND (winner IS NULL OR winner IN (1, 2))
            AND amount BETWEEN 0 AND 10 * stake AND rake BETWEEN 0 AND amount AND (gainer IS NULL) = (amount = 0)
            AND (gainer IS NULL OR gainer IN (1, 2)))
        OR status = 4),
    CONSTRAINT ck_coup_round_settled CHECK ((status = 3) = (settled_at IS NOT NULL) AND (status = 4) = (voided_at IS NOT NULL))
);

-- One live round per table: the next opens only once the money of the last is done.
CREATE UNIQUE INDEX uq_coup_round_live ON game.coup_round (table_id) WHERE status IN (1, 2);
CREATE UNIQUE INDEX uq_coup_round_gn ON game.coup_round (game_id, gn);
CREATE INDEX ix_coup_round_table ON game.coup_round (table_id, id DESC);
CREATE INDEX ix_coup_round_red ON game.coup_round (red_player, id DESC);
CREATE INDEX ix_coup_round_black ON game.coup_round (black_player, id DESC);
CREATE INDEX ix_coup_round_open ON game.coup_round (game_id) WHERE status IN (1, 2);

-- Every UPDATE of a round is one of its transitions or what its state may write. Assert-only: it decides nothing, it refuses.
CREATE FUNCTION game.coup_round_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.table_id, NEW.gn, NEW.red_player, NEW.black_player, NEW.stake, NEW.bank_ms, NEW.turn_ms,
        NEW.speed_rate, NEW.arrangement, NEW.started_at)
       IS DISTINCT FROM
       (OLD.id, OLD.game_id, OLD.table_id, OLD.gn, OLD.red_player, OLD.black_player, OLD.stake, OLD.bank_ms, OLD.turn_ms,
        OLD.speed_rate, OLD.arrangement, OLD.started_at) THEN
        RAISE EXCEPTION 'coup round % keeps its players, its stake, its clock and its arrangement', OLD.id USING ERRCODE = 'GAM04';
    END IF;

    IF NOT (NEW.status = OLD.status
            OR (OLD.status = 1 AND NEW.status IN (2, 4))
            OR (OLD.status = 2 AND NEW.status IN (3, 4))) THEN
        RAISE EXCEPTION 'coup round % moves only 1 -> 2 -> 3, 1 -> 4 or 2 -> 4, not % -> %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM04';
    END IF;

    -- The game is played only while the round is 1: its ply, its turn, its banks and its offers change then, and the move that ends
    -- it is the last (the same UPDATE writes the ply and the end).
    IF OLD.status <> 1 AND (NEW.ply, NEW.turn_at, NEW.red_bank_ms, NEW.black_bank_ms, NEW.offer_by, NEW.offer_at, NEW.red_offered, NEW.black_offered,
                            NEW.offer_answer, NEW.offer_answer_at)
                           IS DISTINCT FROM
                           (OLD.ply, OLD.turn_at, OLD.red_bank_ms, OLD.black_bank_ms, OLD.offer_by, OLD.offer_at, OLD.red_offered, OLD.black_offered,
                            OLD.offer_answer, OLD.offer_answer_at) THEN
        RAISE EXCEPTION 'coup round % is no longer played', OLD.id USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.ply NOT IN (OLD.ply, OLD.ply + 1) OR NEW.red_bank_ms > OLD.red_bank_ms OR NEW.black_bank_ms > OLD.black_bank_ms
       OR (OLD.red_offered AND NOT NEW.red_offered) OR (OLD.black_offered AND NOT NEW.black_offered) THEN
        RAISE EXCEPTION 'coup round %: one move at a time, banks only run down, an offer made stays made', OLD.id USING ERRCODE = 'GAM04';
    END IF;

    -- The result and the money are written by the transition that ends the round (1 -> 2), once.
    IF OLD.status <> 1 AND (NEW.ended_at, NEW.winner, NEW.reason, NEW.gainer, NEW.amount, NEW.rake, NEW.table_money, NEW.capture_money,
                            NEW.check_money, NEW.red_capture_net, NEW.protected, NEW.check_detail)
                           IS DISTINCT FROM
                           (OLD.ended_at, OLD.winner, OLD.reason, OLD.gainer, OLD.amount, OLD.rake, OLD.table_money, OLD.capture_money,
                            OLD.check_money, OLD.red_capture_net, OLD.protected, OLD.check_detail) THEN
        RAISE EXCEPTION 'coup round %: its result is written once, when it ends', OLD.id USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_coup_round_assert_update
    BEFORE UPDATE ON game.coup_round
    FOR EACH ROW EXECUTE FUNCTION game.coup_round_assert_update();

-- A move as played: what moved (its true kind, now face up), what it took (its true kind, and whether it was face down), the status it
-- left the other side in (bs), the client's command that played it, and the clock.
CREATE TABLE game.coup_move (
    round_id         bigint      NOT NULL REFERENCES game.coup_round (id),
    ply              integer     NOT NULL,
    player_id        bigint      NOT NULL REFERENCES identity.player (id),
    command_id       text        NOT NULL,
    from_sq          smallint    NOT NULL,
    to_sq            smallint    NOT NULL,
    kind             smallint    NOT NULL,
    flipped          boolean     NOT NULL,
    captured         smallint,
    captured_hidden  boolean     NOT NULL,
    status           smallint    NOT NULL,
    played_at        timestamptz NOT NULL,
    spent_ms         bigint      NOT NULL,
    bank_after_ms    bigint      NOT NULL,
    PRIMARY KEY (round_id, ply),
    CONSTRAINT uq_coup_move_command UNIQUE (round_id, player_id, command_id),
    CONSTRAINT ck_coup_move_ply CHECK (ply >= 1),
    CONSTRAINT ck_coup_move_squares CHECK (from_sq BETWEEN 0 AND 89 AND to_sq BETWEEN 0 AND 89 AND from_sq <> to_sq),
    CONSTRAINT ck_coup_move_kind CHECK (kind BETWEEN 1 AND 7 AND (captured IS NULL OR captured BETWEEN 1 AND 6)),
    CONSTRAINT ck_coup_move_hidden CHECK (captured IS NOT NULL OR NOT captured_hidden),
    CONSTRAINT ck_coup_move_status CHECK (status BETWEEN 0 AND 3),
    CONSTRAINT ck_coup_move_clock CHECK (spent_ms >= 0 AND bank_after_ms >= 0)
);

-- A move is written by the transaction that moved its round's ply to it (the round row locked by that UPDATE).
CREATE FUNCTION game.coup_move_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_ply integer;
    round_status smallint;
BEGIN
    SELECT r.ply, r.status INTO round_ply, round_status FROM game.coup_round AS r WHERE r.id = NEW.round_id;
    IF round_ply IS DISTINCT FROM NEW.ply OR round_status NOT IN (1, 2) THEN
        RAISE EXCEPTION 'coup move % of round % is written with its round''s ply, while the round is played', NEW.ply, NEW.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_coup_move_assert_insert
    BEFORE INSERT ON game.coup_move
    FOR EACH ROW EXECUTE FUNCTION game.coup_move_assert_insert();

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a Co Up round's escrow, owned by its game.coup_round id - ten stakes of each player while it is played.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.CoUpRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (71, 'co_up_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 402 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (402);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (402, false, now(), 'migration V330', 'Co Up is brought in closed: it opens with game-switch 402 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.coup_table, game.coup_seat, game.coup_setting, game.coup_round, game.coup_move TO platform_app;

GRANT INSERT (game_id, kind, code, stake, minutes, phase, phase_at, phase_until) ON game.coup_table TO platform_app;
GRANT UPDATE (phase, phase_at, phase_until, next_red, seq, closed_at) ON game.coup_table TO platform_app;

GRANT INSERT (table_id, player_id, host, ready, auto_rematch, joined_at, last_seen_at) ON game.coup_seat TO platform_app;
GRANT UPDATE (host, ready, confirmed, rematch, auto_rematch, last_seen_at, left_at, left_reason) ON game.coup_seat TO platform_app;

GRANT INSERT (player_id, auto_ready, updated_at) ON game.coup_setting TO platform_app;
GRANT UPDATE (auto_ready, updated_at) ON game.coup_setting TO platform_app;

GRANT USAGE ON SEQUENCE game.coup_round_gn, game.coup_round_id TO platform_app;
GRANT INSERT (id, game_id, table_id, gn, red_player, black_player, stake, bank_ms, turn_ms, speed_rate, arrangement, started_at, turn_at,
              red_bank_ms, black_bank_ms)
    ON game.coup_round TO platform_app;
GRANT UPDATE (status, turn_at, ply, red_bank_ms, black_bank_ms, offer_by, offer_at, red_offered, black_offered, offer_answer, offer_answer_at,
              ended_at, winner, reason,
              gainer, amount, rake, table_money, capture_money, check_money, red_capture_net, protected, check_detail, settled_at, voided_at)
    ON game.coup_round TO platform_app;

GRANT INSERT (round_id, ply, player_id, command_id, from_sq, to_sq, kind, flipped, captured, captured_hidden, status, played_at, spent_ms,
              bank_after_ms)
    ON game.coup_move TO platform_app;
