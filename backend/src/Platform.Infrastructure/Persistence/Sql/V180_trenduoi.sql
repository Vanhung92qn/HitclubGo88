-- Trên Dưới / Cao Thấp (gid 206, bundle slot_trenduoi): one player's sessions, their steps and the five jackpots' settings,
-- the escrow kind of a session and the switch — inserted CLOSED (docs/THIET-KE-TREN-DUOI.md §4, approved 2026-11-01).
-- V180: the lane's own number; it applies after every number already on main by its stamp.
--
-- A session has no round, no table and no driver: it IS its row. Everything a host would otherwise hold is here — the card
-- showing, the NEXT card, the guess the game makes when the time runs out, the deadline — so a dropped socket or a restarted
-- host loses nothing, and a guess tried again finds the same card. Business decisions live in C# (Games.TrenDuoi,
-- Platform.Infrastructure.Games.TrenDuoi). This file declares what must hold whatever the code does:
--   * one open session per player                                                               (partial unique)
--   * a session moves only 1 → 2 (stopped) or 1 → 3 (lost), and an ended one never changes      (assert-only trigger)
--   * 🔴 the next card and the game's guess change only with the step that reveals the next one (assert-only trigger)
--   * the card showing, the credit, the aces and the deadline change only with a step, or a session's end (assert-only trigger)
--   * a step's card is the card stored for it, unless an admin's lever steered it and it says so          (CHECK)
--   * every card is one of the 52; every stake one of the client's five chips; a lost session holds nothing  (CHECK)
-- Money never moves here: a session's bet, every guess that changes the credit, its loss and its stop are ledger transactions
-- that write these rows in the same database transaction. The ledger's non-negative balance keeps a session's escrow honest.

CREATE SEQUENCE game.trenduoi_session_id_seq AS bigint;

