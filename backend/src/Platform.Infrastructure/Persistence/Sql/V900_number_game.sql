-- Number Game 609, a family of its own: the gen-B clients' Number Game (Go88, Hitclub: gid 129874, lobby tile vgnb_1002, scene
-- NumberGame; docs/cong/go88/HOP-DONG-NUMBER-GAME.md). The canonical id the lead registered (docs/cong/README.md §5). Six tables in three
-- versions: Turbo and Live on 75 balls, Supper 1 and 2 on 75, Mini 1 and 2 on 35.
--
-- What makes it unlike every round game before it: ONE ROUND IS THREE BETTING WINDOWS. A round draws three balls, and each ball has a
-- window of its own — a SEGMENT — with its own rates, its own bets and its own settlement. The wire's odds.id and a bet's ball_id are the
-- segment's id, so a segment is a row, not a number computed out of the round's (contract §5.3). One gate reaches across: Warrior, which
-- asks which of the second and third balls is larger, is placed in segment 1 and settled by segment 3.
--
-- A house game: every bet stands alone against the house (house_capital), no balancing, no rake. Business decisions — which gate a ball
-- wins, what a gate pays, which bets are taken — live in C# (Games.NumberGame, Platform.Infrastructure.Games.NumberGame). This file
-- declares what must hold whatever the code does:
--   * a segment has no ball while it takes bets; its close writes one, once: drawn then, or laid by the admin's levers, the client
--     having no MD5 to keep it to; it never changes after                                            (CHECK, assert-only trigger)
--   * the three balls of a round are all different — the draw is without replacement, and the client refuses a number already out
--     (TNU:484, 615, 628)                                                                            (partial unique index)
--   * a ball is on the board of its table: 1..75, or 1..35 on a Mini table                           (CHECK over game.number_game_board)
--   * a round's table, number and schedule never change; it moves only 1 -> 3 or 1 -> 5 -> 4, and a segment only
--     0 -> 1 -> 2 -> 3, or 0 -> 4 / 1 -> 4 when the round is voided                                  (assert-only triggers)
--   * at most one live round (1 or 5) per table of a game, and at most one open segment per round; a table numbers its rounds once
--     each                                                                                           (partial unique indexes, UNIQUE)
--   * bets and positions are written only while the segment they were placed in is open; a player's result is written once, only when
--     its segment is settled; a position only grows until then (no cancel)                           (triggers)
--   * a bet is one of the nineteen gate kinds, with an index exactly when its kind is one of the five numbered families, a whole number
--     of K (1,000 coins) from 1 to 5,000 K, at a rate above 1, taken once under the request it came with: the request id is the ledger
--     key's, what a bet whose outcome was unknown is sent again under                                (UNIQUE, CHECK)
--   * a bet settles at its own segment, or at the third when it is Warrior                           (CHECK, composite foreign keys)
-- Money never moves here: bets, settlements and voids are ledger transactions that write these rows in the same database transaction
-- (PostgresLedger.PostWithinLockedAsync).
--
-- On EVERY database (the migrations are one for all portals): while the game is closed nothing writes a row of it.
--
-- Live-safe: new functions, tables, a kind, a lease and a switch row, grants. One foreign key into a table that already exists — the
-- positions' into identity.player — takes its SHARE ROW EXCLUSIVE lock and holds it until this migration commits: a sign-up or a
-- player's update waits for the rest of this migration, which is short (every table is new and empty, nothing is scanned). The lock is
-- asked under the migrator's lock timeout (LiveMigration): held by another, the migration gives way (55P03) and is tried again whole; it
-- never queues the portal's writes behind a wait of its own.

-- ---------------------------------------------------------------------------------------------------------------------
-- The boards (Games.NumberGame.NumberGameBoard)
-- ---------------------------------------------------------------------------------------------------------------------

-- How many balls a table's board has: 35 on the two Mini tables (5, 6), 75 on the four others.
CREATE FUNCTION game.number_game_board(table_id smallint) RETURNS smallint
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT CASE WHEN table_id IN (5, 6) THEN 35::smallint ELSE 75::smallint END
$$;

