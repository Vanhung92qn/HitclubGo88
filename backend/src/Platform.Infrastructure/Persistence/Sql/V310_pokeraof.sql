-- Poker on the cc30 tables (the Poker family's tables of the lobby-mode client; first version "AOF" - All-in or Fold, gid 426, cc30
-- service "7985"): its levels, tables, sittings, hands, the seats of a hand and the moves the clients sent, the table-stack account
-- kind of its players, its lease row and its switch - inserted CLOSED (docs/THIET-KE-POKER-AOF.md section 5, owner approved
-- 2026-11-07). Poker 6 (the Simms tables, game.card_*) is not touched.
--
-- Business decisions - who acts, who wins, what a pot pays, what the board is - live in C# (Games.Poker.Aof,
-- Platform.Infrastructure.Games.Poker). This file declares what must hold whatever the code does:
--   * a level's big blind is twice its small blind, what it takes to sit eight big blinds (the client keeps 8 BB, GameDirector7985.ts:944)
--   * a hand moves only 1 -> 2 -> 3 (acting, closed, settled): never voided, it is only made at the deal, and a dealt hand always
--     plays to its settlement; its blinds, positions and times of opening never change; its board and its ending are written once,
--     when it closes; its settlement once (CHECK, assert-only trigger)
--   * at most one live hand (1, 2) per table; game numbers unique per game                         (partial unique index, UNIQUE)
--   * the seats of a hand are dealt with it; a seat acts once, while the hand is acting, and an all-in puts every chip in; the
--     chances shown are written when the hand closes; a seat's result once, when it is settled (triggers, CHECK)
--   * a player sits at one table of the family at a time; a place holds one player             (partial unique indexes)
-- Money never moves here: buy-ins, top-ups, cash-outs and the settlements are ledger transactions that write these rows in the same
-- database transaction (PostgresLedger.PostWithinLockedAsync). Cards are Games.Poker.Card codes ((face - 1) * 4 + suit): the wire's
-- codes are another order (docs/HOP-DONG-POKER-AOF.md section 2), turned at the wire only.

-- ---------------------------------------------------------------------------------------------------------------------
-- Levels, tables, sittings
-- ---------------------------------------------------------------------------------------------------------------------

-- A level of a game at one size of table: the lobby's group ("tg", LobbyWriter7985) - its blinds, what it takes to sit, its rake.
CREATE TABLE game.poker_level (
    game_id      smallint    NOT NULL,
    level        smallint    NOT NULL,
    capacity     smallint    NOT NULL,
    small_blind  bigint      NOT NULL,
    big_blind    bigint      NOT NULL,
    -- What it takes to sit, and what a stack is topped up to before a hand: the client's minAmount (RANK_GROUP, GameDefine7985.ts:185-194).
    min_amount   bigint      NOT NULL,
    -- Of what a showdown's winners take from the others; a hand won alone pays none (THIET-KE section 13, Q6).
    rake_bp      smallint    NOT NULL,
    PRIMARY KEY (game_id, level, capacity),
    CONSTRAINT ck_poker_level CHECK (
        level BETWEEN 1 AND 99 AND capacity BETWEEN 2 AND 9 AND small_blind >= 1 AND big_blind = 2 * small_blind
        AND min_amount = 8 * big_blind AND min_amount <= 9007199254740991 AND rake_bp BETWEEN 0 AND 10000)
);

CREATE TABLE game.poker_table (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL,
    level       smallint    NOT NULL,
    capacity    smallint    NOT NULL,
    -- 1 open - 2 closed (an empty table the lobby no longer needs).
    status      smallint    NOT NULL DEFAULT 1,
    -- Bumped by every change the narrators of every host must tell (a seat, a move, a hand): they read the table again when it moves.
    seq         bigint      NOT NULL DEFAULT 0,
    -- The hands it has dealt: what keys a top-up between two of them.
    dealt       bigint      NOT NULL DEFAULT 0,
    -- The button of its last hand (Games.Poker.Aof.AofSetup.NextButton).
    button      smallint,
    created_at  timestamptz NOT NULL DEFAULT now(),
    closed_at   timestamptz,
    CONSTRAINT fk_poker_table_level FOREIGN KEY (game_id, level, capacity) REFERENCES game.poker_level (game_id, level, capacity),
    CONSTRAINT ck_poker_table_status CHECK (status IN (1, 2) AND (closed_at IS NULL) = (status = 1)),
    CONSTRAINT ck_poker_table_counts CHECK (seq >= 0 AND dealt >= 0),
    CONSTRAINT ck_poker_table_button CHECK (button IS NULL OR button BETWEEN 1 AND capacity)
);

