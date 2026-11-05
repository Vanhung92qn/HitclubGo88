-- Xeng (the game family; first version "Xeng Tai Xiu", gid 404): its rounds, bets, per-gate totals and per-player results, the
-- admin's pending results, the escrow kind of its rounds, its lease row and its switch - inserted CLOSED
-- (docs/THIET-KE-XENG.md section 4.3, owner approved 2026-11-05).
--
-- A house game: every bet stands alone against the house (house_capital), no balancing, no rake. Business decisions - what a cell
-- or a score pays, which bets are taken, which result the levers lay - live in C# (Games.Xeng, Platform.Infrastructure.Games.Xeng).
-- This file declares what must hold whatever the code does:
--   * a round has no result while it takes bets; the close writes it, once: drawn then, or laid by the admin's levers, the client
--     having no MD5 to keep it to; it never changes after (CHECK, assert-only trigger). The result's full rules (LUCKY first and only
--     then picks, picks never JACKPOT or LUCKY nor a picture twice) are Games.Xeng.RoundResult's: every reading of a round builds
--     one, so a row against them is never paid
--   * the number, minimum and schedule up to the reveal never change; settles_at and ends_at change only in the close, the light's
--     run and the payouts lasting as long as the result needs; a round moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game              (partial unique index, UNIQUE)
--   * bets, gate totals and positions are written only while their round is open; a player's result is written once, only when
--     the round is settled                                                                                     (triggers)
--   * a bet names one of the client's 10 gates once per request, for a whole number of the smallest chip (1,000); a request
--     (round, player, command id) is the key a resent request meets - the client numbers no request (idx) of Xeng's (UNIQUE)
-- Its own tables and escrow kind, as Roulette's: the reconciliations match escrow accounts with their own round ids. Money never
-- moves here: bets, settlement and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.xeng_round (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (404 for "Xeng Tai Xiu"): the family's rounds of every version, told apart by it.
    game_id      smallint    NOT NULL,
    -- The game number players see ("#" + gn, six digits).
    gn           bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, result drawn) - 3 settled - 5 frozen to void - 4 voided.
    status       smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens.
    min_stake    bigint      NOT NULL,
    -- The schedule (Games.Xeng.RoundTimes): phase 0, betting, the lock, the light's run, settlement and phase 4, the end.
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
    -- The Tai/Xiu score, 1..13, and where the light stops - one cell, or LUCKY's cell then 2 or 3 picks, cells 1..24: written
    -- by the close, on the wire only with phase 3.
    score        smallint,
    cells        smallint[],
    -- The close took the result from one of the admin's levers rather than from a fair draw (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    steered      boolean     NOT NULL DEFAULT false,
    CONSTRAINT uq_xeng_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_xeng_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_xeng_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_xeng_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_xeng_round_schedule CHECK (
        opens_at < betting_at AND betting_at < closes_at AND closes_at < reveals_at AND reveals_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_xeng_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_xeng_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_xeng_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- A closed or settled round has its result; an open or refunded one never had one.
    CONSTRAINT ck_xeng_round_result CHECK (
        (score IS NOT NULL) = (status IN (2, 3)) AND (cells IS NOT NULL) = (score IS NOT NULL)
        AND (score IS NULL OR score BETWEEN 1 AND 13)
        AND (cells IS NULL OR (cardinality(cells) IN (1, 3, 4) AND array_ndims(cells) = 1 AND array_position(cells, NULL) IS NULL
                               AND 1 <= ALL (cells) AND 24 >= ALL (cells)))),
    CONSTRAINT ck_xeng_round_steered CHECK (NOT steered OR status IN (2, 3))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_xeng_round_live ON game.xeng_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions; the number, minimum and schedule up to the reveal never change; the
-- result, the steered mark, settles_at and ends_at are written by the close alone. Assert-only: it decides nothing, it refuses
-- (CLAUDE.md section 8).
CREATE FUNCTION game.xeng_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'xeng round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at) THEN
        RAISE EXCEPTION 'xeng round % keeps the number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.score, NEW.cells, NEW.steered, NEW.settles_at, NEW.ends_at) IS DISTINCT FROM (OLD.score, OLD.cells, OLD.steered, OLD.settles_at, OLD.ends_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'xeng round % keeps its result and its end once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'xeng round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xeng_round_assert_transition
    BEFORE UPDATE ON game.xeng_round
    FOR EACH ROW EXECUTE FUNCTION game.xeng_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions, gate totals and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked, and - written once, by the settlement - what the round gave back.
CREATE TABLE game.xeng_round_player (
    round_id      bigint      NOT NULL REFERENCES game.xeng_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_xeng_round_player_stake CHECK (stake BETWEEN 1000 AND 9007199254740991),
    CONSTRAINT ck_xeng_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_xeng_round_player_player ON game.xeng_round_player (player_id, round_id DESC);

-- Each gate's money in a round, kept by the bet batches: the table totals the client is told (tbd).
CREATE TABLE game.xeng_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.xeng_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    -- The client's 10 boxes (Config3985.ts MAP_BET_BOX).
    CONSTRAINT ck_xeng_round_gate_gate CHECK (gate BETWEEN 1 AND 10),
    CONSTRAINT ck_xeng_round_gate_stake CHECK (stake BETWEEN 1000 AND 9007199254740991)
);

-- One row per gate of a request. (round, player, command_id) is the request the client sent: resent, it finds its rows.
CREATE TABLE game.xeng_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: tells, after a batch whose outcome was unknown, whether it went in.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- The client's command id (a UUID without its dashes - 32 hex digits - that its network layer keeps when it resends,
    -- game-network.ts:1983-1988; HOP-DONG-XENG section 4.1). Letters, digits, '-' and '_' only: never a character PostgreSQL text
    -- cannot hold, never one the batch's intent uses as a separator.
    command_id    text        NOT NULL,
    gate          smallint    NOT NULL,
    -- What this request took on this gate - never its total: a whole number of the smallest chip (Games.Xeng.RoundRules.StakeUnit).
    amount        bigint      NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_xeng_bet_request_gate UNIQUE (round_id, player_id, command_id, gate),
    CONSTRAINT uq_xeng_bet_id_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_xeng_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.xeng_round_player (round_id, player_id),
    CONSTRAINT ck_xeng_bet_command CHECK (command_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_xeng_bet_gate CHECK (gate BETWEEN 1 AND 10),
    CONSTRAINT ck_xeng_bet_amount CHECK (amount BETWEEN 1000 AND 9007199254740991 AND amount % 1000 = 0)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_xeng_bet_round ON game.xeng_bet (round_id, id);

-- Every statement that inserts bets, gate totals or positions, or changes a gate total: all their rounds are open. The round is
-- read FOR SHARE - the lock a bet batch takes on it - so a statement that slips in beside a close waits for it, and is then
-- refused (as V009 does for Tai Xiu).
CREATE FUNCTION game.xeng_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.xeng_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'xeng round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xeng_bet_assert_insert_open
    AFTER INSERT ON game.xeng_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xeng_assert_written_while_round_open();

CREATE TRIGGER trg_xeng_round_gate_assert_insert_open
    AFTER INSERT ON game.xeng_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xeng_assert_written_while_round_open();

CREATE TRIGGER trg_xeng_round_gate_assert_update_open
    AFTER UPDATE ON game.xeng_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xeng_assert_written_while_round_open();

CREATE TRIGGER trg_xeng_round_player_assert_insert_open
    AFTER INSERT ON game.xeng_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xeng_assert_written_while_round_open();

-- A gate total only grows. BEFORE and without effect of its own (CLAUDE.md section 3.3).
CREATE FUNCTION game.xeng_round_gate_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.round_id, NEW.gate) IS DISTINCT FROM (OLD.round_id, OLD.gate) OR NEW.stake <= OLD.stake THEN
        RAISE EXCEPTION 'a xeng gate total only grows (round %, gate %: % to %)', OLD.round_id, OLD.gate, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xeng_round_gate_assert_update
    BEFORE UPDATE ON game.xeng_round_gate
    FOR EACH ROW EXECUTE FUNCTION game.xeng_round_gate_assert_update();