-- One to three different balls of a board: what the admin may lay on a table's next round.
CREATE FUNCTION game.number_game_balls_are_a_set(balls smallint[], board smallint) RETURNS boolean
    LANGUAGE sql IMMUTABLE STRICT
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT array_ndims(balls) = 1 AND cardinality(balls) BETWEEN 1 AND 3
           AND (SELECT count(DISTINCT b.ball) = cardinality(balls) AND bool_and(b.ball BETWEEN 1 AND board)
                  FROM unnest(balls) AS b(ball))
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.number_game_round (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The canonical id (609): the lease, the switch and the levers are the game's.
    game_id         smallint    NOT NULL,
    -- 1 Turbo, 2 Live, 3 and 4 Supper 1 and 2, 5 and 6 Mini 1 and 2 (contract §3.1). The client matches a table by NAME, never by where
    -- it sits in the array (NGC:883-899); these ids are ours, and they say which board the table plays on.
    table_id        smallint    NOT NULL,
    -- The table's number of the round, from 1: what the client prints as the round's id.
    counter         bigint      NOT NULL,
    -- 1 running (a segment of it is open) - 3 settled (all three balls out and paid) - 5 frozen to void - 4 voided.
    status          smallint    NOT NULL DEFAULT 1,
    -- The rhythm (contract §3.2): segment k closes at opens_at + k × segment_seconds; the next round opens at ends_at.
    opens_at        timestamptz NOT NULL,
    segment_seconds smallint    NOT NULL,
    ends_at         timestamptz NOT NULL,
    settled_at      timestamptz,
    voided_at       timestamptz,
    CONSTRAINT uq_number_game_round_counter UNIQUE (game_id, table_id, counter),
    -- The segments carry their table so a ball can be held to the board; this is what their foreign key points at.
    CONSTRAINT uq_number_game_round_table UNIQUE (id, table_id),
    CONSTRAINT ck_number_game_round_table CHECK (table_id BETWEEN 1 AND 6),
    CONSTRAINT ck_number_game_round_counter CHECK (counter >= 1),
    CONSTRAINT ck_number_game_round_status CHECK (status IN (1, 3, 4, 5)),
    CONSTRAINT ck_number_game_round_segment_seconds CHECK (segment_seconds BETWEEN 5 AND 600),
    CONSTRAINT ck_number_game_round_schedule CHECK (ends_at >= opens_at + make_interval(secs => 3 * segment_seconds)),
    CONSTRAINT ck_number_game_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_number_game_round_voided CHECK ((voided_at IS NULL) = (status <> 4))
);

-- One live round per table: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_number_game_round_live ON game.number_game_round (game_id, table_id) WHERE status IN (1, 5);

-- A table's published rounds by when they were settled: result?date= (the day's page and count).
CREATE INDEX ix_number_game_round_settled ON game.number_game_round (game_id, table_id, settled_at DESC) WHERE status = 3;