CREATE INDEX ix_poker_table_open ON game.poker_table (game_id, level, capacity) WHERE status = 1;

-- What a table is never changes; its counters only grow; it closes once. Assert-only (CLAUDE.md section 8).
CREATE FUNCTION game.poker_table_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.level, NEW.capacity, NEW.created_at) IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.level, OLD.capacity, OLD.created_at)
       OR NEW.seq < OLD.seq OR NEW.dealt < OLD.dealt OR (OLD.status = 2 AND NEW IS DISTINCT FROM OLD) THEN
        RAISE EXCEPTION 'poker table % keeps what it is, its counters only grow, and a closed table changes no more', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_poker_table_assert_update
    BEFORE UPDATE ON game.poker_table
    FOR EACH ROW EXECUTE FUNCTION game.poker_table_assert_update();

-- A sitting: a player at a place of a table, from its buy-in to the stack paid back. Its id names its ledger transactions
-- (LedgerReferenceKind.PokerSeat, 31); its money is the player's table stack (AccountKind.PokerSeatStack, 69).
CREATE TABLE game.poker_seat (
    id                 bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id            smallint    NOT NULL,
    table_id           bigint      NOT NULL REFERENCES game.poker_table (id),
    seat_no            smallint    NOT NULL,
    player_id          bigint      NOT NULL REFERENCES identity.player (id),
    -- A card bot (THIET-KE section 10): sits and plays by the same commands.
    machine            boolean     NOT NULL DEFAULT false,
    sat_at             timestamptz NOT NULL,
    -- Its buy-in went through: only then is it dealt in.
    bought_in          boolean     NOT NULL DEFAULT false,
    -- Refreshed while a socket of the player watches the table.
    last_seen_at       timestamptz NOT NULL,
    -- It timed out (or asked to): not dealt in until it comes back ("Quay lai").
    sitting_out_since  timestamptz,
    -- It asked to leave during a hand: it leaves once that hand is settled.
    leave_after_hand   boolean     NOT NULL DEFAULT false,
    -- "Tu dong rut khi tien lon hon": the stack above which the cash goes back at the end of a hand.
    auto_cash_out      bigint,
    left_at            timestamptz,
    -- 1 stood up - 2 left the table - 3 sat out too long - 4 short of money for a top-up - 5 nobody watched it - 6 refused buy-in - 7 table closed.
    left_why           smallint,
    CONSTRAINT ck_poker_seat_left CHECK ((left_at IS NULL) = (left_why IS NULL) AND (left_at IS NULL OR left_at >= sat_at)
                                         AND (left_why IS NULL OR left_why BETWEEN 1 AND 7)),
    CONSTRAINT ck_poker_seat_auto CHECK (auto_cash_out IS NULL OR auto_cash_out BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_poker_seat_no CHECK (seat_no BETWEEN 1 AND 9)
);

-- One player at a place, and a player at one table of the family at a time: its stack account is one per player.
CREATE UNIQUE INDEX uq_poker_seat_place ON game.poker_seat (table_id, seat_no) WHERE left_at IS NULL;
CREATE UNIQUE INDEX uq_poker_seat_player ON game.poker_seat (player_id) WHERE left_at IS NULL;
CREATE INDEX ix_poker_seat_table ON game.poker_seat (table_id) WHERE left_at IS NULL;

CREATE FUNCTION game.poker_seat_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.table_id, NEW.seat_no, NEW.player_id, NEW.machine, NEW.sat_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.table_id, OLD.seat_no, OLD.player_id, OLD.machine, OLD.sat_at)
       OR (OLD.bought_in AND NOT NEW.bought_in)
       OR (OLD.left_at IS NOT NULL AND NEW IS DISTINCT FROM OLD) THEN
        RAISE EXCEPTION 'poker seat % keeps its table, its place, its player and its sitting down; its buy-in stays; a left seat changes no more', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_poker_seat_assert_update
    BEFORE UPDATE ON game.poker_seat
    FOR EACH ROW EXECUTE FUNCTION game.poker_seat_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- Hands and their seats
