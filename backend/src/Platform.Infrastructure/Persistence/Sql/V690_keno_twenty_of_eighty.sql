-- Keno 2415, version TwentyOfEighty of the Keno family: the gen-B clients' Keno (Go88, Hitclub: gid 129873, lobby tile vgkn_1003;
-- docs/cong/go88/HOP-DONG-KENO.md), twenty balls drawn from eighty, nineteen gates on the total and on how many balls are of 1..40, no
-- tickets. The canonical id the lead registered (docs/cong/README.md §5: 2000 + 415). Step K2 of the lane's plan (the lead, 2026-12-16):
-- the version stands ALONE — its own tables, escrow kind (76) and reference kind (38, LedgerReferenceKind.KenoTwentyOfEightyRound); it
-- reads and writes nothing of Keno 415's (game.keno_*), which is Sunwin's line (CLAUDE.md §9).
--
-- A house game: every bet stands alone against the house (house_capital), no balancing, no rake. Business decisions - which gates twenty
-- balls win, what a gate pays, which bets are taken - live in C# (Games.Keno.TwentyOfEighty, Platform.Infrastructure.Games.Keno.TwentyOfEighty).
-- This file declares what must hold whatever the code does:
--   * a round has no balls while it takes bets; the close writes them, once: drawn then, or laid by the admin's levers, the client having
--     no MD5 to keep them to; they never change after; they reach the wire only once the round is settled (the code's rule, §3.4 of the
--     contract)                                                                                             (CHECK, assert-only trigger)
--   * a round's table, number and schedule never change; it moves only 1 -> 2 -> 3 or 1 -> 5 -> 4
--   * at most one live round (1, 2 or 5) per table of a game; a table numbers its rounds once each           (partial unique index, UNIQUE)
--   * bets and positions are written only while their round is open; a player's result is written once, only when the round is settled; a
--     position only grows until then (no cancel)                                                                                (triggers)
--   * a bet is one of the nineteen gates, a whole number of K (1,000 coins) from 1 to 50,000 K, at a rate above 1, taken once under the
--     request it came with: the request id is the ledger key's, what a bet whose outcome was unknown is sent again under (UNIQUE)
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync).
--
-- On EVERY database (the migrations are one for all portals): while the game is closed nothing writes a row of it.
--
-- Live-safe: new functions, tables, a kind, a lease and a switch row, grants. One foreign key into a table that already exists - the
-- positions' into identity.player - takes its SHARE ROW EXCLUSIVE lock and holds it until this migration commits: a sign-up or a player's update waits for the rest of this migration, which is short (every table is new and empty, nothing is
-- scanned). The lock is asked under the migrator's lock timeout (LiveMigration): held by another, the migration gives way (55P03) and is
-- tried again whole; it never queues the portal's writes behind a wait of its own.

-- ---------------------------------------------------------------------------------------------------------------------
-- What twenty balls are (Games.Keno.TwentyOfEighty.TwentyOfEightyDraw)
-- ---------------------------------------------------------------------------------------------------------------------

-- Twenty different balls of 1..80, in the order they fell.
CREATE FUNCTION game.keno_twenty_of_eighty_balls_are_a_draw(balls smallint[]) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(balls) = 1 AND cardinality(balls) = 20
           AND (SELECT count(DISTINCT b.ball) = 20 AND bool_and(b.ball BETWEEN 1 AND 80) FROM unnest(balls) AS b(ball))
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.keno_twenty_of_eighty_round (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The canonical id (2415): the lease, the switch and the levers are the game's.
    game_id      smallint    NOT NULL,
    -- The client's table id (T126/PopupKetQuaKeno.ts:123-151): 1 Quick Keno 1, 2 Quick Keno 2, 20 and 21 Max Keno 1 and 2, 22..25 the
    -- four seasons. One table plays so far (A22: Quick Keno 1).
    table_id     smallint    NOT NULL,
    -- The table's number of the round, from 1: round.counter and round.name on the wire, "ID: <counter>" in the client.
    counter      bigint      NOT NULL,
    -- 1 open - 2 closed (bets frozen, balls drawn) - 3 settled (balls published) - 5 frozen to void - 4 voided.
    status       smallint    NOT NULL DEFAULT 1,
    -- The schedule (docs/cong/go88/HOP-DONG-KENO.md §3.3): bets from opens_at (round.startat) until closes_at, when the balls are drawn;
    -- the settlement - and the balls on the wire - at settles_at (round.endat, table.next_time); the table's next round at ends_at.
    opens_at     timestamptz NOT NULL,
    closes_at    timestamptz NOT NULL,
    settles_at   timestamptz NOT NULL,
    ends_at      timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at    timestamptz,
    settled_at   timestamptz,
    voided_at    timestamptz,
    -- The twenty balls in the order they fall: written by the close.
    balls        smallint[],
    -- The close took the balls from one of the admin's levers rather than from a fair draw (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    steered      boolean     NOT NULL DEFAULT false,
    CONSTRAINT uq_keno_twenty_of_eighty_round_counter UNIQUE (game_id, table_id, counter),
    CONSTRAINT ck_keno_twenty_of_eighty_round_table CHECK (table_id IN (1, 2, 20, 21, 22, 23, 24, 25)),
    CONSTRAINT ck_keno_twenty_of_eighty_round_counter CHECK (counter >= 1),
    CONSTRAINT ck_keno_twenty_of_eighty_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_keno_twenty_of_eighty_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at AND settles_at <= ends_at),
    CONSTRAINT ck_keno_twenty_of_eighty_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_keno_twenty_of_eighty_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_keno_twenty_of_eighty_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- A closed or settled round has its balls; an open or refunded one never had them.
    CONSTRAINT ck_keno_twenty_of_eighty_round_balls CHECK (
        (balls IS NOT NULL) = (status IN (2, 3)) AND (balls IS NULL OR game.keno_twenty_of_eighty_balls_are_a_draw(balls))),
    CONSTRAINT ck_keno_twenty_of_eighty_round_steered CHECK (NOT steered OR status IN (2, 3))
);

