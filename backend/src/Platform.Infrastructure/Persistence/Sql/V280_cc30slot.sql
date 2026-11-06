-- The cc30 slot family ("mitek", docs/THIET-KE-SLOT-CC30.md §5–§6): every version's play sessions and their steps, the
-- jackpots of each (game, bet level, tier), an operator's levers, the ledger's cc30_slot_jackpot kind (67); Na Tra (421)
-- brought in CLOSED. V280: the lane's own number; it applies by its stamp.
--
-- A session has no round, no table and no driver: it IS its row, moved one step at a time by whichever host the player's
-- socket is on. Business decisions - what a step draws, pays and pops - live in C# (Games.Slots.Cc30, Games.Slots.NaTra,
-- Platform.Infrastructure.Games.Slots.Cc30). This file declares what must hold whatever the code does:
--   * a session opens with its paid spin, only while its game's switch is open                      (assert-only trigger)
--   * one open session per player and game                                                           (partial unique)
--   * a session moves one version a step, what it was opened with never changes, what it paid never shrinks, and a
--     finished one never changes                                                                      (assert-only trigger)
--   * a step is its session's version as it stands, its player's, written once and never rewritten    (assert-only trigger, grants)
--   * one step per client command of a player: a command sent again is answered from its step        (UNIQUE)
--   * a jackpot is real money, one account per (game, bet level, tier), and can never go below zero
--                                                                                    (ledger.account_kind, the CHECK there)
--   * one order for a player's next paid spin of a game waits at a time; it is consumed once          (partial unique)
-- Money never moves here: every step that moves money is one ledger transaction (reference kind 25, the session's id) that
-- writes these rows in the same database transaction.

-- ---------------------------------------------------------------------------------------------------
-- Jackpots: one per game, bet level and tier (the client keys each "<service>_<betKey>_<TYPE>", Jackpot.ts:117-120).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.cc30_slot_pool (
    -- Owns the pool's ledger account (kind 67).
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id         smallint    NOT NULL,
    -- The client's bet key: the coin's level (Games.Slots.Cc30.CoinBet.BetLevel).
    bet_level       smallint    NOT NULL,
    -- 1 MINI · 2 MINOR · 3 MAJOR · 4 GRAND (Games.Slots.Cc30.JackpotTier).
    tier            smallint    NOT NULL,
    -- What the pool is brought back to once it pays, and what it holds before its first spin.
    seed            bigint      NOT NULL,
    -- Parts of ten thousand of a paid spin's total bet that go into the pool.
    contribution_bp integer     NOT NULL,
    CONSTRAINT uq_cc30_slot_pool UNIQUE (game_id, bet_level, tier),
    CONSTRAINT ck_cc30_slot_pool_bet_level CHECK (bet_level BETWEEN 1 AND 9),
    CONSTRAINT ck_cc30_slot_pool_tier CHECK (tier BETWEEN 1 AND 4),
    CONSTRAINT ck_cc30_slot_pool_seed CHECK (seed BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_cc30_slot_pool_contribution CHECK (contribution_bp BETWEEN 0 AND 10000)
);

-- Na Tra (Q3, approved 2026-11-06): seeds of 200, 2,000, 20,000 and 200,000 coins of the bet level (IMG 4; DEFAULT_TRIAL_JACKPOT,
-- Config9929.ts:46-75), fed 0.5%, 0.2%, 0.1% and 0.2% of every paid spin - what the recorded server fed them (TDATA trialJpl).
-- Games.Slots.NaTra.NaTraGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 421, level.key, tier.code, tier.seed_coins * level.coin, tier.bp
  FROM (VALUES (1::smallint, 25::bigint), (2::smallint, 125::bigint), (3::smallint, 250::bigint), (4::smallint, 1250::bigint),
               (5::smallint, 2500::bigint), (6::smallint, 12500::bigint), (7::smallint, 25000::bigint)) AS level(key, coin)
 CROSS JOIN (VALUES (1::smallint, 200::bigint, 50), (2::smallint, 2000::bigint, 20), (3::smallint, 20000::bigint, 10),
                    (4::smallint, 200000::bigint, 20)) AS tier(code, seed_coins, bp);

-- ---------------------------------------------------------------------------------------------------
-- Play sessions: a paid spin and every step it opens (docs/HOP-DONG-SLOT-CC30.md §2.3).
-- ---------------------------------------------------------------------------------------------------

CREATE SEQUENCE game.cc30_slot_session_id_seq AS bigint;

CREATE TABLE game.cc30_slot_session (
    -- Taken from its sequence before the paid spin's transaction: the ledger reference (kind 25) and every step's key name it.
    id            bigint      PRIMARY KEY,
    -- The client's play session (id): made by the server, the same in every frame of the session.
    public_id     uuid        NOT NULL,
    game_id       smallint    NOT NULL,
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    login_id      bigint      NOT NULL REFERENCES identity.login (id),
    bet_level     smallint    NOT NULL,
    extra_level   smallint    NOT NULL,
    coin          bigint      NOT NULL,
    total_bet     bigint      NOT NULL,
    -- The client's v of the session's newest step: 1 for the paid spin, one more each step.
    version       integer     NOT NULL DEFAULT 1,
    -- 1 open · 2 finished.
    status        smallint    NOT NULL DEFAULT 1,
    -- The command the session waits for (Games.Slots.Cc30.PlayCommand: 2 fo, 3 fg, 4 mg); NULL once finished.
    next_command  smallint,
    -- The version's own record of the session between two steps, which its rules read back. Never money: what moved is in
    -- the steps' columns and the ledger.
    state         jsonb       NOT NULL,
    -- Everything the session paid into the wallet so far: wins, pops and what the house added on top.
    won           bigint      NOT NULL DEFAULT 0,
    -- 1 drawn, 2 forced by an operator, 3 the auto-lose: where the paid spin came from (Games.Slots.OutcomeSource).
    outcome_from  smallint    NOT NULL,
    -- The business day of the paid spin (Asia/Ho_Chi_Minh: Platform.Core.Time.BusinessCalendar).
    business_day  date        NOT NULL,
    opened_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    stepped_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    finished_at   timestamptz,
    CONSTRAINT uq_cc30_slot_session_public UNIQUE (public_id),
    CONSTRAINT ck_cc30_slot_session_levels CHECK (bet_level BETWEEN 1 AND 9 AND extra_level BETWEEN 1 AND 9),
    CONSTRAINT ck_cc30_slot_session_bet CHECK (coin > 0 AND total_bet >= coin AND total_bet <= 9007199254740991),
    CONSTRAINT ck_cc30_slot_session_version CHECK (version >= 1),
    CONSTRAINT ck_cc30_slot_session_status CHECK (status IN (1, 2)),
    CONSTRAINT ck_cc30_slot_session_next CHECK ((status = 1) = (next_command IS NOT NULL) AND (next_command IS NULL OR next_command IN (2, 3, 4))),
    CONSTRAINT ck_cc30_slot_session_finished CHECK ((status = 2) = (finished_at IS NOT NULL)),
    CONSTRAINT ck_cc30_slot_session_won CHECK (won BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_cc30_slot_session_outcome_from CHECK (outcome_from IN (1, 2, 3)),
    CONSTRAINT ck_cc30_slot_session_state CHECK (jsonb_typeof(state) = 'object')
);

-- A player plays one session of a game at a time: a paid spin while one waits is refused (the client resumes it on join).
CREATE UNIQUE INDEX uq_cc30_slot_session_open ON game.cc30_slot_session (player_id, game_id) WHERE status = 1;
-- The history in the game (getHistoryUserSpins) and the profile's.
CREATE INDEX ix_cc30_slot_session_player ON game.cc30_slot_session (player_id, game_id, id DESC);
CREATE INDEX ix_cc30_slot_session_login ON game.cc30_slot_session (login_id);

-- Only ever asserts (CLAUDE.md §3.3: a BEFORE trigger has no side effect). The store refuses a closed game itself, with a word
-- for the player; this is what holds whoever writes.
CREATE FUNCTION game.cc30_slot_session_opened() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.version <> 1 THEN
        RAISE EXCEPTION 'cc30 slot session %: a session opens with its paid spin, version 1', NEW.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_opened';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.game_switch AS s WHERE s.game_id = NEW.game_id AND s.open) THEN
        RAISE EXCEPTION 'game % is closed: a session of it is refused', NEW.game_id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_opened';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_cc30_slot_session_opened
    BEFORE INSERT ON game.cc30_slot_session
    FOR EACH ROW EXECUTE FUNCTION game.cc30_slot_session_opened();

CREATE FUNCTION game.cc30_slot_session_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'cc30 slot session %: a finished session never changes', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    IF (NEW.id, NEW.public_id, NEW.game_id, NEW.player_id, NEW.login_id, NEW.bet_level, NEW.extra_level, NEW.coin, NEW.total_bet,
        NEW.outcome_from, NEW.business_day, NEW.opened_at)
       IS DISTINCT FROM
       (OLD.id, OLD.public_id, OLD.game_id, OLD.player_id, OLD.login_id, OLD.bet_level, OLD.extra_level, OLD.coin, OLD.total_bet,
        OLD.outcome_from, OLD.business_day, OLD.opened_at) THEN
        RAISE EXCEPTION 'cc30 slot session %: what it was opened with never changes', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    -- Every update is one step: the client numbers them 1, 2, 3… and leaves the game on a gap (gameStateSlot.ts:682-690).
    IF NEW.version <> OLD.version + 1 THEN
        RAISE EXCEPTION 'cc30 slot session %: a session moves one version a step', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    IF NEW.won < OLD.won THEN
        RAISE EXCEPTION 'cc30 slot session %: what a session paid never shrinks', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_cc30_slot_session_guard
    BEFORE UPDATE ON game.cc30_slot_session
    FOR EACH ROW EXECUTE FUNCTION game.cc30_slot_session_guard();

-- Every step of a session, the paid spin first: what a command sent again, a glt, the history detail and the reconciliation read.
CREATE TABLE game.cc30_slot_step (
    session_id    bigint      NOT NULL REFERENCES game.cc30_slot_session (id),
    -- The client's v of this step.
    version       integer     NOT NULL,
    player_id     bigint      NOT NULL,
    -- The client's cId: a command sent again finds its step and is answered from it, never played twice.
    command_id    text        NOT NULL,
    -- Games.Slots.Cc30.PlayCommand: 1 ng (the paid spin), 2 fo, 3 fg, 4 mg.
    command       smallint    NOT NULL,
    -- The command's argument: the option of fo, the cell of mg; 0 for the others.
    argument      integer     NOT NULL DEFAULT 0,
    -- The version's own record of what the step showed (Cc30SlotStep.Shown): its frame is built from it, the first time and
    -- on a resend alike.
    shown         jsonb       NOT NULL,
    -- The step's money (docs/THIET-KE-SLOT-CC30.md §5): what the paid spin fed the pools, what the house paid into the wallet,
    -- the pool that popped and what it held, what the house added on top of it (Thưởng Thêm), and what the house put into
    -- the pools to bring them to their seeds.
    contribution  bigint      NOT NULL DEFAULT 0,
    won           bigint      NOT NULL DEFAULT 0,
    jackpot_tier  smallint,
    jackpot_won   bigint      NOT NULL DEFAULT 0,
    boost         bigint      NOT NULL DEFAULT 0,
    top_up        bigint      NOT NULL DEFAULT 0,
    created_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (session_id, version),
    CONSTRAINT uq_cc30_slot_step_command UNIQUE (player_id, command_id),
    CONSTRAINT ck_cc30_slot_step_version CHECK (version >= 1),
    CONSTRAINT ck_cc30_slot_step_command CHECK (command BETWEEN 1 AND 4 AND (version = 1) = (command = 1)),
    CONSTRAINT ck_cc30_slot_step_command_id CHECK (length(command_id) BETWEEN 1 AND 128),
    CONSTRAINT ck_cc30_slot_step_amounts CHECK (
        contribution BETWEEN 0 AND 9007199254740991 AND won BETWEEN 0 AND 9007199254740991
        AND jackpot_won BETWEEN 0 AND 9007199254740991 AND boost BETWEEN 0 AND 9007199254740991
        AND top_up BETWEEN 0 AND 9007199254740991),
    -- Only the paid spin feeds the pools (the recorded server: TDATA trialJpl moves on ng alone).
    CONSTRAINT ck_cc30_slot_step_paid_spin CHECK (version = 1 OR contribution = 0),
    -- A pop names its pool and pays what the pool held, which is never below its seed; what the house adds goes with a pop.
    CONSTRAINT ck_cc30_slot_step_pop CHECK (
        (jackpot_tier IS NULL) = (jackpot_won = 0) AND (jackpot_tier IS NULL OR jackpot_tier BETWEEN 1 AND 4)
        AND (boost = 0 OR jackpot_tier IS NOT NULL)),
    CONSTRAINT ck_cc30_slot_step_shown CHECK (jsonb_typeof(shown) = 'object')
);

CREATE FUNCTION game.cc30_slot_step_assert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    -- Written after its session moved to it, in the same transaction: the steps of a session are 1…v, each once (the key).
    IF NOT EXISTS (SELECT 1
                     FROM game.cc30_slot_session AS s
                    WHERE s.id = NEW.session_id AND s.version = NEW.version AND s.player_id = NEW.player_id) THEN
        RAISE EXCEPTION 'cc30 slot step %/%: a step is its session''s version as it stands, and its player''s', NEW.session_id, NEW.version
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_step_assert';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_cc30_slot_step_assert
    BEFORE INSERT ON game.cc30_slot_step
    FOR EACH ROW EXECUTE FUNCTION game.cc30_slot_step_assert();

CREATE INDEX ix_cc30_slot_step_created ON game.cc30_slot_step (created_at);
-- A game's jackpot history in the game (jackpothistory/slot): its pops, newest first - a few rows among all the steps.
CREATE INDEX ix_cc30_slot_step_pop ON game.cc30_slot_step (created_at DESC) WHERE jackpot_tier IS NOT NULL;

-- ---------------------------------------------------------------------------------------------------
-- An operator's levers (docs/TINH-NANG-CHO-PHEP.md; docs/THIET-KE-SLOT-CC30.md §9): written by the admin host, read in the
-- paid spin's transaction.
-- ---------------------------------------------------------------------------------------------------

-- A game's auto-lose: parts of ten thousand of its paid spins that draw until they pay nothing and open nothing. No row: none.
CREATE TABLE game.cc30_slot_lever (
    game_id         smallint    PRIMARY KEY,
    auto_lose_bp    integer     NOT NULL DEFAULT 0,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text        NOT NULL,
    CONSTRAINT ck_cc30_slot_lever_auto_lose CHECK (auto_lose_bp BETWEEN 0 AND 10000)
);

-- An order for a player's next paid spin of a game (Games.Slots.Cc30.Cc30SlotOrder): the version reads its kind.
CREATE TABLE game.cc30_slot_force (
    id                 bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id            smallint    NOT NULL,
    player_id          bigint      NOT NULL REFERENCES identity.player (id),
    -- The version's kind of order (Games.Slots.NaTra.NaTraOrders for 421), and the jackpot a kind names.
    kind               smallint    NOT NULL,
    tier               smallint,
    -- 1 waiting · 2 applied · 3 cancelled.
    status             smallint    NOT NULL DEFAULT 1,
    created_at         timestamptz NOT NULL DEFAULT clock_timestamp(),
    created_by         text        NOT NULL,
    -- No foreign key, so that the compaction may take the session: an applied order goes with it (V281); who placed it stays in audit.event.
    applied_session_id bigint,
    applied_at         timestamptz,
    CONSTRAINT ck_cc30_slot_force_kind CHECK (kind BETWEEN 1 AND 99),
    CONSTRAINT ck_cc30_slot_force_tier CHECK (tier IS NULL OR tier BETWEEN 1 AND 4),
    CONSTRAINT ck_cc30_slot_force_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_cc30_slot_force_applied CHECK ((status = 2) = (applied_session_id IS NOT NULL) AND (status = 2) = (applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_cc30_slot_force_waiting ON game.cc30_slot_force (game_id, player_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a jackpot's account, owned by its game.cc30_slot_pool id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.Cc30SlotJackpot (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (67, 'cc30_slot_jackpot', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The switch, CLOSED: an operator opens it (game-switch 421 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (421, false, now(), 'migration V280', 'Na Tra is brought in closed: it opens with game-switch 421 open');

-- Served by each player's own session, as Trên Dưới (V180): the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (421);

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: a session moves forward, a step is added and never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT USAGE ON SEQUENCE game.cc30_slot_session_id_seq TO platform_app;
GRANT SELECT ON game.cc30_slot_pool, game.cc30_slot_session, game.cc30_slot_step, game.cc30_slot_lever, game.cc30_slot_force TO platform_app;

GRANT INSERT (id, public_id, game_id, player_id, login_id, bet_level, extra_level, coin, total_bet, version, status, next_command,
              state, won, outcome_from, business_day, finished_at) ON game.cc30_slot_session TO platform_app;
GRANT UPDATE (version, status, next_command, state, won, stepped_at, finished_at) ON game.cc30_slot_session TO platform_app;

GRANT INSERT (session_id, version, player_id, command_id, command, argument, shown, contribution, won, jackpot_tier, jackpot_won,
              boost, top_up) ON game.cc30_slot_step TO platform_app;

-- Consumed by the paid spin that applies it, in its transaction.
GRANT UPDATE (status, applied_session_id, applied_at) ON game.cc30_slot_force TO platform_app;
