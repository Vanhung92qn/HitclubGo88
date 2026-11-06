-- Qilin (Ky Lan / Sun Lan, gid 508): its rounds, bets, per-gate totals and per-player results, the escrow kind of its rounds,
-- its lease row and its switch - inserted CLOSED (docs/THIET-KE-QILIN.md section 7, owner approved 2026-11-06).
--
-- A house game, Sun Rong's shape (V230): three dice walk the qilin 3 to 18 tiles round a board of 32 from where it stood after
-- the last round; the tile it stops on wins one parity gate (0 Chan, 1 Le: the tile's number) and one colour gate (2 Vang ..
-- 6 Lam). A bet on a gate stands alone against the house (house_capital), no balancing, no rake. Business decisions - what a
-- gate pays, the throw, the levers - live in C# (Games.Qilin, Platform.Infrastructure.Games.Qilin). This file declares what
-- must hold whatever the code does:
--   * a round is inserted with where the qilin stands and NO result: the throw (three dice, the stop, the minislot's three gems,
--     the jackpot, where the throw came from) is written once, at the close (status 1 -> 2) - the moment the client is first
--     told it - and never changed; a round voided from betting never has one                    (CHECK, assert-only trigger)
--   * the stop is the start walked by the dice's sum round the 32 tiles; three alike gems are a pop, always of a gate the stop
--     wins; a round that does not pop never shows three alike                                                     (CHECK)
--   * a round starts where the game's newest round left the qilin - its stop, or its start when it was voided - or on tile 1
--     for the game's first round. The newest round is never compacted (V291), so the chain never breaks   (assert-only trigger)
--   * the number, the stakes, the start, the opening and the close never change; the settlement and the end are fixed once,
--     at the close (a pop rests longer)                                                                   (assert-only trigger)
--   * a round moves only 1 -> 2 -> 3 or 1 -> 5 -> 4: a closed round always settles, its result is in the row     (trigger)
--   * at most one live round (1, 2 or 5) per game; game numbers are unique per game          (partial unique index, UNIQUE)
--   * bets, gate totals and positions are written only while their round is open; a player's result is written once, only
--     when the round is settled                                                                              (triggers)
--   * a bet names a gate 0..6 once per request; a request is the key a resent request meets                    (UNIQUE)
-- Its own tables and escrow kind (68, the lane's number): the reconciliations match escrow accounts with their own round ids.
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database
-- transaction (PostgresLedger.PostWithinLockedAsync). Reference kind 26 (the lane's number).

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.qilin_round (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (508).
    game_id           smallint    NOT NULL,
    -- The game number players see ("#" + gn; sid on the wire).
    gn                bigint      NOT NULL,
    -- 1 open - 2 closed (the result plays) - 3 settled - 5 frozen to void - 4 voided.
    status            smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens: the least stake of a bet, the most one
    -- player may hold on one gate (owner Q6, 2026-11-06).
    min_stake         bigint      NOT NULL,
    max_stake         bigint      NOT NULL,
    -- The schedule (Games.Qilin.RoundSchedule): betting until closes_at; the settlement and the end planned at the opening,
    -- the end moved once at the close when the round pops.
    opens_at          timestamptz NOT NULL,
    closes_at         timestamptz NOT NULL,
    settles_at        timestamptz NOT NULL,
    ends_at           timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at         timestamptz,
    settled_at        timestamptz,
    voided_at         timestamptz,
    -- Where the qilin stands when the round opens (cpos while betting).
    start_position    smallint    NOT NULL,
    -- The throw, written at the close: the three dice (resultDice), the tile the qilin stops on (qP), the minislot's three gems
    -- (a gate 0..6 each), whether it popped the jackpot, and where it came from: 1 the dice, 2 the admin's result,
    -- 3 auto-lose, 4 a jackpot pop.
    d1                smallint,
    d2                smallint,
    d3                smallint,
    end_position      smallint,
    gem1              smallint,
    gem2              smallint,
    gem3              smallint,
    jackpot           boolean     NOT NULL DEFAULT false,
    source            smallint,
    CONSTRAINT uq_qilin_round_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_qilin_round_gn CHECK (gn >= 1),
    CONSTRAINT ck_qilin_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    -- 18 x max_stake, the most one player gets back from a stop - it wins its parity (x2) and its colour (Vang or Hong, x10) at once,
    -- both x1.5 on a triple -, stays JavaScript-safe (2^53 - 1).
    CONSTRAINT ck_qilin_round_stakes CHECK (min_stake >= 1 AND max_stake >= min_stake AND max_stake <= 500399958596721),
    CONSTRAINT ck_qilin_round_schedule CHECK (opens_at < closes_at AND closes_at < settles_at AND settles_at < ends_at),
    CONSTRAINT ck_qilin_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_qilin_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_qilin_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    CONSTRAINT ck_qilin_round_start CHECK (start_position BETWEEN 1 AND 32),
    -- The throw is whole or absent, and present exactly when the round closed for its result.
    CONSTRAINT ck_qilin_round_throw_whole CHECK (num_nulls(d1, d2, d3, end_position, gem1, gem2, gem3, source) IN (0, 8)),
    CONSTRAINT ck_qilin_round_thrown CHECK ((d1 IS NOT NULL) = (status IN (2, 3))),
    CONSTRAINT ck_qilin_round_dice CHECK (d1 BETWEEN 1 AND 6 AND d2 BETWEEN 1 AND 6 AND d3 BETWEEN 1 AND 6),
    -- The qilin walks the dice's sum round the ring (Games.Qilin.Board.Walk; the client walks it so, QilinPayoutController.ts).
    CONSTRAINT ck_qilin_round_walk CHECK (end_position = ((start_position - 1 + d1 + d2 + d3) % 32) + 1),
    CONSTRAINT ck_qilin_round_gems CHECK (gem1 BETWEEN 0 AND 6 AND gem2 BETWEEN 0 AND 6 AND gem3 BETWEEN 0 AND 6),
    CONSTRAINT ck_qilin_round_source CHECK (source BETWEEN 1 AND 4),
    -- A pop shows three gems of a gate the stop wins - its parity (the tile's number) or its colour (Games.Qilin.Board, the
    -- client's QilinTileConfig.ts) -; any other round never three alike; no throw, no pop.
    CONSTRAINT ck_qilin_round_jackpot CHECK (
        (d1 IS NULL AND NOT jackpot)
        OR (d1 IS NOT NULL
            AND jackpot = (gem1 = gem2 AND gem2 = gem3)
            AND (NOT jackpot
                 OR gem1 = end_position % 2
                 OR gem1 = (ARRAY[2, 6, 5, 4, 6, 3, 6, 5, 4, 6, 2, 5, 6, 4, 5, 6,
                                  3, 5, 4, 5, 6, 2, 5, 4, 5, 6, 3, 6, 5, 4, 5, 6]::smallint[])[end_position])
            AND jackpot = (source = 4)))
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_qilin_round_live ON game.qilin_round (game_id) WHERE status IN (1, 2, 5);

-- Where a new round starts: where the game's newest round left the qilin (its stop, or its start when it never threw), tile 1
-- for the first. BEFORE INSERT and without effect of its own (CLAUDE.md section 3.3): it reads and compares, nothing else.
CREATE FUNCTION game.qilin_round_assert_start() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    expected smallint;
BEGIN
    SELECT coalesce(r.end_position, r.start_position) INTO expected
      FROM game.qilin_round AS r
     WHERE r.game_id = NEW.game_id
     ORDER BY r.gn DESC
     LIMIT 1;

    IF NEW.start_position IS DISTINCT FROM coalesce(expected, 1) THEN
        RAISE EXCEPTION 'qilin round % of game % starts on tile %, but the qilin stands on tile %',
                        NEW.gn, NEW.game_id, NEW.start_position, coalesce(expected, 1)
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_qilin_round_assert_start
    BEFORE INSERT ON game.qilin_round
    FOR EACH ROW EXECUTE FUNCTION game.qilin_round_assert_start();

-- Every UPDATE of a round is one of the four transitions; the number, the stakes, the start, the opening and the close never
-- change; the throw, the settlement and the end change only at the close (1 -> 2), the settlement after the close and within a
-- minute of it, the end within a minute of the settlement. Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE FUNCTION game.qilin_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'qilin round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.max_stake, NEW.opens_at, NEW.closes_at, NEW.start_position)
       IS DISTINCT FROM (OLD.game_id, OLD.gn, OLD.min_stake, OLD.max_stake, OLD.opens_at, OLD.closes_at, OLD.start_position) THEN
        RAISE EXCEPTION 'qilin round % keeps the number, the stakes, the start and the close it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The throw, the settlement and the end may change ONLY at the close (1 -> 2): the client is told the throw right after
    -- it, and nothing it was told is ever rewritten.
    IF (NEW.d1, NEW.d2, NEW.d3, NEW.end_position, NEW.gem1, NEW.gem2, NEW.gem3, NEW.jackpot, NEW.source, NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM (OLD.d1, OLD.d2, OLD.d3, OLD.end_position, OLD.gem1, OLD.gem2, OLD.gem3, OLD.jackpot, OLD.source, OLD.settles_at, OLD.ends_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'qilin round % keeps its throw and its schedule once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status = 1 AND NEW.status = 2
       AND (NEW.settles_at < NEW.closed_at
            OR NEW.settles_at > NEW.closed_at + interval '1 minute'
            OR NEW.ends_at > NEW.settles_at + interval '1 minute') THEN
        RAISE EXCEPTION 'qilin round % settles after its close and within a minute of it, and ends within a minute of that', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'qilin round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_qilin_round_assert_transition
    BEFORE UPDATE ON game.qilin_round
    FOR EACH ROW EXECUTE FUNCTION game.qilin_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Positions, gate totals and bets
-- ---------------------------------------------------------------------------------------------------

-- One row per player and round: what the player staked over every gate, and - written once, by the settlement - what the round
-- gave back. The lock list of a settlement or a void, the player's history and the daily ranking read it.
CREATE TABLE game.qilin_round_player (
    round_id      bigint      NOT NULL REFERENCES game.qilin_round (id),
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    stake         bigint      NOT NULL,
    returned      bigint,
    first_bet_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_qilin_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_qilin_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_qilin_round_player_player ON game.qilin_round_player (player_id, round_id DESC);

-- Each gate's real money in a round, kept by the bets: the totals the client is told (with the table's guests, never here).
CREATE TABLE game.qilin_round_gate (
    round_id  bigint   NOT NULL REFERENCES game.qilin_round (id),
    gate      smallint NOT NULL,
    stake     bigint   NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_qilin_round_gate_gate CHECK (gate BETWEEN 0 AND 6),
    CONSTRAINT ck_qilin_round_gate_stake CHECK (stake BETWEEN 1 AND 9007199254740991)
);

-- One row per gate of a request: a chip (900) is one, a rebet (1953) up to seven. The request id is chosen by the host when the
-- request arrives and kept while it retries the same request: a resent request finds its rows.
CREATE TABLE game.qilin_bet (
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
    CONSTRAINT uq_qilin_bet_request_gate UNIQUE (request_id, gate),
    CONSTRAINT fk_qilin_bet_position FOREIGN KEY (round_id, player_id) REFERENCES game.qilin_round_player (round_id, player_id),
    CONSTRAINT ck_qilin_bet_gate CHECK (gate BETWEEN 0 AND 6),
    CONSTRAINT ck_qilin_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- A round's bets in placement order: the settlement.
CREATE INDEX ix_qilin_bet_round ON game.qilin_bet (round_id, id);

-- Every statement that inserts bets, gate totals or positions, or changes a gate total: all their rounds are open. The round
-- is read FOR SHARE - the lock a bet takes on it - so a statement that slips in beside a close waits for it, and is then
-- refused (as V230 does for Sun Rong).
CREATE FUNCTION game.qilin_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.qilin_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'qilin round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_qilin_bet_assert_insert_open
    AFTER INSERT ON game.qilin_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.qilin_assert_written_while_round_open();

CREATE TRIGGER trg_qilin_round_gate_assert_insert_open
    AFTER INSERT ON game.qilin_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.qilin_assert_written_while_round_open();

CREATE TRIGGER trg_qilin_round_gate_assert_update_open
    AFTER UPDATE ON game.qilin_round_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.qilin_assert_written_while_round_open();

CREATE TRIGGER trg_qilin_round_player_assert_insert_open
    AFTER INSERT ON game.qilin_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.qilin_assert_written_while_round_open();

-- Every updated position: its key never changes; while it has no result only its stake grows, and only while its round is
-- open; the result is written once, with the stake as it was, and only once the round is settled - the settlement moves the
-- round first, then writes what it paid. BEFORE and without effect of its own (CLAUDE.md section 3.3).
CREATE FUNCTION game.qilin_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round_status smallint;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a qilin position keeps its round, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the qilin position of player % in round % has its result already', OLD.player_id, OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT r.status INTO round_status FROM game.qilin_round AS r WHERE r.id = NEW.round_id;
    IF NEW.returned IS NULL AND round_status <> 1 THEN
        RAISE EXCEPTION 'qilin round % is no longer open (status %): its positions take no stake', NEW.round_id, round_status
            USING ERRCODE = 'GAM03';
    END IF;

    -- A bet adds its stakes to a position, never takes any back: what the escrow holds of the player only grows.
    IF NEW.returned IS NULL AND NEW.stake <= OLD.stake THEN
        RAISE EXCEPTION 'the qilin position of player % in round % only grows while it has no result (% to %)',
                        OLD.player_id, OLD.round_id, OLD.stake, NEW.stake
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (round_status <> 3 OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a qilin position is written by the settlement of its round, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_qilin_round_player_assert_update
    BEFORE UPDATE ON game.qilin_round_player
    FOR EACH ROW EXECUTE FUNCTION game.qilin_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a Qilin round's escrow, owned by its game.qilin_round id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.QilinRoundEscrow (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (68, 'qilin_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 508 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (508);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (508, false, now(), 'migration V290', 'Qilin is brought in closed: it opens with game-switch 508 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.qilin_round, game.qilin_round_player, game.qilin_round_gate, game.qilin_bet TO platform_app;

-- A round is inserted open, with what it is played under, where it starts and no result; only a transition moves it - and the
-- close writes the throw and may move the end (the trigger keeps that to 1 -> 2).
GRANT INSERT (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, start_position) ON game.qilin_round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, settles_at, ends_at,
              d1, d2, d3, end_position, gem1, gem2, gem3, jackpot, source) ON game.qilin_round TO platform_app;

GRANT INSERT (round_id, player_id, stake) ON game.qilin_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.qilin_round_player TO platform_app;

GRANT INSERT (round_id, gate, stake) ON game.qilin_round_gate TO platform_app;
GRANT UPDATE (stake) ON game.qilin_round_gate TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, gate, amount, placed_at) ON game.qilin_bet TO platform_app;
