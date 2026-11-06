-- Sun Rong (the wheel of Long Nguyen, gid 501): its rounds, bets, per-colour totals and per-player results, the escrow kind of
-- its rounds, its lease row, its jackpot pool row and its switch - inserted CLOSED (docs/THIET-KE-SUN-RONG.md section 5,
-- owner approved 2026-11-05).
--
-- A house game, Rong Ho's shape (docs/HOP-DONG-SUN-RONG.md): 38 segments in seven gem colours (1 Vang .. 7 Trang); a bet on a
-- colour stands alone against the house (house_capital), no balancing, no rake. Business decisions - what a colour pays,
-- where the wheel stops, the levers - live in C# (Games.SunRong, Platform.Infrastructure.Games.SunRong). This file declares
-- what must hold whatever the code does:
--   * a round is inserted with NO result: the turn (segment, colour, stop style, the slot's three gems, the jackpot) is
--     written once, at the close (status 1 -> 2) - the moment the client is first told it - and never changed; a round
--     voided from betting never has one; the colour is the segment's (the wheel, Games.SunRong.Wheel); three alike gems are
--     a pop, always of the wheel's colour, and a round that does not pop never shows three alike     (CHECK, assert-only trigger)
--   * the number, the stakes and the opening and close never change; the settlement and the end are fixed once, at the close,
--     from the stop style (the client's spin) and the pop                                              (assert-only trigger)
--   * a round moves only 1 -> 2 -> 3 or 1 -> 5 -> 4: a closed round always settles, its result is in the row     (trigger)
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game          (partial unique index, UNIQUE)
--   * bets, colour totals and positions are written only while their round is open; a player's result is written once,
--     only when the round is settled                                                                         (triggers)
--   * a bet names a colour 1..7 once per request; a request is the key a resent request meets                (UNIQUE)
-- Its own tables and escrow kind (63, the lane's number), as Rong Ho's: the reconciliations match escrow accounts with their
-- own round ids. Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same
-- database transaction (PostgresLedger.PostWithinLockedAsync). Reference kind 20 (the lane's number).

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.sunrong_round (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (501).
    game_id           smallint    NOT NULL,
    -- The game number players see ("#" + gn; sessionId on the wire).
    gn                bigint      NOT NULL,
    -- 1 open - 2 closed (the wheel turns) - 3 settled - 5 frozen to void - 4 voided.
    status            smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens: the least stake of a bet, the most one
    -- player may hold on one colour (owner Q3, 2026-11-05).
    min_stake         bigint      NOT NULL,
    max_stake         bigint      NOT NULL,
    -- The schedule (Games.SunRong.RoundSchedule): betting until closes_at; the settlement and the end planned for the slowest
    -- spin at the opening, then fixed once at the close.
    opens_at          timestamptz NOT NULL,
    closes_at         timestamptz NOT NULL,
    settles_at        timestamptz NOT NULL,
    ends_at           timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at         timestamptz,
    settled_at        timestamptz,
    voided_at         timestamptz,
    -- The turn, written at the close: the segment 0..37 (the client's resultIndex), its colour 1..7, the stop style (anim),
    -- the slot's three gems, whether it popped the jackpot, and where it came from: 1 the wheel, 2 the admin's result,
    -- 3 auto-lose, 4 a jackpot pop.
    segment           smallint,
    gem               smallint,
    stop_style        smallint,
    gem1              smallint,
    gem2              smallint,
    gem3              smallint,
    jackpot           boolean     NOT NULL DEFAULT false,
    source            smallint,
    CONSTRAINT uq_sunrong_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_sunrong_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_sunrong_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    -- 36 x max_stake, the most a colour returns, stays JavaScript-safe (2^53 - 1).
    CONSTRAINT ck_sunrong_round_stakes CHECK (min_stake >= 1 AND max_stake >= min_stake AND max_stake <= 250199979298360),
    CONSTRAINT ck_sunrong_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_sunrong_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_sunrong_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_sunrong_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- The turn is whole or absent, and present exactly when the round closed for its result.
    CONSTRAINT ck_sunrong_round_turn_whole CHECK (num_nulls(segment, gem, stop_style, gem1, gem2, gem3, source) IN (0, 7)),
    CONSTRAINT ck_sunrong_round_turned CHECK ((segment IS NOT NULL) = (status IN (2, 3))),
    CONSTRAINT ck_sunrong_round_segment CHECK (segment BETWEEN 0 AND 37),
    -- The colour of each segment, clockwise from the pointer: Games.SunRong.Wheel, measured on the client's wheel.png.
    CONSTRAINT ck_sunrong_round_gem CHECK (
        gem = (ARRAY[1, 7, 6, 4, 7, 5, 7, 6, 7, 3, 7, 6, 7, 5, 7, 4, 7, 6, 7, 2,
                     7, 6, 7, 5, 7, 6, 7, 4, 7, 6, 7, 3, 7, 6, 7, 5, 7, 6]::smallint[])[segment + 1]),
    CONSTRAINT ck_sunrong_round_stop_style CHECK (stop_style BETWEEN 1 AND 13 OR stop_style BETWEEN 16 AND 19),
    CONSTRAINT ck_sunrong_round_gems CHECK (gem1 BETWEEN 1 AND 7 AND gem2 BETWEEN 1 AND 7 AND gem3 BETWEEN 1 AND 7),
    CONSTRAINT ck_sunrong_round_source CHECK (source BETWEEN 1 AND 4),
    -- A pop shows three of the wheel's colour; any other round never three alike; no turn, no pop.
    CONSTRAINT ck_sunrong_round_jackpot CHECK (
        (segment IS NULL AND NOT jackpot)
        OR (segment IS NOT NULL
            AND jackpot = (gem1 = gem AND gem2 = gem AND gem3 = gem)
            AND (jackpot OR NOT (gem1 = gem2 AND gem2 = gem3))
            AND (jackpot = (source = 4))))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_sunrong_round_live ON game.sunrong_round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions; the number, the stakes, the opening and the close never change;
-- the turn, the settlement and the end change only at the close (1 -> 2), the settlement after the close and within a minute
-- of it, the end within a minute of the settlement. Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.sunrong_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'sunrong round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.max_stake, NEW.opens_at, NEW.closes_at)
       IS DISTINCT FROM (OLD.game_id, OLD.gn, OLD.min_stake, OLD.max_stake, OLD.opens_at, OLD.closes_at) THEN
        RAISE EXCEPTION 'sunrong round % keeps the number, the stakes and the close it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The turn, the settlement and the end may change ONLY at the close (1 -> 2): the client is told the segment right after
    -- it, and nothing it was told is ever rewritten.
    IF (NEW.segment, NEW.gem, NEW.stop_style, NEW.gem1, NEW.gem2, NEW.gem3, NEW.jackpot, NEW.source, NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM (OLD.segment, OLD.gem, OLD.stop_style, OLD.gem1, OLD.gem2, OLD.gem3, OLD.jackpot, OLD.source, OLD.settles_at, OLD.ends_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'sunrong round % keeps its turn and its schedule once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status = 1 AND NEW.status = 2
       AND (NEW.settles_at < NEW.closed_at
            OR NEW.settles_at > NEW.closed_at + interval '1 minute'
            OR NEW.ends_at > NEW.settles_at + interval '1 minute') THEN
        RAISE EXCEPTION 'sunrong round % settles after its close and within a minute of it, and ends within a minute of that', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'sunrong round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_sunrong_round_assert_transition
    BEFORE UPDATE ON game.sunrong_round
    FOR EACH ROW EXECUTE FUNCTION game.sunrong_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Positions, colour totals and bets
-- ---------------------------------------------------------------------------------------------------

-- One row per player and round: what the player staked over every colour, and - written once, by the settlement - what the
-- round gave back. The lock list of a settlement or a void, the player's history and the daily ranking read it.
CREATE TABLE game.sunrong_round_player (
    round_id      bigint      NOT NULL REFERENCES game.sunrong_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_sunrong_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_sunrong_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_sunrong_round_player_player ON game.sunrong_round_player (player_id, round_id DESC);

-- Each colour's real money in a round, kept by the bets: the totals the client is told (with the table's guests, never here).
CREATE TABLE game.sunrong_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.sunrong_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_sunrong_round_gate_gate CHECK (gate BETWEEN 1 AND 7),
    CONSTRAINT ck_sunrong_round_gate_stake CHECK (stake BETWEEN 1 AND 9007199254740991)
);

-- One row per colour of a request: a chip (1952) is one, a rebet (1953) up to seven. The request id is chosen by the host
-- when the request arrives and kept while it retries the same request: a resent request finds its rows.
CREATE TABLE game.sunrong_bet (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    request_id  uuid        NOT NULL,
    round_id    bigint      NOT NULL,
    player_id   bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id    bigint      NOT NULL,
    gate        smallint    NOT NULL,
    amount      bigint      NOT NULL,
    -- The database's clock that admitted the bet: the store writes the reading it holds the betting deadline with, in the same
    -- statement (the reconciler holds every bet to the deadline with it).
    placed_at   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_sunrong_bet_request_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_sunrong_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.sunrong_round_player (round_id, player_id),
    CONSTRAINT ck_sunrong_bet_gate CHECK (gate BETWEEN 1 AND 7),
    CONSTRAINT ck_sunrong_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_sunrong_bet_round ON game.sunrong_bet (round_id, id);

-- Every statement that inserts bets, colour totals or positions, or changes a colour total: all their rounds are open. The
-- round is read FOR SHARE - the lock a bet takes on it - so a statement that slips in beside a close waits for it, and is
-- then refused (as V100 does for Rong Ho).
CREATE FUNCTION game.sunrong_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.sunrong_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'sunrong round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_sunrong_bet_assert_insert_open
    AFTER INSERT ON game.sunrong_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sunrong_assert_written_while_round_open();

CREATE TRIGGER trg_sunrong_round_gate_assert_insert_open
    AFTER INSERT ON game.sunrong_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sunrong_assert_written_while_round_open();

CREATE TRIGGER trg_sunrong_round_gate_assert_update_open
    AFTER UPDATE ON game.sunrong_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sunrong_assert_written_while_round_open();

CREATE TRIGGER trg_sunrong_round_player_assert_insert_open
    AFTER INSERT ON game.sunrong_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sunrong_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result only its stake grows, and only while its round is
-- open; the result is written once, with the stake as it was, and only once the round is settled - the settlement moves the
-- round first, then writes what it paid. BEFORE and without effect of its own (CLAUDE.md section 3.3): it reads the round and
-- compares the rows.
CREATE FUNCTION game.sunrong_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a sunrong position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the sunrong position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.sunrong_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND round_status <> 1 THEN
        RAISE EXCEPTION 'sunrong round % is no longer open (status %): its positions take no stake', NEW.round_id, round_status
            USING ERRCODE = 'GAM03';
    END IF;

    -- A bet adds its stakes to a position, never takes any back: what the escrow holds of the player only grows.
    IF NEW.returned IS NULL AND NEW.stake <= OLD.stake THEN
        RAISE EXCEPTION 'the sunrong position of player % in round % only grows while it has no result (% to %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a sunrong position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_sunrong_round_player_assert_update
    BEFORE UPDATE ON game.sunrong_round_player
    FOR EACH ROW EXECUTE FUNCTION game.sunrong_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a Sun Rong round's escrow, owned by its game.sunrong_round id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.SunRongRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (63, 'sun_rong_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row, its jackpot's pool and its switch, CLOSED: an operator opens it (game-switch 501 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (501);

-- The jackpot is a number beside the game, never money (docs/THIET-KE-HU.md, owner Q4): seed 50,000,000, 650 parts in ten
-- thousand of a round's stakes, no cap. Here from the start because the client's result frame always carries the meter
-- (docs/HOP-DONG-SUN-RONG.md section 5.2); it grows and pops only when the jackpot is switched on.
INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (501, 50000000, 50000000, 650, NULL, now());

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (501, false, now(), 'migration V230', 'Sun Rong is brought in closed: it opens with game-switch 501 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.sunrong_round, game.sunrong_round_player, game.sunrong_round_gate, game.sunrong_bet TO platform_app;

-- A round is inserted open, with what it is played under and no result; only a transition moves it - and the close writes
-- the turn and fixes the settlement (the trigger keeps that to 1 -> 2).
GRANT INSERT (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at) ON game.sunrong_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, settles_at, ends_at,
              segment, gem, stop_style, gem1, gem2, gem3, jackpot, source) ON game.sunrong_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.sunrong_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.sunrong_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.sunrong_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.sunrong_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, gate, amount, placed_at) ON game.sunrong_bet TO platform_app;