-- Every UPDATE of a round is one of the three transitions, and its table, number and schedule never change. Assert-only: it decides
-- nothing, it refuses (CLAUDE.md §8).
CREATE FUNCTION game.number_game_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (3, 5))
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'number game 609 round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.table_id, NEW.counter, NEW.opens_at, NEW.segment_seconds, NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.table_id, OLD.counter, OLD.opens_at, OLD.segment_seconds, OLD.ends_at) THEN
        RAISE EXCEPTION 'number game 609 round % keeps the table, number and rhythm it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_number_game_round_assert_transition
    BEFORE UPDATE ON game.number_game_round
    FOR EACH ROW EXECUTE FUNCTION game.number_game_round_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Segments: one betting window and one ball each, three to a round. A segment's id is the wire's odds.id and a bet's ball_id.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.number_game_segment (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    round_id   bigint      NOT NULL,
    -- The round's table, carried here so a ball can be held to the board of the right size.
    table_id   smallint    NOT NULL,
    segment    smallint    NOT NULL,
    -- 0 waiting its turn - 1 open (taking bets) - 2 closed (its ball drawn, not yet paid) - 3 settled (the ball paid and published) -
    -- 4 voided. The close and the settlement are two transactions, as Keno's are: once 2 is committed the ball is fixed, so a settlement
    -- that fails is tried again on the SAME ball and nothing can re-roll until the house likes the answer. 🔴 A ball of a segment at 2
    -- reaches no wire: only 3 publishes it (contract §3.4).
    status     smallint    NOT NULL DEFAULT 0,
    opens_at   timestamptz NOT NULL,
    closes_at  timestamptz NOT NULL,
    -- The ball, written by the close. 🔴 It reaches the wire only once the segment is settled (contract §3.4).
    ball       smallint,
    -- The close took the ball from one of the admin's levers rather than from a fair draw (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    steered    boolean     NOT NULL DEFAULT false,
    closed_at  timestamptz,
    settled_at timestamptz,
    CONSTRAINT uq_number_game_segment_of_round UNIQUE (round_id, segment),
    -- What a bet points at: both its segments are of its round, and are the segment they say they are.
    CONSTRAINT uq_number_game_segment_place UNIQUE (id, round_id, segment),
    CONSTRAINT fk_number_game_segment_round FOREIGN KEY (round_id, table_id)
        REFERENCES game.number_game_round (id, table_id),
    CONSTRAINT ck_number_game_segment_segment CHECK (segment BETWEEN 1 AND 3),
    CONSTRAINT ck_number_game_segment_status CHECK (status IN (0, 1, 2, 3, 4)),
    CONSTRAINT ck_number_game_segment_window CHECK (opens_at < closes_at),
    CONSTRAINT ck_number_game_segment_ball CHECK (
        (ball IS NOT NULL) = (status IN (2, 3)) AND (ball IS NULL OR ball BETWEEN 1 AND game.number_game_board(table_id))),
    CONSTRAINT ck_number_game_segment_closed CHECK ((closed_at IS NULL) = (status NOT IN (2, 3))),
    CONSTRAINT ck_number_game_segment_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_number_game_segment_steered CHECK (NOT steered OR status IN (2, 3))
);

-- The three balls of a round are all different: the drum has no replacement.
CREATE UNIQUE INDEX uq_number_game_segment_ball ON game.number_game_segment (round_id, ball) WHERE ball IS NOT NULL;

-- One open segment per round: the next opens only once the one before it has paid.
CREATE UNIQUE INDEX uq_number_game_segment_open ON game.number_game_segment (round_id) WHERE status = 1;

-- Every UPDATE of a segment is one of its transitions; its round, table, number and window never change, and its ball is written by the
-- close alone. Assert-only.
CREATE FUNCTION game.number_game_segment_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 0 AND NEW.status IN (1, 4))
         OR (OLD.status = 1 AND NEW.status IN (2, 4))
         OR (OLD.status = 2 AND NEW.status = 3)) THEN
        RAISE EXCEPTION 'number game 609 segment % of round % cannot go from status % to %',
                        OLD.segment, OLD.round_id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.round_id, NEW.table_id, NEW.segment, NEW.opens_at, NEW.closes_at)
       IS DISTINCT FROM
       (OLD.round_id, OLD.table_id, OLD.segment, OLD.opens_at, OLD.closes_at) THEN
        RAISE EXCEPTION 'number game 609 segment % of round % keeps the window it was opened with', OLD.segment, OLD.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.ball, NEW.steered) IS DISTINCT FROM (OLD.ball, OLD.steered) AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'number game 609 segment % of round % keeps its ball once closed', OLD.segment, OLD.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status IN (2, 3) AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'number game 609 segment % of round % keeps the time it was closed at', OLD.segment, OLD.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_number_game_segment_assert_transition
    BEFORE UPDATE ON game.number_game_segment
    FOR EACH ROW EXECUTE FUNCTION game.number_game_segment_assert_transition();

