-- Keno (the game family; one version so far, gid 415): its rounds, side bets, tickets, per-gate totals and per-player results,
-- the players' saved sets of numbers, the admin's pending results, the escrow kind of its rounds, its lease row and its switch -
-- inserted CLOSED (docs/THIET-KE-KENO.md section 4.3, owner approved 2026-11-05).
--
-- A house game: every side bet and every ticket stands alone against the house (house_capital), no balancing, no rake. Business
-- decisions - which gates ten balls win, what a gate or a ticket pays, which bets and tickets are taken - live in C# (Games.Keno,
-- Platform.Infrastructure.Games.Keno). This file declares what must hold whatever the code does:
--   * a round has no balls while it takes bets; the close writes them, once: drawn then, or laid by the admin's levers, the client
--     having no MD5 to keep them to; they never change after (CHECK, assert-only trigger)
--   * the number, minimum and schedule up to the settlement never change; ends_at changes only in the close; a round moves only
--     1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game                   (partial unique index, UNIQUE)
--   * bets, tickets, gate totals and positions are written only while their round is open; a player's result is written once,
--     only when the round is settled; a position only grows until then (no cancel in Keno)                          (triggers)
--   * a bet names one of the twenty side gates once per request, for a whole number of the smallest chip (1,000); a request
--     (round, player, idx) is the key a resent request meets                                                       (UNIQUE)
--   * a ticket is 2 to 8 different balls, rising, bought once under its number (round, player, index), at 10,000 or more in whole
--     chips, and never changed                                                                         (CHECK, UNIQUE, grants)
-- Its own tables and escrow kind, as the other house games': the reconciliations match escrow accounts with their own round ids.
-- Money never moves here: bets, tickets, settlement and voids are ledger transactions that write these rows in the same database
-- transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------------------------
-- What ten balls and a ticket's numbers are (Games.Keno.Draw, Games.Keno.TicketNumbers)
-- ---------------------------------------------------------------------------------------------------------------------