-- Every updated position: its key never changes; while it has no result its stake only grows, and only while its round is open;
-- the result is written once, with the stake as it was, and only once the round is settled - the settlement moves the round
-- first, then writes what it paid. BEFORE and without effect of its own (CLAUDE.md section 3.3): it reads the round and compares.
CREATE FUNCTION game.xeng_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a xeng position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the xeng position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.xeng_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the xeng position of player % in round % only grows, while its round is open (status %, stake % to %)',
                        OLD.player_id, OLD.round_id, round_status, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a xeng position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xeng_round_player_assert_update
    BEFORE UPDATE ON game.xeng_round_player
    FOR EACH ROW EXECUTE FUNCTION game.xeng_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chinh cau): one pending order per game, laid by the next close (docs/THIET-KE-XENG.md 4.11): a score, a
-- stop's picture, LUCKY's pictures - what is left out is drawn fairly (Games.Xeng.ResultOrder). As game.roulette_result_override.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.xeng_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- The Tai/Xiu score, 1..13; NULL draws it.
    score            smallint,
    -- The stop's picture (Games.Xeng.SymbolKind 1..19); NULL draws the ring.
    stop_symbol      smallint,
    -- With the stop on LUCKY (19) only: 2 or 3 pictures it picks, in order; none draws them.
    lucky_symbols    smallint[]  NOT NULL DEFAULT '{}',
    -- 1 pending (waits for the next close) - 2 applied - 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_xro_score CHECK (score BETWEEN 1 AND 13),
    CONSTRAINT ck_xro_stop CHECK (stop_symbol BETWEEN 1 AND 19),
    CONSTRAINT ck_xro_something CHECK (score IS NOT NULL OR stop_symbol IS NOT NULL),
    -- Games.Xeng.ResultOrder's rules, all of them: an order the close could not lay never gets in. A NULL makes a comparison
    -- unknown, which a CHECK lets through - a NULL element of the array, a NULL stop with picks - so each is refused by name.
    CONSTRAINT ck_xro_lucky CHECK (
        cardinality(lucky_symbols) = 0
        OR (stop_symbol IS NOT DISTINCT FROM 19 AND cardinality(lucky_symbols) IN (2, 3) AND array_ndims(lucky_symbols) = 1
            AND array_lower(lucky_symbols, 1) = 1 AND array_position(lucky_symbols, NULL) IS NULL
            AND 1 <= ALL (lucky_symbols) AND 17 >= ALL (lucky_symbols)
            AND lucky_symbols[1] <> lucky_symbols[2]
            AND (cardinality(lucky_symbols) = 2 OR (lucky_symbols[3] <> lucky_symbols[1] AND lucky_symbols[3] <> lucky_symbols[2])))),
    CONSTRAINT ck_xro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_xro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_xro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_xeng_result_override_pending ON game.xeng_result_override (game_id) WHERE status = 1;
CREATE INDEX ix_xeng_result_override_game ON game.xeng_result_override (game_id, status);

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a Xeng round's escrow, owned by its game.xeng_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.XengRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (65, 'xeng_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 404 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (404);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (404, false, now(), 'migration V250', 'Xeng Tai Xiu is brought in closed: it opens with game-switch 404 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.xeng_round, game.xeng_round_player, game.xeng_round_gate, game.xeng_bet TO platform_app;

-- A round is inserted open, with what it is played under; only a transition moves it, and only the close writes its result.
GRANT INSERT (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at) ON game.xeng_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, score, cells, steered, settles_at, ends_at) ON game.xeng_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.xeng_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.xeng_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.xeng_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.xeng_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, command_id, gate, amount) ON game.xeng_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied.
GRANT SELECT ON game.xeng_result_override TO backoffice_app;
GRANT INSERT (game_id, score, stop_symbol, lucky_symbols, created_by, note) ON game.xeng_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.xeng_result_override TO backoffice_app;
GRANT SELECT ON game.xeng_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.xeng_result_override TO platform_app;
