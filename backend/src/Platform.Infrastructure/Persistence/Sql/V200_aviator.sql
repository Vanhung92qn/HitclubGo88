-- Aviator (Sun Phung, the crash game, gid 506): its rounds and bets, the escrow kind of its rounds, its lease row and its
-- switch - inserted CLOSED (docs/THIET-KE-AVIATOR.md section 5, owner approved 2026-11-01).
--
-- A house game: the multiplier climbs until the bird dies at the crash point; a player has two panels (eid 1, 2), one bet each
-- a round, cashed out by hand or automatically at a rate. Business decisions - the curve, the odds, what a stake returns - live
-- in C# (Games.Aviator, Platform.Infrastructure.Games.Aviator). This file declares what must hold whatever the code does:
--   * a round moves only 1 open -> 2 closed -> 3 settled, or 1 or 2 -> 5 frozen -> 4 voided; closed is the take-off until
--     flying_at is set, in flight after; the crash is written once, with flying_at, and never changes (assert-only trigger)
--   * crash_at = flying_at + crash_ms, written by one statement on the database's clock                           (CHECK)
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game         (partial unique index, UNIQUE)
--   * a bet is inserted only while its round is open; one a panel a round; the stake and the panel never change  (trigger, UNIQUE)
--   * a bet moves only 1 open -> 2 cashed out, 3 lost, 4 refunded; a hand cash-out only before the crash; what it returns is
--     floor(stake x rate / 100), never above the crash point                                           (trigger, CHECK)
-- Money never moves here: bets, cash-outs, the crash and voids are ledger transactions that write these rows in the same
-- database transaction (PostgresLedger.PostWithinLockedAsync). Reference kind 18, escrow kind 61 (the lane's numbers).

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.aviator_round (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (506).
    game_id           smallint    NOT NULL,
    -- The game number players see ("#" + gn; sid on the wire).
    gn                bigint      NOT NULL,
    -- 1 open - 2 closed (taking off, in flight once flying_at is set) - 3 settled - 5 frozen to void - 4 voided.
    status            smallint    NOT NULL DEFAULT 1,
    -- The schedule, from the open (Games.Aviator.RoundSchedule): betting's close and the take-off's end are fixed; ends_at
    -- is the latest the round can end (a full flight), what the game probe waits for.
    opens_at          timestamptz NOT NULL,
    closes_at         timestamptz NOT NULL,
    flies_at          timestamptz NOT NULL,
    ends_at           timestamptz NOT NULL,
    -- The two last parts of a round, counted from its settlement: to frame 907, then to the next round.
    crash_to_end_ms   integer     NOT NULL,
    rest_ms           integer     NOT NULL,
    -- Draws the sky of the flight (Games.Aviator.FlightScript): drawn apart from the crash point, safe to tell.
    script_seed       bigint      NOT NULL,
    closed_at         timestamptz,
    -- The flight: NULL until it starts, all four written by one statement. crash_rate in whole hundredths (1.05 is 105).
    flying_at         timestamptz,
    crash_ms          integer,
    crash_rate        integer,
    crash_at          timestamptz,
    settled_at        timestamptz,
    voided_at         timestamptz,
    CONSTRAINT uq_aviator_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_aviator_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_aviator_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    CONSTRAINT ck_aviator_round_schedule CHECK (opens_at < closes_at AND closes_at < flies_at AND flies_at < ends_at),
    CONSTRAINT ck_aviator_round_parts CHECK (crash_to_end_ms > 0 AND rest_ms > 0),
    CONSTRAINT ck_aviator_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_aviator_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_aviator_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- All of the flight or none of it; none while open; all once settled.
    CONSTRAINT ck_aviator_round_flight CHECK (
        (flying_at IS NULL) = (crash_ms IS NULL) AND (flying_at IS NULL) = (crash_rate IS NULL) AND (flying_at IS NULL) = (crash_at IS NULL)
        AND (status <> 1 OR flying_at IS NULL)
        AND (status <> 3 OR flying_at IS NOT NULL)),
    CONSTRAINT ck_aviator_round_crash CHECK (
        crash_rate BETWEEN 100 AND 10000 AND crash_ms >= 0 AND crash_at = flying_at + crash_ms * interval '1 millisecond'),
    CONSTRAINT ck_aviator_round_settled_after_crash CHECK (settled_at IS NULL OR settled_at >= crash_at)
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_aviator_round_live ON game.aviator_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is a transition, or the start of its flight; the number, schedule and seed never change; the crash
-- is written once. Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.aviator_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    takes_flight boolean := OLD.status = 2 AND NEW.status = 2 AND OLD.flying_at IS NULL AND NEW.flying_at IS NOT NULL;
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status IN (3, 5))
         OR (OLD.status = 5 AND NEW.status = 4)
         OR takes_flight) THEN
        RAISE EXCEPTION 'aviator round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.opens_at, NEW.closes_at, NEW.flies_at, NEW.ends_at, NEW.crash_to_end_ms, NEW.rest_ms, NEW.script_seed)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.opens_at, OLD.closes_at, OLD.flies_at, OLD.ends_at, OLD.crash_to_end_ms, OLD.rest_ms, OLD.script_seed) THEN
        RAISE EXCEPTION 'aviator round % keeps the number, schedule and seed it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NOT takes_flight
       AND (NEW.flying_at, NEW.crash_ms, NEW.crash_rate, NEW.crash_at) IS DISTINCT FROM (OLD.flying_at, OLD.crash_ms, OLD.crash_rate, OLD.crash_at) THEN
        RAISE EXCEPTION 'aviator round % keeps its crash once it flies', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'aviator round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_aviator_round_assert_transition
    BEFORE UPDATE ON game.aviator_round
    FOR EACH ROW EXECUTE FUNCTION game.aviator_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Bets
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.aviator_bet (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    round_id     bigint      NOT NULL REFERENCES game.aviator_round (id),
    player_id    bigint      NOT NULL REFERENCES identity.player (id),
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id     bigint      NOT NULL,
    -- The client's panel (AviatorGamePlayBetDefault.ts _betId).
    eid          smallint    NOT NULL,
    stake        bigint      NOT NULL,
    -- The rate of the automatic cash-out, in whole hundredths: NULL for none.
    auto_rate    integer,
    -- 1 open - 2 cashed out - 3 lost - 4 refunded.
    status       smallint    NOT NULL DEFAULT 1,
    cash_rate    integer,
    won          bigint,
    -- Cashed out by the server at auto_rate, not by a hand.
    auto         boolean     NOT NULL DEFAULT false,
    cashed_at    timestamptz,
    placed_at    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_aviator_bet_panel UNIQUE (round_id, player_id, eid),
    CONSTRAINT ck_aviator_bet_panel CHECK (eid IN (1, 2)),
    CONSTRAINT ck_aviator_bet_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_aviator_bet_auto_rate CHECK (auto_rate BETWEEN 101 AND 9999),
    CONSTRAINT ck_aviator_bet_status CHECK (status IN (1, 2, 3, 4)),
    -- A cash-out has its rate, its money and its time, and nothing else has them.
    CONSTRAINT ck_aviator_bet_cashed CHECK (
        (status = 2) = (cash_rate IS NOT NULL) AND (status = 2) = (won IS NOT NULL) AND (status = 2) = (cashed_at IS NOT NULL)
        AND (status = 2 OR NOT auto)),
    -- Whole coins, rounded down, in numeric so that no overflow can hide it.
    CONSTRAINT ck_aviator_bet_won CHECK (cash_rate BETWEEN 100 AND 10000 AND won = floor(stake::numeric * cash_rate / 100)),
    CONSTRAINT ck_aviator_bet_won_on_the_wire CHECK (won <= 9007199254740991)
);