-- One live round per table: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_keno_twenty_of_eighty_round_live ON game.keno_twenty_of_eighty_round (game_id, table_id) WHERE status IN (1, 2, 5);

-- A table's published rounds by when they were settled: result?date= (the day's page and count).
CREATE INDEX ix_keno_twenty_of_eighty_round_settled ON game.keno_twenty_of_eighty_round (game_id, table_id, settled_at DESC) WHERE status = 3;

-- Every UPDATE of a round is one of the four transitions; its table, number and schedule never change; the balls and the steered mark are
-- written by the close alone. Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.keno_twenty_of_eighty_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'keno 2415 round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.table_id, NEW.counter, NEW.opens_at, NEW.closes_at, NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.table_id, OLD.counter, OLD.opens_at, OLD.closes_at, OLD.settles_at, OLD.ends_at) THEN
        RAISE EXCEPTION 'keno 2415 round % keeps the table, number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.balls, NEW.steered) IS DISTINCT FROM (OLD.balls, OLD.steered) AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'keno 2415 round % keeps its balls once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'keno 2415 round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_keno_twenty_of_eighty_round_assert_transition
    BEFORE UPDATE ON game.keno_twenty_of_eighty_round
    FOR EACH ROW EXECUTE FUNCTION game.keno_twenty_of_eighty_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and round: what the player has staked and, written once by the settlement, what the round gave back.