-- ---------------------------------------------------------------------------------------------------------------------
-- Positions and bets
-- ---------------------------------------------------------------------------------------------------------------------

-- One row per player and SETTLING segment: what the player has staked on it and, written once by its settlement, what it gave back. A
-- Warrior bet of segment 1 belongs to the position of segment 3, which is what pays it.
CREATE TABLE game.number_game_round_player (
    segment_id   bigint      NOT NULL REFERENCES game.number_game_segment (id),
    player_id    bigint      NOT NULL REFERENCES identity.player (id),
    stake        bigint      NOT NULL,
    returned     bigint,
    first_bet_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (segment_id, player_id),
    CONSTRAINT ck_number_game_round_player_stake CHECK (stake BETWEEN 1000 AND 9007199254740991),
    CONSTRAINT ck_number_game_round_player_returned CHECK (returned BETWEEN 0 AND 9007199254740991)
);

CREATE INDEX ix_number_game_round_player_player ON game.number_game_round_player (player_id, segment_id DESC);

-- One row per bet: the client sends one gate and one amount a request (NGC:413-426) and names no request of its own, so the host gives
-- each request its id as it arrives.
CREATE TABLE game.number_game_bet (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the request arrives: the ledger key, what a bet whose outcome was unknown is sent again under.
    request_id        uuid        NOT NULL,
    round_id          bigint      NOT NULL,
    -- The segment it was placed in, and the one that settles it: the same, save Warrior, which waits for the third ball.
    segment           smallint    NOT NULL,
    segment_id        bigint      NOT NULL,
    settle_segment    smallint    NOT NULL,
    settle_segment_id bigint      NOT NULL,
    player_id         bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id          bigint      NOT NULL,
    -- Games.NumberGame.NumberGameBetKind: 1 one number, 2 col, 3 row, 4 group3, 5 group5, 6 over, 7 under, 8 odd, 9 even,
    -- 10..13 the next combos, 14 next high, 15 next low, 16 blue, 17 red, 18 warrior 2, 19 warrior 3.
    bet_kind          smallint    NOT NULL,
    -- Which of a numbered family, or 0 for the kinds that have none.
    bet_index         smallint    NOT NULL,
    -- Coins: a whole number of K (1,000 coins), 1 to 5,000 K (PDN:41-44).
    amount            bigint      NOT NULL,
    -- What a win returns, the stake included, in hundredths of the stake: the rate the SERVER worked out when the bet was taken, the one
    -- it is settled at. What the client sent is only ever compared with it (the lead, 2026-12-27).
    rate              smallint    NOT NULL,
    -- What the client wrote beside the bet (PDN:942): "[<prev_number>] @ <rate>;<gate label>;Number Wheel;<table name>". Kept WORD FOR
    -- WORD, to be given back as odddesc in the bet history (contract §4.3); the server reads part [1] of it in ONE place only — a Mini
    -- table's first window, where both Warrior buttons send next_l (defect N4) — and never anywhere else.
    bet_desc          text        NOT NULL,
    placed_at         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_number_game_bet_request UNIQUE (request_id),
    CONSTRAINT ck_number_game_bet_desc CHECK (length(bet_desc) <= 200),
    CONSTRAINT fk_number_game_bet_placed FOREIGN KEY (segment_id, round_id, segment)
        REFERENCES game.number_game_segment (id, round_id, segment),
    CONSTRAINT fk_number_game_bet_settles FOREIGN KEY (settle_segment_id, round_id, settle_segment)
        REFERENCES game.number_game_segment (id, round_id, segment),
    CONSTRAINT fk_number_game_bet_position FOREIGN KEY (settle_segment_id, player_id)
        REFERENCES game.number_game_round_player (segment_id, player_id),
    CONSTRAINT ck_number_game_bet_kind CHECK (bet_kind BETWEEN 1 AND 19),
    -- Only the five numbered families carry an index, and it is never larger than the widest board.
    CONSTRAINT ck_number_game_bet_index CHECK (
        bet_index BETWEEN 0 AND 75 AND (bet_index = 0) = (bet_kind NOT BETWEEN 1 AND 5)),
    -- Warrior is placed in segment 1 and settled by segment 3; everything else settles where it was placed.
    CONSTRAINT ck_number_game_bet_settles CHECK (
        settle_segment = CASE WHEN bet_kind IN (18, 19) THEN 3 ELSE segment END
        AND (settle_segment = segment) = (settle_segment_id = segment_id)),
    CONSTRAINT ck_number_game_bet_amount CHECK (amount BETWEEN 1000 AND 5000000 AND amount % 1000 = 0),
    CONSTRAINT ck_number_game_bet_rate CHECK (rate BETWEEN 101 AND 10000)
);