-- ---------------------------------------------------------------------------------------------------------------------

-- The game numbers players see ("#" + gn): one sequence for the family's tables.
CREATE SEQUENCE game.poker_hand_gn AS bigint;

CREATE TABLE game.poker_hand (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id           smallint    NOT NULL,
    table_id          bigint      NOT NULL REFERENCES game.poker_table (id),
    gn                bigint      NOT NULL,
    -- 1 acting (dealt; seats to act) - 2 closed (nobody acts; its board, if a showdown, drawn) - 3 settled.
    status            smallint    NOT NULL DEFAULT 1,
    -- Which rules played it (Games.Poker.Aof): a later version reads an older hand by its own.
    rules_version     smallint    NOT NULL,
    small_blind       bigint      NOT NULL,
    big_blind         bigint      NOT NULL,
    rake_bp           smallint    NOT NULL,
    button            smallint    NOT NULL,
    small_blind_seat  smallint    NOT NULL,
    big_blind_seat    smallint    NOT NULL,
    -- The phases (Games.Poker.Aof.AofClock): 1 from opened_at (the blinds), 3 from dealt_at, 4 from acting_from; after the last move
    -- 5 from closed_at, 6 from result_at (a showdown only), 7 from finish_at, 8 from confirm_at; the next hand may open from ends_at.
    opened_at         timestamptz NOT NULL,
    dealt_at          timestamptz NOT NULL,
    acting_from       timestamptz NOT NULL,
    -- The seat to act and when its time runs out; none once the hand is closed.
    turn_seat         smallint,
    turn_ends_at      timestamptz,
    closed_at         timestamptz,
    showdown          boolean,
    -- The five cards of the board, drawn when the hand closes with a showdown; never on the wire before phase 6.
    board             smallint[],
    result_at         timestamptz,
    finish_at         timestamptz,
    confirm_at        timestamptz,
    ends_at           timestamptz,
    settled_at        timestamptz,
    -- What the winners took from the others (the rake's base) and the rake.
    collected         bigint,
    rake              bigint,
    -- A lever chose its cards rather than a fair draw (THIET-KE section 11; stage H).
    steered           boolean     NOT NULL DEFAULT false,
    CONSTRAINT uq_poker_hand_gn UNIQUE (game_id, gn),
    CONSTRAINT ck_poker_hand_gn CHECK (gn >= 1),
    CONSTRAINT ck_poker_hand_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_poker_hand_rules CHECK (rules_version = 1),
    CONSTRAINT ck_poker_hand_blinds CHECK (small_blind >= 1 AND big_blind = 2 * small_blind AND rake_bp BETWEEN 0 AND 10000),
    CONSTRAINT ck_poker_hand_opening CHECK (opened_at < dealt_at AND dealt_at < acting_from),
    CONSTRAINT ck_poker_hand_turn CHECK (
        (turn_seat IS NULL) = (turn_ends_at IS NULL) AND (turn_seat IS NULL OR (status = 1 AND turn_ends_at > acting_from))),
    CONSTRAINT ck_poker_hand_closed CHECK (
        (closed_at IS NULL) = (status = 1) AND (showdown IS NULL) = (closed_at IS NULL) AND (finish_at IS NULL) = (closed_at IS NULL)
        AND (confirm_at IS NULL) = (closed_at IS NULL) AND (ends_at IS NULL) = (closed_at IS NULL)
        AND ((result_at IS NOT NULL) = coalesce(showdown, false))
        AND (closed_at IS NULL OR (closed_at <= coalesce(result_at, finish_at) AND coalesce(result_at, finish_at) <= finish_at
                                   AND finish_at < confirm_at AND confirm_at < ends_at))),
    CONSTRAINT ck_poker_hand_board CHECK (
        (board IS NOT NULL) = coalesce(showdown, false)
        AND (board IS NULL OR (cardinality(board) = 5 AND array_ndims(board) = 1 AND array_position(board, NULL) IS NULL
                               AND 0 <= ALL (board) AND 51 >= ALL (board)))),
    CONSTRAINT ck_poker_hand_settled CHECK (
        (settled_at IS NULL) = (status <> 3) AND (collected IS NULL) = (settled_at IS NULL) AND (rake IS NULL) = (settled_at IS NULL)
        AND (rake IS NULL OR (collected >= 0 AND rake BETWEEN 0 AND collected)))
);

-- One live hand per table: the next opens only once the money of the last is done, and two drivers cannot both deal one.
CREATE UNIQUE INDEX uq_poker_hand_live ON game.poker_hand (table_id) WHERE status IN (1, 2);
CREATE INDEX ix_poker_hand_table ON game.poker_hand (table_id, id DESC);

-- Every UPDATE of a hand is one of its transitions or what its phase may write. Assert-only: it decides nothing, it refuses.
CREATE FUNCTION game.poker_hand_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT (NEW.status = OLD.status OR (OLD.status = 1 AND NEW.status = 2) OR (OLD.status = 2 AND NEW.status = 3)) THEN
        RAISE EXCEPTION 'poker hand % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.table_id, NEW.gn, NEW.rules_version, NEW.small_blind, NEW.big_blind, NEW.rake_bp, NEW.button,
        NEW.small_blind_seat, NEW.big_blind_seat, NEW.opened_at, NEW.dealt_at, NEW.acting_from)
       IS DISTINCT FROM
       (OLD.game_id, OLD.table_id, OLD.gn, OLD.rules_version, OLD.small_blind, OLD.big_blind, OLD.rake_bp, OLD.button,
        OLD.small_blind_seat, OLD.big_blind_seat, OLD.opened_at, OLD.dealt_at, OLD.acting_from) THEN
        RAISE EXCEPTION 'poker hand % keeps its number, table, blinds, positions and opening', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.turn_seat, NEW.turn_ends_at) IS DISTINCT FROM (OLD.turn_seat, OLD.turn_ends_at) AND OLD.status <> 1 THEN
        RAISE EXCEPTION 'poker hand %: the turn moves only while it is acting', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.closed_at, NEW.showdown, NEW.board, NEW.result_at, NEW.finish_at, NEW.confirm_at, NEW.ends_at)
       IS DISTINCT FROM (OLD.closed_at, OLD.showdown, OLD.board, OLD.result_at, OLD.finish_at, OLD.confirm_at, OLD.ends_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'poker hand % is closed once: its board and its ending are written then', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.settled_at, NEW.collected, NEW.rake) IS DISTINCT FROM (OLD.settled_at, OLD.collected, OLD.rake)
       AND NOT (OLD.status = 2 AND NEW.status = 3) THEN
        RAISE EXCEPTION 'poker hand % is settled once', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.steered IS DISTINCT FROM OLD.steered AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'poker hand %: only its closing steers it', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_poker_hand_assert_update
    BEFORE UPDATE ON game.poker_hand
    FOR EACH ROW EXECUTE FUNCTION game.poker_hand_assert_update();