CREATE TABLE game.trenduoi_session (
    -- The client's sid. Taken from the sequence BEFORE the bet's transaction: the transaction's key and reference name it.
    id            bigint      PRIMARY KEY,
    game_id       smallint    NOT NULL,
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    login_id      bigint      NOT NULL,
    stake         bigint      NOT NULL,
    -- 1 open · 2 stopped (the credit was paid) · 3 lost.
    status        smallint    NOT NULL DEFAULT 1,
    -- Guesses made so far; the first card is step 0.
    step          integer     NOT NULL DEFAULT 0,
    -- crd: what the player holds now. While open, exactly the balance of the session's escrow; once stopped, what was paid.
    credit        bigint      NOT NULL,
    current_card  smallint    NOT NULL,
    -- 🔴 Drawn when current_card was revealed, and never on the wire before it replaces it (CLAUDE.md rule 17).
    next_card     smallint    NOT NULL,
    -- The guess the game makes if the time runs out: -1 down, 1 up, drawn with next_card.
    auto_dir      smallint    NOT NULL,
    aces          smallint    NOT NULL,
    -- What the third ace paid; null until then. Paid once a session.
    jackpot_won   bigint,
    -- The socket that was last shown this session: only it may guess or stop, for a guess names no step on the wire.
    watch_token   uuid        NOT NULL,
    last_step_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    deadline_at   timestamptz NOT NULL,
    -- The business day the session began on (Asia/Ho_Chi_Minh: Platform.Core.Time.BusinessCalendar).
    business_day  date        NOT NULL,
    started_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    ended_at      timestamptz,
    CONSTRAINT ck_trenduoi_session_game CHECK (game_id = 206),
    CONSTRAINT ck_trenduoi_session_stake CHECK (stake IN (1000, 10000, 50000, 100000, 500000)),
    CONSTRAINT ck_trenduoi_session_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_trenduoi_session_step CHECK (step >= 0),
    CONSTRAINT ck_trenduoi_session_credit CHECK (credit BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_trenduoi_session_cards CHECK (current_card BETWEEN 0 AND 51 AND next_card BETWEEN 0 AND 51),
    CONSTRAINT ck_trenduoi_session_auto CHECK (auto_dir IN (-1, 1)),
    CONSTRAINT ck_trenduoi_session_aces CHECK (aces >= 0),
    CONSTRAINT ck_trenduoi_session_jackpot CHECK (jackpot_won IS NULL OR jackpot_won > 0),
    CONSTRAINT ck_trenduoi_session_ended CHECK ((ended_at IS NULL) = (status = 1)),
    CONSTRAINT ck_trenduoi_session_lost CHECK (status <> 3 OR credit = 0)
);

CREATE UNIQUE INDEX uq_trenduoi_session_open ON game.trenduoi_session (player_id) WHERE status = 1;
CREATE INDEX ix_trenduoi_session_due ON game.trenduoi_session (deadline_at) WHERE status = 1;
CREATE INDEX ix_trenduoi_session_board ON game.trenduoi_session (credit DESC, id DESC) WHERE status = 2;
CREATE INDEX ix_trenduoi_session_player ON game.trenduoi_session (player_id, id DESC);

CREATE FUNCTION game.trenduoi_session_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'trenduoi session %: an ended session never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.login_id, NEW.stake, NEW.business_day, NEW.started_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.login_id, OLD.stake, OLD.business_day, OLD.started_at) THEN
        RAISE EXCEPTION 'trenduoi session %: what it was opened with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
    END IF;

    IF NEW.step NOT IN (OLD.step, OLD.step + 1) THEN
        RAISE EXCEPTION 'trenduoi session %: a step moves by one', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
    END IF;

    IF NEW.step = OLD.step THEN
        -- No step: at most the socket that holds it, or a stop. Above all the next card stays: a guess tried again finds it.
        IF (NEW.next_card, NEW.auto_dir, NEW.current_card, NEW.credit, NEW.aces, NEW.jackpot_won, NEW.deadline_at, NEW.last_step_at)
           IS DISTINCT FROM (OLD.next_card, OLD.auto_dir, OLD.current_card, OLD.credit, OLD.aces, OLD.jackpot_won, OLD.deadline_at, OLD.last_step_at) THEN
            RAISE EXCEPTION 'trenduoi session %: its cards, credit and deadline change only with a step', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;

        IF NEW.status NOT IN (1, 2) THEN
            RAISE EXCEPTION 'trenduoi session %: a session is lost only by a step', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;
    ELSE
        -- A step: the next card becomes the card showing (a lever's card, when steered: the step's row says so).
        IF NEW.status NOT IN (1, 3) THEN
            RAISE EXCEPTION 'trenduoi session %: a step leaves a session open or lost', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;

        IF OLD.jackpot_won IS NOT NULL AND NEW.jackpot_won IS DISTINCT FROM OLD.jackpot_won THEN
            RAISE EXCEPTION 'trenduoi session %: the jackpot pays once a session', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_trenduoi_session_guard
    BEFORE UPDATE ON game.trenduoi_session
    FOR EACH ROW EXECUTE FUNCTION game.trenduoi_session_guard();

-- Every card a session showed, the first one included: what a session sent again shows, what the player's history lists.
CREATE TABLE game.trenduoi_step (
    session_id    bigint      NOT NULL REFERENCES game.trenduoi_session (id),
    step          integer     NOT NULL,
    -- udr: -1 down, 1 up; 0 for the first card, which no guess revealed.
    direction     smallint    NOT NULL,
    -- The card stored for this step before the guess was made.
    drawn_card    smallint    NOT NULL,
    -- The card shown: the stored one, unless a lever steered it.
    card          smallint    NOT NULL,
    steered       boolean     NOT NULL DEFAULT false,
    -- The game made this guess: the time had run out.
    auto          boolean     NOT NULL DEFAULT false,
    -- What this step's third ace paid; null on every other step.
    jackpot       bigint,
    credit_before bigint      NOT NULL,
    credit_after  bigint      NOT NULL,
    at            timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (session_id, step),
    CONSTRAINT ck_trenduoi_step_step CHECK (step >= 0),
    CONSTRAINT ck_trenduoi_step_direction CHECK ((step = 0 AND direction = 0) OR (step > 0 AND direction IN (-1, 1))),
    CONSTRAINT ck_trenduoi_step_cards CHECK (drawn_card BETWEEN 0 AND 51 AND card BETWEEN 0 AND 51),
    -- 🔴 A card stored before the guess is the card shown after it. Only a lever changes that, and leaves its mark.
    CONSTRAINT ck_trenduoi_step_card_is_the_stored_one CHECK (steered OR card = drawn_card),
    CONSTRAINT ck_trenduoi_step_first_is_not_steered CHECK (step > 0 OR NOT (steered OR auto)),
    CONSTRAINT ck_trenduoi_step_credit CHECK (credit_before BETWEEN 0 AND 9007199254740991 AND credit_after BETWEEN 0 AND 9007199254740991)
);

-- The five jackpots' numbers (Q4, approved 2026-11-01): what each is seeded with, and what a session adds, in ten-thousandths
-- of its stake. The money is the balance of a jackpot_real account (kind 40), owner 206000000000 + stake; never here.
CREATE TABLE game.trenduoi_jackpot (
    stake         bigint   PRIMARY KEY,
    seed          bigint   NOT NULL,
    contribute_bp integer  NOT NULL,
    CONSTRAINT ck_trenduoi_jackpot_stake CHECK (stake IN (1000, 10000, 50000, 100000, 500000)),
    CONSTRAINT ck_trenduoi_jackpot_seed CHECK (seed > 0 AND seed <= 9007199254740991),
    CONSTRAINT ck_trenduoi_jackpot_contribute CHECK (contribute_bp BETWEEN 0 AND 10000)
);

INSERT INTO game.trenduoi_jackpot (stake, seed, contribute_bp) VALUES
    (1000, 20000, 100),
    (10000, 200000, 100),
    (50000, 1000000, 100),
    (100000, 2000000, 100),
    (500000, 10000000, 100);

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a session's escrow. Owned by its game.trenduoi_session.id.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (29, 'tren_duoi_session_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The switch, CLOSED: an operator opens it (game-switch 206 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (206, false, now(), 'migration V180', 'Tren Duoi is brought in closed: it opens with game-switch 206 open');

-- What says a game is served by each player's own session, for the deploy's game probe: such a game has no driver and no
-- round to judge, and what a game LACKS cannot say so (deploy/scripts/game-probe.sh). Read by the owner, as game.card_game is.
CREATE TABLE game.session_game (
    game_id smallint PRIMARY KEY
);

INSERT INTO game.session_game (game_id) VALUES (206);

GRANT SELECT ON game.session_game TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT USAGE ON SEQUENCE game.trenduoi_session_id_seq TO platform_app;
GRANT SELECT ON game.trenduoi_session, game.trenduoi_step, game.trenduoi_jackpot, game.session_game TO platform_app;

GRANT INSERT (id, game_id, player_id, login_id, stake, credit, current_card, next_card, auto_dir, aces, watch_token,
              deadline_at, business_day) ON game.trenduoi_session TO platform_app;
GRANT UPDATE (status, step, credit, current_card, next_card, auto_dir, aces, jackpot_won, watch_token, last_step_at,
              deadline_at, ended_at) ON game.trenduoi_session TO platform_app;

GRANT INSERT (session_id, step, direction, drawn_card, card, steered, auto, jackpot, credit_before, credit_after) ON game.trenduoi_step TO platform_app;