CREATE TABLE game.keno_twenty_of_eighty_round_player (
    round_id      bigint      NOT NULL REFERENCES game.keno_twenty_of_eighty_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_keno_twenty_of_eighty_round_player_stake CHECK (stake BETWEEN 1000 AND 9007199254740991),
    CONSTRAINT ck_keno_twenty_of_eighty_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_keno_twenty_of_eighty_round_player_player ON game.keno_twenty_of_eighty_round_player (player_id, round_id DESC);

-- One row per bet: the client sends one gate and one amount a request (T126/KenoController.ts:435-473) and names no request of its own,
-- so the host gives each request its id as it arrives.
CREATE TABLE game.keno_twenty_of_eighty_bet (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a bet whose outcome was unknown is sent again under.
    request_id    uuid        NOT NULL,
    round_id      bigint      NOT NULL,
    player_id     bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id      bigint      NOT NULL,
    -- Games.Keno.TwentyOfEighty.TwentyOfEightyBetType: 1 big ... 19 earth.
    bet_type      smallint    NOT NULL,
    -- Coins: a whole number of K (1,000 coins), 1 to 50,000 K (T126/PopupDanhKeno.ts:41-43).
    amount        bigint      NOT NULL,
    -- What a win returns, the stake included, in hundredths of the stake: the rate the bet was taken at, the one it is settled at.
    rate          smallint    NOT NULL,
    placed_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_keno_twenty_of_eighty_bet_request UNIQUE (request_id),
    CONSTRAINT fk_keno_twenty_of_eighty_bet_position FOREIGN KEY (round_id, player_id)
        REFERENCES game.keno_twenty_of_eighty_round_player (round_id, player_id),
    CONSTRAINT ck_keno_twenty_of_eighty_bet_type CHECK (bet_type BETWEEN 1 AND 19),
    CONSTRAINT ck_keno_twenty_of_eighty_bet_amount CHECK (amount BETWEEN 1000 AND 50000000 AND amount % 1000 = 0),
    CONSTRAINT ck_keno_twenty_of_eighty_bet_rate CHECK (rate BETWEEN 101 AND 10000)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_keno_twenty_of_eighty_bet_round ON game.keno_twenty_of_eighty_bet (round_id, id);

-- A player's bets by day: bet/ofday and bet/detail.
CREATE INDEX ix_keno_twenty_of_eighty_bet_player ON game.keno_twenty_of_eighty_bet (player_id, placed_at DESC);

-- Every statement that inserts bets or positions: all their rounds are open. The round is read FOR SHARE - the lock a bet takes on it - so
-- a statement that slips in beside a close waits for it, and is then refused (as V240 for Keno 415, V190 for Roulette).
CREATE FUNCTION game.keno_twenty_of_eighty_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.keno_twenty_of_eighty_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'keno 2415 round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_keno_twenty_of_eighty_bet_assert_insert_open
    AFTER INSERT ON game.keno_twenty_of_eighty_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.keno_twenty_of_eighty_assert_written_while_round_open();

CREATE TRIGGER trg_keno_twenty_of_eighty_round_player_assert_insert_open
    AFTER INSERT ON game.keno_twenty_of_eighty_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.keno_twenty_of_eighty_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result its stake only GROWS, and only while its round is open; the result
-- is written once, with the stake as it was, and only once the round is settled. BEFORE and without effect of its own (CLAUDE.md section
-- 3.3): it reads the round and compares the rows.
CREATE FUNCTION game.keno_twenty_of_eighty_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a keno 2415 position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the keno 2415 position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.keno_twenty_of_eighty_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND (round_status <> 1 OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the keno 2415 position of player % in round % only grows, while its round is open (stake % to %, status %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake, round_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a keno 2415 position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_keno_twenty_of_eighty_round_player_assert_update
    BEFORE UPDATE ON game.keno_twenty_of_eighty_round_player
    FOR EACH ROW EXECUTE FUNCTION game.keno_twenty_of_eighty_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chỉnh cầu): one pending set of twenty balls per table of the game, laid by the table's next close (as Keno 415's
-- game.keno_result_override, V240).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.keno_twenty_of_eighty_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    table_id         smallint    NOT NULL,
    -- The twenty balls; the close draws the order they fall in.
    balls            smallint[]  NOT NULL,
    -- 1 pending (waits for the table's next close) - 2 applied - 3 cancelled (by the admin, or by a close: reason).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint      REFERENCES game.keno_twenty_of_eighty_round (id),
    applied_at       timestamptz,
    -- Why a close cancelled it.
    reason           text,
    CONSTRAINT ck_kteo_table CHECK (table_id IN (1, 2, 20, 21, 22, 23, 24, 25)),
    CONSTRAINT ck_kteo_balls CHECK (game.keno_twenty_of_eighty_balls_are_a_draw(balls)),
    CONSTRAINT ck_kteo_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_kteo_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_kteo_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL)),
    CONSTRAINT ck_kteo_reason CHECK (reason IS NULL OR status = 3)
);

CREATE UNIQUE INDEX uq_keno_twenty_of_eighty_result_override_pending
    ON game.keno_twenty_of_eighty_result_override (game_id, table_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.keno_twenty_of_eighty_round id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.KenoTwentyOfEightyRoundEscrow (LedgerSmokeTests compares the two); 76 the lead's (16/12).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (76, 'keno_twenty_of_eighty_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: the lead opens it after the deploy (game-switch 2415 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (2415);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2415, false, now(), 'migration V690', 'Keno 2415, for the gen-B portals, is brought in closed: it opens with game-switch 2415 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.keno_twenty_of_eighty_round, game.keno_twenty_of_eighty_round_player, game.keno_twenty_of_eighty_bet TO platform_app;

-- A round is inserted open, with its table, number and schedule; only a transition moves it, and only the close writes its balls.
GRANT INSERT (game_id, table_id, counter, opens_at, closes_at, settles_at, ends_at) ON game.keno_twenty_of_eighty_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, balls, steered) ON game.keno_twenty_of_eighty_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.keno_twenty_of_eighty_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.keno_twenty_of_eighty_round_player TO platform_app;

-- A bet is inserted whole and never changed.
GRANT INSERT (request_id, round_id, player_id, login_id, bet_type, amount, rate) ON game.keno_twenty_of_eighty_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host stamps it applied or refused.
GRANT SELECT ON game.keno_twenty_of_eighty_result_override TO backoffice_app;
GRANT INSERT (game_id, table_id, balls, created_by, note) ON game.keno_twenty_of_eighty_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.keno_twenty_of_eighty_result_override TO backoffice_app;
GRANT SELECT ON game.keno_twenty_of_eighty_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at, reason) ON game.keno_twenty_of_eighty_result_override TO platform_app;