-- A round's bets in placement order: the settlement, the narrator.
CREATE INDEX ix_aviator_bet_round ON game.aviator_bet (round_id, id);

-- A player's history (1954), newest first.
CREATE INDEX ix_aviator_bet_player ON game.aviator_bet (player_id, id DESC);

-- Every statement that inserts bets: all their rounds are open. The round is read FOR SHARE - the lock a bet takes on it - so
-- a statement that slips in beside a close waits for it, and is then refused (as V100 for Rong Ho).
CREATE FUNCTION game.aviator_assert_bet_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.aviator_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'aviator round % is no longer open (status %): it takes no bet', seen.id, seen.status
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_aviator_bet_assert_insert_open
    AFTER INSERT ON game.aviator_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.aviator_assert_bet_while_round_open();

-- Every updated bet: its key and stake never change; it leaves open once, for what its round's state allows. 🔴 A hand cash-out
-- only before the crash, whatever the code decided: the last word on "not after it crashed". BEFORE and without effect of its
-- own (CLAUDE.md section 3.3): it reads the round and compares the rows.
CREATE FUNCTION game.aviator_bet_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round game.aviator_round;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.login_id, NEW.eid, NEW.stake, NEW.placed_at)
       IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.login_id, OLD.eid, OLD.stake, OLD.placed_at) THEN
        RAISE EXCEPTION 'an aviator bet keeps its round, player, login, panel, stake and time'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'aviator bet % has left open already (status %)', OLD.id, OLD.status
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT * INTO STRICT round FROM game.aviator_round AS r WHERE r.id = NEW.round_id;

    IF NEW.status = 1 THEN
        -- Only the automatic rate may change, before the crash, while the round can still reach it.
        IF round.status NOT IN (1, 2) OR (round.crash_at IS NOT NULL AND clock_timestamp() >= round.crash_at) THEN
            RAISE EXCEPTION 'aviator bet %: round % takes no change of its rate any more', OLD.id, round.id
                USING ERRCODE = 'GAM04';
        END IF;
    ELSIF NEW.status = 2 THEN
        IF round.flying_at IS NULL OR round.status NOT IN (2, 3) OR NEW.cash_rate > round.crash_rate THEN
            RAISE EXCEPTION 'aviator bet %: a cash-out at % is not in round %''s flight', OLD.id, NEW.cash_rate, round.id
                USING ERRCODE = 'GAM04';
        END IF;

        IF NEW.auto IS DISTINCT FROM true AND (round.status <> 2 OR NEW.cashed_at >= round.crash_at OR NEW.cash_rate >= round.crash_rate) THEN
            RAISE EXCEPTION 'aviator bet %: round % has crashed, no hand cashes out', OLD.id, round.id
                USING ERRCODE = 'GAM05';
        END IF;

        IF NEW.auto_rate IS DISTINCT FROM OLD.auto_rate THEN
            RAISE EXCEPTION 'aviator bet %: a cash-out keeps the automatic rate the bet had', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;

        IF NEW.auto AND NEW.auto_rate IS DISTINCT FROM NEW.cash_rate THEN
            RAISE EXCEPTION 'aviator bet %: an automatic cash-out pays its own rate', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;
    ELSIF NEW.status = 3 THEN
        IF round.status <> 3 THEN
            RAISE EXCEPTION 'aviator bet %: lost only by the settlement of its round', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;
    ELSIF NEW.status = 4 THEN
        IF round.status <> 4 THEN
            RAISE EXCEPTION 'aviator bet %: refunded only by the void of its round', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_aviator_bet_assert_update
    BEFORE UPDATE ON game.aviator_bet
    FOR EACH ROW EXECUTE FUNCTION game.aviator_bet_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The ledger: an Aviator round's escrow, owned by its game.aviator_round id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.AviatorRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (61, 'aviator_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 506 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (506);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (506, false, now(), 'migration V200', 'Aviator is brought in closed: it opens with game-switch 506 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.aviator_round, game.aviator_bet TO platform_app;

GRANT INSERT (game_id, gn, opens_at, closes_at, flies_at, ends_at, crash_to_end_ms, rest_ms, script_seed) ON game.aviator_round TO platform_app;
GRANT UPDATE (status, closed_at, flying_at, crash_ms, crash_rate, crash_at, settled_at, voided_at) ON game.aviator_round TO platform_app;

GRANT INSERT (round_id, player_id, login_id, eid, stake, auto_rate) ON game.aviator_bet TO platform_app;
GRANT UPDATE (auto_rate, status, cash_rate, won, auto, cashed_at) ON game.aviator_bet TO platform_app;