-- Ten different balls of 1..40, in the order they fell.
CREATE FUNCTION game.keno_balls_are_a_draw(balls smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(balls) = 1 AND cardinality(balls) = 10
           AND (SELECT count(DISTINCT b.ball) = 10 AND bool_and(b.ball BETWEEN 1 AND 40) FROM unnest(balls) AS b(ball))
$$;

-- Two to eight different balls of 1..40, rising: a ticket's numbers as the rules allow them and as they are stored.
CREATE FUNCTION game.keno_numbers_are_a_ticket(numbers smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(numbers) = 1 AND cardinality(numbers) BETWEEN 2 AND 8
           AND (SELECT bool_and(n.ball BETWEEN 1 AND 40) FROM unnest(numbers) AS n(ball))
           AND numbers = (SELECT array_agg(DISTINCT n.ball ORDER BY n.ball) FROM unnest(numbers) AS n(ball))
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.keno_round (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (415): the family's rounds of every version, told apart by it.
    game_id      smallint    NOT NULL,
    -- The game number players see ("#" + gn).
    gn           bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, balls drawn) - 3 settled - 5 frozen to void - 4 voided.
    status       smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens.
    min_stake    bigint      NOT NULL,
    -- The schedule (Games.Keno.RoundTimes): phase 0, betting, the lock, the balls (phase 3), settlement and phase 4, the end.
    opens_at     timestamptz NOT NULL,
    betting_at   timestamptz NOT NULL,
    closes_at    timestamptz NOT NULL,
    reveals_at   timestamptz NOT NULL,
    settles_at   timestamptz NOT NULL,
    ends_at      timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at    timestamptz,
    settled_at   timestamptz,
    voided_at    timestamptz,
    -- The ten balls in the order they fall: written by the close, on the wire only from reveals_at (phase 3).
    balls        smallint[],
    -- The close took the balls from one of the admin's levers rather than from a fair draw (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    steered      boolean     NOT NULL DEFAULT false,
    CONSTRAINT uq_keno_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_keno_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_keno_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_keno_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_keno_round_schedule CHECK (
        opens_at < betting_at AND betting_at < closes_at AND closes_at < reveals_at AND reveals_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_keno_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_keno_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_keno_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- A closed or settled round has its balls; an open or refunded one never had them.
    CONSTRAINT ck_keno_round_balls CHECK ((balls IS NOT NULL) = (status IN (2, 3)) AND (balls IS NULL OR game.keno_balls_are_a_draw(balls))),
    CONSTRAINT ck_keno_round_steered CHECK (NOT steered OR status IN (2, 3))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_keno_round_live ON game.keno_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions; the number, minimum and schedule up to the settlement never change; the
-- balls and the steered mark are written by the close alone, ends_at changes there alone. Assert-only: it decides nothing, it refuses
-- (CLAUDE.md section 8).
CREATE FUNCTION game.keno_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'keno round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at) THEN
        RAISE EXCEPTION 'keno round % keeps the number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.balls, NEW.steered, NEW.ends_at) IS DISTINCT FROM (OLD.balls, OLD.steered, OLD.ends_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'keno round % keeps its balls and its end once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'keno round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_keno_round_assert_transition
    BEFORE UPDATE ON game.keno_round
    FOR EACH ROW EXECUTE FUNCTION game.keno_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions, gate totals, bets and tickets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked - side bets and tickets - and, written once by the settlement, what the
-- round gave back.
CREATE TABLE game.keno_round_player (
    round_id      bigint      NOT NULL REFERENCES game.keno_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_keno_round_player_stake CHECK (stake BETWEEN 1000 AND 9007199254740991),
    CONSTRAINT ck_keno_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_keno_round_player_player ON game.keno_round_player (player_id, round_id DESC);

-- Each side gate's money in a round, kept by the bet batches: the table totals the client is told (tbd). Tickets are not here.
CREATE TABLE game.keno_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.keno_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    -- The twenty side gates (Config3995.ts MAP_BET_BOX 1..20); 21 is the tickets', not a gate.
    CONSTRAINT ck_keno_round_gate_gate CHECK (gate BETWEEN 1 AND 20),
    CONSTRAINT ck_keno_round_gate_stake CHECK (stake BETWEEN 1000 AND 9007199254740991)
);

-- One row per gate of a request. (round, player, idx) is the request the client numbered: resent, it finds its rows.
CREATE TABLE game.keno_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: tells, after a batch whose outcome was unknown, whether it went in.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- The client's request number (idx).
    idx           bigint      NOT NULL,
    gate          smallint    NOT NULL,
    -- What this request took on this gate - never its total: a whole number of the smallest chip (Games.Keno.RoundRules.StakeUnit).
    amount        bigint      NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_keno_bet_request_gate UNIQUE (round_id, player_id, idx, gate),
    CONSTRAINT uq_keno_bet_id_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_keno_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.keno_round_player (round_id, player_id),
    CONSTRAINT ck_keno_bet_idx CHECK (idx >= 0),
    CONSTRAINT ck_keno_bet_gate CHECK (gate BETWEEN 1 AND 20),
    CONSTRAINT ck_keno_bet_amount CHECK (amount BETWEEN 1000 AND 9007199254740991 AND amount % 1000 = 0)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_keno_bet_round ON game.keno_bet (round_id, id);

-- One row per ticket (the client's bet-number-request, docs/HOP-DONG-KENO.md section 3.2): bought once under its number in the round,
-- never changed.
CREATE TABLE game.keno_ticket (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the order arrives: the ledger key, what an order whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that bought it (no foreign key, as a bet's).
    login_id      bigint      NOT NULL,
    -- The client's number of the ticket in the round (index): the key a resent order meets.
    ticket_index  integer     NOT NULL,
    -- Its numbers, rising.
    numbers       smallint[]  NOT NULL,
    -- Its whole price.
    amount        bigint      NOT NULL,
    -- The client's command that bought it.
    command_id    text        NOT NULL,
    bought_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_keno_ticket_index UNIQUE (round_id, player_id, ticket_index),
    CONSTRAINT fk_keno_ticket_position FOREIGN KEY (round_id, player_id) REFERENCES game.keno_round_player (round_id, player_id),
    CONSTRAINT ck_keno_ticket_index CHECK (ticket_index >= 1),
    CONSTRAINT ck_keno_ticket_numbers CHECK (game.keno_numbers_are_a_ticket(numbers)),
    CONSTRAINT ck_keno_ticket_amount CHECK (amount BETWEEN 10000 AND 9007199254740991 AND amount % 1000 = 0),
    CONSTRAINT ck_keno_ticket_command CHECK (char_length(command_id) BETWEEN 1 AND 128)
);

-- A round's tickets in purchase order: the settlement; an order's tickets.
CREATE INDEX ix_keno_ticket_round ON game.keno_ticket (round_id, id);
CREATE INDEX ix_keno_ticket_request ON game.keno_ticket (request_id);

-- Every statement that inserts bets, tickets, gate totals or positions, or changes a gate total: all their rounds are open. The round
-- is read FOR SHARE - the lock a bet batch and a ticket order take on it - so a statement that slips in beside a close waits for it,
-- and is then refused (as V190 does for Roulette).
CREATE FUNCTION game.keno_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.keno_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'keno round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_keno_bet_assert_insert_open
    AFTER INSERT ON game.keno_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.keno_assert_written_while_round_open();

CREATE TRIGGER trg_keno_ticket_assert_insert_open
    AFTER INSERT ON game.keno_ticket
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.keno_assert_written_while_round_open();

CREATE TRIGGER trg_keno_round_gate_assert_insert_open
    AFTER INSERT ON game.keno_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.keno_assert_written_while_round_open();

CREATE TRIGGER trg_keno_round_gate_assert_update_open
    AFTER UPDATE ON game.keno_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.keno_assert_written_while_round_open();

CREATE TRIGGER trg_keno_round_player_assert_insert_open
    AFTER INSERT ON game.keno_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.keno_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result its stake only GROWS, and only while its round is open; the
-- result is written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own
-- (CLAUDE.md section 3.3): it reads the round and compares the rows.
CREATE FUNCTION game.keno_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a keno position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the keno position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.keno_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the keno position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a keno position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_keno_round_player_assert_update
    BEFORE UPDATE ON game.keno_round_player
    FOR EACH ROW EXECUTE FUNCTION game.keno_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The players' saved sets of numbers ("Lưu bộ số khi mua"; the client's action/3995/getSaveNumbers): no money, no round. A set saved
-- again moves to the top; the twenty newest are what the client shows.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.keno_saved_set (
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    numbers    smallint[]  NOT NULL,
    saved_at   timestamptz NOT NULL,
    PRIMARY KEY (player_id, numbers),
    CONSTRAINT ck_keno_saved_set_numbers CHECK (game.keno_numbers_are_a_ticket(numbers))
);

CREATE INDEX ix_keno_saved_set_newest ON game.keno_saved_set (player_id, saved_at DESC);

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chinh cau): one pending set of ten balls per game, laid by the next close (docs/THIET-KE-KENO.md 4.13). As
-- game.roulette_result_override (V190), with the reason a close refused it.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.keno_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- The ten balls; the close draws the order they fall in.
    balls            smallint[]  NOT NULL,
    -- 1 pending (waits for the next close) - 2 applied - 3 cancelled (by the admin, or by a close: reason).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    -- Why a close cancelled it (it would have hit a jackpot ticket in full while the jackpot does not pop).
    reason           text,
    CONSTRAINT ck_kro_balls CHECK (game.keno_balls_are_a_draw(balls)),
    CONSTRAINT ck_kro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_kro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_kro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL)),
    CONSTRAINT ck_kro_reason CHECK (reason IS NULL OR status = 3)
);