-- A segment's bets in placement order: the settlement.
CREATE INDEX ix_number_game_bet_settle_segment ON game.number_game_bet (settle_segment_id, id);

-- A round's bets: the round's detail page.
CREATE INDEX ix_number_game_bet_round ON game.number_game_bet (round_id, id);

-- A player's bets by day: bet/ofday and bet/detail.
CREATE INDEX ix_number_game_bet_player ON game.number_game_bet (player_id, placed_at DESC);

-- Every statement that inserts bets: the segment each was placed in is open. The segment is read FOR SHARE — the lock a bet takes on it —
-- so a statement that slips in beside a close waits for it, and is then refused (as V690 for Keno 2415).
CREATE FUNCTION game.number_game_assert_bet_while_segment_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT s.id, s.round_id, s.segment, s.status
          FROM game.number_game_segment AS s
         WHERE s.id = ANY (ARRAY(SELECT DISTINCT w.segment_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'number game 609 segment % of round % is no longer open (status %): game.% takes no % for it',
                            seen.segment, seen.round_id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_number_game_bet_assert_insert_open
    AFTER INSERT ON game.number_game_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.number_game_assert_bet_while_segment_open();

-- Every statement that inserts positions: the segment that will settle them has not run yet. A Warrior bet of segment 1 opens the
-- position of segment 3, which is still waiting its turn — so 0 as well as 1 is right here, and 2, 3 and 4 are not.
CREATE FUNCTION game.number_game_assert_position_before_settlement() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT s.id, s.round_id, s.segment, s.status
          FROM game.number_game_segment AS s
         WHERE s.id = ANY (ARRAY(SELECT DISTINCT w.segment_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status NOT IN (0, 1) THEN
            RAISE EXCEPTION 'number game 609 segment % of round % has run already (status %): it takes no new position',
                            seen.segment, seen.round_id, seen.status
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_number_game_round_player_assert_insert_open
    AFTER INSERT ON game.number_game_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.number_game_assert_position_before_settlement();

-- Every updated position: its key never changes; while it has no result its stake only GROWS, and only while the segment that will
-- settle it has yet to run; the result is written once, with the stake as it was, and only once that segment is settled. BEFORE and
-- without effect of its own (CLAUDE.md §3.3): it reads the segment and compares the rows.
CREATE FUNCTION game.number_game_round_player_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    segment_status smallint;
BEGIN
    IF (NEW.segment_id, NEW.player_id, NEW.first_bet_at) IS DISTINCT FROM (OLD.segment_id, OLD.player_id, OLD.first_bet_at) THEN
        RAISE EXCEPTION 'a number game 609 position keeps its segment, its player and the time of its first bet'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.returned IS NOT NULL THEN
        RAISE EXCEPTION 'the number game 609 position of player % in segment % has its result already', OLD.player_id, OLD.segment_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT s.status INTO segment_status FROM game.number_game_segment AS s WHERE s.id = NEW.segment_id;
    IF NEW.returned IS NULL AND (segment_status NOT IN (0, 1) OR NEW.stake <= OLD.stake) THEN
        RAISE EXCEPTION 'the number game 609 position of player % in segment % only grows, before that segment runs (stake % to %, status %)',
                        OLD.player_id, OLD.segment_id, OLD.stake, NEW.stake, segment_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF NEW.returned IS NOT NULL AND (segment_status NOT IN (3, 4) OR NEW.stake <> OLD.stake) THEN
        RAISE EXCEPTION 'the result of a number game 609 position is written by the settlement or the void of its segment, with its stake as it was'
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_number_game_round_player_assert_update
    BEFORE UPDATE ON game.number_game_round_player
    FOR EACH ROW EXECUTE FUNCTION game.number_game_round_player_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result (chỉnh cầu): one pending set of up to three balls per table of the game, laid by the table's next round — the
-- first close binds it to that round, and the round's later segments read it again by applied_round_id.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.number_game_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    table_id         smallint    NOT NULL,
    -- One, two or three balls: the first segments of the round take them in order, the rest are drawn.
    balls            smallint[]  NOT NULL,
    -- 1 pending (waits for the table's next round) - 2 bound to a round, and used by it - 3 cancelled (by the admin; a close never
    -- cancels one).
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint      REFERENCES game.number_game_round (id),
    applied_at       timestamptz,
    CONSTRAINT ck_ngro_table CHECK (table_id BETWEEN 1 AND 6),
    CONSTRAINT ck_ngro_balls CHECK (game.number_game_balls_are_a_set(balls, game.number_game_board(table_id))),
    CONSTRAINT ck_ngro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_ngro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_ngro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_number_game_result_override_pending
    ON game.number_game_result_override (game_id, table_id) WHERE status = 1;

-- The round a pending set was bound to, read again by its second and third segments.
CREATE UNIQUE INDEX uq_number_game_result_override_round
    ON game.number_game_result_override (applied_round_id) WHERE applied_round_id IS NOT NULL;

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a round's escrow, owned by its game.number_game_round id. One a round, not one a segment: a settlement pays the positions
-- of its own segment and leaves the rest of the round's stakes where they are, so the escrow is empty only when the round is done.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.NumberGameRoundEscrow (LedgerSmokeTests compares the two); 81 the lead's (27/12).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (81, 'number_game_round_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: the lead opens it after the deploy (game-switch 609 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (609);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (609, false, now(), 'migration V900', 'Number Game 609, for the gen-B portals, is brought in closed: it opens with game-switch 609 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.number_game_round, game.number_game_segment, game.number_game_round_player, game.number_game_bet TO platform_app;

-- A round is inserted running, with its table, number and rhythm; only a transition moves it.
GRANT INSERT (game_id, table_id, counter, opens_at, segment_seconds, ends_at) ON game.number_game_round TO platform_app;
GRANT UPDATE (status, settled_at, voided_at) ON game.number_game_round TO platform_app;

-- A segment is inserted with its window; only a transition moves it, and only the close writes its ball.
GRANT INSERT (round_id, table_id, segment, status, opens_at, closes_at) ON game.number_game_segment TO platform_app;
GRANT UPDATE (status, ball, steered, closed_at, settled_at) ON game.number_game_segment TO platform_app;

GRANT INSERT (segment_id, player_id, stake) ON game.number_game_round_player TO platform_app;
GRANT UPDATE (stake, returned) ON game.number_game_round_player TO platform_app;

-- A bet is inserted whole and never changed.
GRANT INSERT (request_id, round_id, segment, segment_id, settle_segment, settle_segment_id, player_id, login_id, bet_kind, bet_index,
              amount, rate, bet_desc) ON game.number_game_bet TO platform_app;

-- The admin host writes (and reads) the pending result; a new row is always pending, the game host binds and stamps it.
GRANT SELECT ON game.number_game_result_override TO backoffice_app;
GRANT INSERT (game_id, table_id, balls, created_by, note) ON game.number_game_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.number_game_result_override TO backoffice_app;
GRANT SELECT ON game.number_game_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.number_game_result_override TO platform_app;
