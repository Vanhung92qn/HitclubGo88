-- Roulette (the game family; first version "3D", gid 427): its rounds, bets, cancels, per-gate totals and per-player results,
-- the admin's pending results, the escrow kind of its rounds, its lease row and its switch - inserted CLOSED
-- (docs/THIET-KE-ROULETTE.md section 4.3, owner approved 2026-11-01).
--
-- A house game: every bet stands alone against the house (house_capital), no balancing, no rake. Business decisions - which
-- numbers a gate wins on, what it pays, which bets are taken, what a cancel gives back - live in C# (Games.Roulette,
-- Platform.Infrastructure.Games.Roulette). This file declares what must hold whatever the code does:
--   * a round has no result while it takes bets; the close writes it, once: drawn then, or laid by the admin's levers, the
--     client having no MD5 to keep it to; it never changes after (CHECK, assert-only trigger)
--   * the number, minimum and schedule up to the settlement never change; ends_at changes only in the close, the round's
--     last phase lasting longer when the Wealth God shows; a round moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game          (partial unique index, UNIQUE)
--   * bets, cancels, gate totals and positions are written only while their round is open; a player's result is written
--     once, only when the round is settled                                                                    (triggers)
--   * a bet names one of the client's 157 gates once per request, for a whole number of the smallest chip (1,000, also what
--     the wire divides by); a request (round, player, idx) is the key a resent request meets                   (UNIQUE)
--   * a cancel takes back EVERYTHING the player has in the round, in one go: a bet row is marked by it once and never
--     unmarked, a position's stake goes to 0 and its cancelled grows by exactly what it held             (assert-only triggers)
-- Its own tables and escrow kind, as Sicbo's, Bau Cua's, Xoc Dia's, Rong Ho's and Baccarat's: the reconciliations match escrow
-- accounts with their own round ids. Money never moves here: bets, cancels, settlement and voids are ledger transactions that
-- write these rows in the same database transaction (PostgresLedger.PostWithinLockedAsync).

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.roulette_round (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (427 for 3D): the family's rounds of every version, told apart by it.
    game_id      smallint    NOT NULL,
    -- The game number players see ("#" + gn).
    gn           bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, result drawn) - 3 settled - 5 frozen to void - 4 voided.
    status       smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens.
    min_stake    bigint      NOT NULL,
    -- The schedule (Games.Roulette.RoundTimes): phase 0, betting, the lock, settlement and phase 4, the end.
    opens_at     timestamptz NOT NULL,
    betting_at   timestamptz NOT NULL,
    closes_at    timestamptz NOT NULL,
    settles_at   timestamptz NOT NULL,
    ends_at      timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at    timestamptz,
    settled_at   timestamptz,
    voided_at    timestamptz,
    -- Where the ball lands, 0..36: written by the close, on the wire only with phase 4.
    result       smallint,
    -- The close took the result from one of the admin's levers rather than from a spin (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    steered      boolean     NOT NULL DEFAULT false,
    -- The numbers the Wealth God scattered gold on in the round (the client's nw): written by the close, on the wire only with phase 4.
    lucky_numbers smallint[] NOT NULL DEFAULT '{}',
    CONSTRAINT uq_roulette_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_roulette_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_roulette_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_roulette_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_roulette_round_schedule CHECK (
        opens_at < betting_at AND betting_at < closes_at AND closes_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_roulette_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_roulette_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_roulette_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- A closed or settled round has its number; an open or refunded one never had one.
    CONSTRAINT ck_roulette_round_result CHECK ((result IS NOT NULL) = (status IN (2, 3)) AND (result IS NULL OR result BETWEEN 0 AND 36)),
    CONSTRAINT ck_roulette_round_steered CHECK (NOT steered OR status IN (2, 3))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_roulette_round_live ON game.roulette_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions; the number, minimum and schedule up to the settlement never change;
-- the result and the steered mark are written by the close alone, ends_at changes there alone. Assert-only: it decides
-- nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.roulette_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'roulette round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.settles_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.settles_at) THEN
        RAISE EXCEPTION 'roulette round % keeps the number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.result, NEW.steered, NEW.ends_at, NEW.lucky_numbers) IS DISTINCT FROM (OLD.result, OLD.steered, OLD.ends_at, OLD.lucky_numbers)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'roulette round % keeps its result and its end once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'roulette round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_roulette_round_assert_transition
    BEFORE UPDATE ON game.roulette_round
    FOR EACH ROW EXECUTE FUNCTION game.roulette_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions, gate totals, cancels and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked and not taken back, what they took back by cancelling, and -
-- written once, by the settlement - what the round gave back (a player left with no stake has no result). What the player
-- ever paid into the round is stake + cancelled: report.round_positions counts it so (V191), and so does the reconciler.
CREATE TABLE game.roulette_round_player (
    round_id      bigint      NOT NULL REFERENCES game.roulette_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    cancelled     bigint      NOT NULL DEFAULT 0,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_roulette_round_player_stake CHECK (stake BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_roulette_round_player_cancelled CHECK (cancelled BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_roulette_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_roulette_round_player_player ON game.roulette_round_player (player_id, round_id DESC);

-- Each gate's money in a round, kept by the bet batches and the cancels: the table totals the client is told (tbd). A gate a
-- cancel emptied keeps its row at 0: the client must be told it is 0 (BetWriter3959.ts:234-247 only touches the gates it reads).
CREATE TABLE game.roulette_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.roulette_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    -- The client's 157 gates (GameDefine3959.ts:65-1045): 38, 101 and 114 do not exist.
    CONSTRAINT ck_roulette_round_gate_gate CHECK (gate BETWEEN 1 AND 160 AND gate NOT IN (38, 101, 114)),
    CONSTRAINT ck_roulette_round_gate_stake CHECK (stake BETWEEN 0 AND 9007199254740991)
);

-- One row per cancel: the client's cancel-bet, which takes back all the player has in the round
-- (GameState3959.ts:193-232). What the cancel gave back and the bets it marked are the same money.
CREATE TABLE game.roulette_cancel (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a cancel whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that asked (no foreign key: ended logins are deleted by housekeeping).
    login_id      bigint      NOT NULL,
    -- The client's command: a copy of it (its resend keeps the command id, HOP-DONG-SICBO section 4) is answered, not done again.
    command_id    text        NOT NULL,
    amount        bigint      NOT NULL,
    cancelled_at  timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_roulette_cancel_request UNIQUE (request_id),
    CONSTRAINT uq_roulette_cancel_command UNIQUE (round_id, player_id, command_id),
    CONSTRAINT fk_roulette_cancel_position FOREIGN KEY (round_id, player_id) REFERENCES game.roulette_round_player (round_id, player_id),
    CONSTRAINT ck_roulette_cancel_command CHECK (char_length(command_id) BETWEEN 1 AND 128),
    CONSTRAINT ck_roulette_cancel_amount CHECK (amount BETWEEN 1000 AND 9007199254740991 AND amount % 1000 = 0)
);

CREATE INDEX ix_roulette_cancel_round ON game.roulette_cancel (round_id, id);

-- One row per gate of a request. (round, player, idx) is the request the client numbered: resent, it finds its rows.
CREATE TABLE game.roulette_bet (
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
    -- What this request took on this gate - never its total: a whole number of the smallest chip, as the wire writes it
    -- (Games.Roulette.RoundRules.StakeUnit).
    amount        bigint      NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    -- The cancel that took it back; NULL for a live bet, the only kind a settlement pays.
    cancelled_by  bigint      REFERENCES game.roulette_cancel (id),
    CONSTRAINT uq_roulette_bet_request_gate UNIQUE (round_id, player_id, idx, gate),
    CONSTRAINT uq_roulette_bet_id_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_roulette_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.roulette_round_player (round_id, player_id),
    CONSTRAINT ck_roulette_bet_idx CHECK (idx >= 0),
    CONSTRAINT ck_roulette_bet_gate CHECK (gate BETWEEN 1 AND 160 AND gate NOT IN (38, 101, 114)),
    CONSTRAINT ck_roulette_bet_amount CHECK (amount BETWEEN 1000 AND 9007199254740991 AND amount % 1000 = 0)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_roulette_bet_round ON game.roulette_bet (round_id, id);

-- Every statement that inserts bets, cancels, gate totals or positions, or changes a gate total or marks a bet: all their
-- rounds are open. The round is read FOR SHARE - the lock a bet batch and a cancel take on it - so a statement that slips in
-- beside a close waits for it, and is then refused (as V009 does for Tai Xiu).
CREATE FUNCTION game.roulette_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.roulette_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'roulette round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_roulette_bet_assert_insert_open
    AFTER INSERT ON game.roulette_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.roulette_assert_written_while_round_open();

CREATE TRIGGER trg_roulette_bet_assert_update_open
    AFTER UPDATE ON game.roulette_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.roulette_assert_written_while_round_open();

CREATE TRIGGER trg_roulette_cancel_assert_insert_open
    AFTER INSERT ON game.roulette_cancel
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.roulette_assert_written_while_round_open();

CREATE TRIGGER trg_roulette_round_gate_assert_insert_open
    AFTER INSERT ON game.roulette_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.roulette_assert_written_while_round_open();

CREATE TRIGGER trg_roulette_round_gate_assert_update_open
    AFTER UPDATE ON game.roulette_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.roulette_assert_written_while_round_open();

CREATE TRIGGER trg_roulette_round_player_assert_insert_open
    AFTER INSERT ON game.roulette_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.roulette_assert_written_while_round_open();

-- A bet changes in one way: a cancel marks it, once. BEFORE and without effect of its own (CLAUDE.md section 3.3).
CREATE FUNCTION game.roulette_bet_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.cancelled_by IS NOT NULL OR NEW.cancelled_by IS NULL
       OR (NEW.id, NEW.request_id, NEW.round_id, NEW.player_id, NEW.login_id, NEW.idx, NEW.gate, NEW.amount, NEW.placed_at)
          IS DISTINCT FROM
          (OLD.id, OLD.request_id, OLD.round_id, OLD.player_id, OLD.login_id, OLD.idx, OLD.gate, OLD.amount, OLD.placed_at) THEN
        RAISE EXCEPTION 'a roulette bet changes only by being cancelled, once (bet %)', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_roulette_bet_assert_update
    BEFORE UPDATE ON game.roulette_bet
    FOR EACH ROW EXECUTE FUNCTION game.roulette_bet_assert_update();

-- Every updated position: its key never changes; while it has no result its stake moves only while its round is open, and in
-- one of two ways - a bet batch adds to it, or a cancel takes ALL of it into cancelled; the result is written once, with the
-- stake as it was, and only once the round is settled - the settlement moves the round first, then writes what it paid. BEFORE
-- and without effect of its own (CLAUDE.md section 3.3): it reads the round and compares the rows.
CREATE FUNCTION game.roulette_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a roulette position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the roulette position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.roulette_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND round_status <> 1 THEN
        RAISE EXCEPTION 'roulette round % is no longer open (status %): its positions take no stake', NEW.round_id, round_status
            USING ERRCODE = 'GAM03';
    END IF;

    IF NEW.returned IS NULL
       AND NOT (NEW.stake > OLD.stake AND NEW.cancelled = OLD.cancelled)
       AND NOT (OLD.stake > 0 AND NEW.stake = 0 AND NEW.cancelled = OLD.cancelled + OLD.stake) THEN
        RAISE EXCEPTION 'the roulette position of player % in round % grows, or is cancelled whole (stake % to %, cancelled % to %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, OLD.cancelled, NEW.cancelled
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake OR NEW.cancelled <> OLD.cancelled) THEN
        RAISE EXCEPTION 'the result of a roulette position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_roulette_round_player_assert_update
    BEFORE UPDATE ON game.roulette_round_player
    FOR EACH ROW EXECUTE FUNCTION game.roulette_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chinh cau): one pending number per game, laid by the next close (docs/THIET-KE-ROULETTE.md 4.13).
-- As game.baccarat_result_override (V150).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.roulette_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- Where the ball lands, 0..36.
    number           smallint    NOT NULL,
    -- 1 pending (waits for the next close) - 2 applied - 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_rlro_number CHECK (number BETWEEN 0 AND 36),
    CONSTRAINT ck_rlro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_rlro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_rlro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_roulette_result_override_pending ON game.roulette_result_override (game_id) WHERE status = 1;
CREATE INDEX ix_roulette_result_override_game ON game.roulette_result_override (game_id, status);

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a Roulette round's escrow, owned by its game.roulette_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.RouletteRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (60, 'roulette_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 427 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (427);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (427, false, now(), 'migration V190', 'Roulette 3D is brought in closed: it opens with game-switch 427 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.roulette_round, game.roulette_round_player, game.roulette_round_gate, game.roulette_bet, game.roulette_cancel TO platform_app;

-- A round is inserted open, with what it is played under; only a transition moves it, and only the close writes its result.
GRANT INSERT (game_id, gn, min_stake, opens_at, betting_at, closes_at, settles_at, ends_at) ON game.roulette_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, result, steered, ends_at, lucky_numbers) ON game.roulette_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.roulette_round_player TO platform_app;
GRANT UPDATE (stake, cancelled, returned) ON game.roulette_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.roulette_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.roulette_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, idx, gate, amount) ON game.roulette_bet TO platform_app;
GRANT UPDATE (cancelled_by) ON game.roulette_bet TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, command_id, amount) ON game.roulette_cancel TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied.
GRANT SELECT ON game.roulette_result_override TO backoffice_app;
GRANT INSERT (game_id, number, created_by, note) ON game.roulette_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.roulette_result_override TO backoffice_app;
GRANT SELECT ON game.roulette_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.roulette_result_override TO platform_app;