-- A seat dealt in: its sitting, its chips at the deal (its table stack then), its hole, what it put in, its move, the chances it was
-- shown, and - once the hand is settled - its result.
CREATE TABLE game.poker_hand_seat (
    hand_id      bigint      NOT NULL REFERENCES game.poker_hand (id),
    seat_no      smallint    NOT NULL,
    seat_id      bigint      NOT NULL REFERENCES game.poker_seat (id),
    player_id    bigint      NOT NULL REFERENCES identity.player (id),
    machine      boolean     NOT NULL,
    chips        bigint      NOT NULL,
    -- Its two cards (Games.Poker.Card codes); never on the wire to another seat before a showdown turns them.
    hole         smallint[]  NOT NULL,
    committed    bigint      NOT NULL,
    -- 0 none - 1 all in - 2 fold - 3 folded by the machine (its time ran out).
    action       smallint    NOT NULL DEFAULT 0,
    -- The order of the moves of the hand (1, 2, ...): what the hand is read back by (AofHand.Replay).
    move_no      smallint,
    acted_at     timestamptz,
    -- The chances shown, in thousandths: to this seat alone at the deal; to every one at the showdown and on the flop, turn, river.
    odds_deal    smallint    NOT NULL,
    odds_show    smallint,
    odds_flop    smallint,
    odds_turn    smallint,
    odds_river   smallint,
    won          bigint,
    rake         bigint,
    net          bigint,
    chips_after  bigint,
    PRIMARY KEY (hand_id, seat_no),
    CONSTRAINT uq_poker_hand_seat_player UNIQUE (hand_id, player_id),
    CONSTRAINT ck_poker_hand_seat_no CHECK (seat_no BETWEEN 1 AND 9),
    CONSTRAINT ck_poker_hand_seat_chips CHECK (chips BETWEEN 1 AND 9007199254740991 AND committed BETWEEN 0 AND chips),
    CONSTRAINT ck_poker_hand_seat_hole CHECK (
        cardinality(hole) = 2 AND array_ndims(hole) = 1 AND array_position(hole, NULL) IS NULL AND 0 <= ALL (hole) AND 51 >= ALL (hole)
        AND hole[1] <> hole[2]),
    CONSTRAINT ck_poker_hand_seat_action CHECK (
        action BETWEEN 0 AND 3 AND (action = 0) = (move_no IS NULL) AND (move_no IS NULL) = (acted_at IS NULL)
        AND (action <> 1 OR committed = chips)),
    CONSTRAINT ck_poker_hand_seat_odds CHECK (
        odds_deal BETWEEN 0 AND 1000 AND coalesce(odds_show, 0) BETWEEN 0 AND 1000 AND coalesce(odds_flop, 0) BETWEEN 0 AND 1000
        AND coalesce(odds_turn, 0) BETWEEN 0 AND 1000 AND coalesce(odds_river, 0) BETWEEN 0 AND 1000),
    CONSTRAINT ck_poker_hand_seat_result CHECK (
        (won IS NULL) = (net IS NULL) AND (rake IS NULL) = (net IS NULL) AND (chips_after IS NULL) = (net IS NULL)
        AND (net IS NULL OR (won >= 0 AND rake >= 0 AND net = won - committed AND chips_after = chips + net)))
);