CREATE UNIQUE INDEX uq_keno_result_override_pending ON game.keno_result_override (game_id) WHERE status = 1;
CREATE INDEX ix_keno_result_override_game ON game.keno_result_override (game_id, status);

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a Keno round's escrow, owned by its game.keno_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.KenoRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (64, 'keno_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 415 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (415);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (415, false, now(), 'migration V240', 'Keno is brought in closed: it opens with game-switch 415 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.keno_round, game.keno_round_player, game.keno_round_gate, game.keno_bet, game.keno_ticket, game.keno_saved_set TO platform_app;

-- A round is inserted open, with what it is played under; only a transition moves it, and only the close writes its balls.
GRANT INSERT (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at) ON game.keno_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, balls, steered, ends_at) ON game.keno_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.keno_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.keno_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.keno_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.keno_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, idx, gate, amount) ON game.keno_bet TO platform_app;

-- A ticket is inserted whole and never changed.
GRANT INSERT (request_id, round_id, player_id, login_id, ticket_index, numbers, amount, command_id) ON game.keno_ticket TO platform_app;

GRANT INSERT (player_id, numbers, saved_at) ON game.keno_saved_set TO platform_app;
GRANT UPDATE (saved_at) ON game.keno_saved_set TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied or refused.
GRANT SELECT ON game.keno_result_override TO backoffice_app;
GRANT INSERT (game_id, balls, created_by, note) ON game.keno_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.keno_result_override TO backoffice_app;
GRANT SELECT ON game.keno_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at, reason) ON game.keno_result_override TO platform_app;