CREATE INDEX ix_poker_hand_seat_player ON game.poker_hand_seat (player_id, hand_id DESC);
CREATE INDEX ix_poker_hand_seat_seat ON game.poker_hand_seat (seat_id);

-- The seats of a hand are dealt with it: inserted while it is acting (the deal makes the hand first, in the same transaction).
CREATE FUNCTION game.poker_hand_seat_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT h.id, h.status FROM game.poker_hand AS h WHERE h.id = ANY (ARRAY(SELECT DISTINCT w.hand_id FROM written AS w)) FOR SHARE
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'poker hand % is not being dealt (status %): it takes no seat', seen.id, seen.status
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_poker_hand_seat_assert_insert
    AFTER INSERT ON game.poker_hand_seat
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.poker_hand_seat_assert_insert();

-- A seat moves once, while its hand acts; the chances of the showdown and the board are written when it closes; its result once, when
-- it is settled. BEFORE and without effect of its own (CLAUDE.md section 3.3).
CREATE FUNCTION game.poker_hand_seat_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    hand_status smallint;
BEGIN
    IF (NEW.hand_id, NEW.seat_no, NEW.seat_id, NEW.player_id, NEW.machine, NEW.chips, NEW.hole, NEW.odds_deal)
       IS DISTINCT FROM (OLD.hand_id, OLD.seat_no, OLD.seat_id, OLD.player_id, OLD.machine, OLD.chips, OLD.hole, OLD.odds_deal) THEN
        RAISE EXCEPTION 'a seat of poker hand % keeps its place, its sitting, its chips, its hole and what it was shown at the deal', OLD.hand_id
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT h.status INTO hand_status FROM game.poker_hand AS h WHERE h.id = NEW.hand_id;

    IF (NEW.action, NEW.move_no, NEW.acted_at, NEW.committed) IS DISTINCT FROM (OLD.action, OLD.move_no, OLD.acted_at, OLD.committed)
       AND (OLD.action <> 0 OR hand_status <> 1) THEN
        RAISE EXCEPTION 'seat % of poker hand %: a seat moves once, while its hand is acting (status %)', OLD.seat_no, OLD.hand_id, hand_status
            USING ERRCODE = 'GAM04';
    END IF;

    IF (NEW.odds_show, NEW.odds_flop, NEW.odds_turn, NEW.odds_river) IS DISTINCT FROM (OLD.odds_show, OLD.odds_flop, OLD.odds_turn, OLD.odds_river)
       AND (hand_status <> 2 OR (OLD.odds_show, OLD.odds_flop, OLD.odds_turn, OLD.odds_river) IS DISTINCT FROM (NULL::smallint, NULL::smallint, NULL::smallint, NULL::smallint)) THEN
        RAISE EXCEPTION 'seat % of poker hand %: the chances of its showdown are written once, when it closes', OLD.seat_no, OLD.hand_id
            USING ERRCODE = 'GAM04';
    END IF;

    IF (NEW.won, NEW.rake, NEW.net, NEW.chips_after) IS DISTINCT FROM (OLD.won, OLD.rake, OLD.net, OLD.chips_after)
       AND (OLD.net IS NOT NULL OR hand_status <> 3) THEN
        RAISE EXCEPTION 'seat % of poker hand %: its result is written once, by the settlement', OLD.seat_no, OLD.hand_id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_poker_hand_seat_assert_update
    BEFORE UPDATE ON game.poker_hand_seat
    FOR EACH ROW EXECUTE FUNCTION game.poker_hand_seat_assert_update();

-- A move the client sent, by its command id: the client sends a command again - the same id - while no answer came. The command is
-- written in the transaction that applies it; found here, it is applied already and nothing more is done.
CREATE TABLE game.poker_action (
    hand_id     bigint      NOT NULL REFERENCES game.poker_hand (id),
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    command_id  text        NOT NULL,
    -- 1 all in - 2 fold.
    action      smallint    NOT NULL,
    made_at     timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (hand_id, player_id, command_id),
    CONSTRAINT ck_poker_action_command CHECK (command_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_poker_action_kind CHECK (action IN (1, 2))
);

-- ---------------------------------------------------------------------------------------------------------------------
-- The ledger: a player's table stack at these tables, owned by its identity.player id.
-- ---------------------------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.PokerSeatStack (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (69, 'poker_seat_stack', false, false);

-- ---------------------------------------------------------------------------------------------------------------------
-- Poker AOF's levels (THIET-KE section 4.3, Q3): the client's eight minAmounts, the blinds a sixteenth and an eighth of them, at
-- tables of two and of four; a rake of 2 % (Q6). The lobby lists these groups; their tables are made as players come.
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.poker_level (game_id, level, capacity, small_blind, big_blind, min_amount, rake_bp)
SELECT 426, l.level, c.capacity, l.min_amount / 16, l.min_amount / 8, l.min_amount, 200
  FROM (VALUES (1, 4000), (2, 8000), (3, 16000), (4, 32000), (5, 160000), (6, 320000), (7, 800000), (8, 1600000)) AS l(level, min_amount)
 CROSS JOIN (VALUES (2), (4)) AS c(capacity);

-- ---------------------------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED: an operator opens it (game-switch 426 open).
-- ---------------------------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (426);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (426, false, now(), 'migration V310', 'Poker AOF is brought in closed: it opens with game-switch 426 open');

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.poker_level, game.poker_table, game.poker_seat, game.poker_hand, game.poker_hand_seat, game.poker_action TO platform_app;

GRANT INSERT (game_id, level, capacity) ON game.poker_table TO platform_app;
GRANT UPDATE (status, seq, dealt, button, closed_at) ON game.poker_table TO platform_app;

GRANT INSERT (game_id, table_id, seat_no, player_id, machine, sat_at, last_seen_at) ON game.poker_seat TO platform_app;
GRANT UPDATE (bought_in, last_seen_at, sitting_out_since, leave_after_hand, auto_cash_out, left_at, left_why) ON game.poker_seat TO platform_app;

GRANT USAGE ON SEQUENCE game.poker_hand_gn TO platform_app;
GRANT INSERT (game_id, table_id, gn, rules_version, small_blind, big_blind, rake_bp, button, small_blind_seat, big_blind_seat,
              opened_at, dealt_at, acting_from, turn_seat, turn_ends_at)
    ON game.poker_hand TO platform_app;
GRANT UPDATE (status, turn_seat, turn_ends_at, closed_at, showdown, board, result_at, finish_at, confirm_at, ends_at, settled_at,
              collected, rake, steered) ON game.poker_hand TO platform_app;

GRANT INSERT (hand_id, seat_no, seat_id, player_id, machine, chips, hole, committed, odds_deal) ON game.poker_hand_seat TO platform_app;
GRANT UPDATE (action, move_no, acted_at, committed, odds_show, odds_flop, odds_turn, odds_river, won, rake, net, chips_after)
    ON game.poker_hand_seat TO platform_app;

GRANT INSERT (hand_id, player_id, command_id, action) ON game.poker_action TO platform_app;
