-- The mini slot family (docs/THIET-KE-MINI-SLOT.md §5): Mini Poker (199), Kim Cuong (202), Dragon Ball (219). V170: the
-- lane's own number; it applies after V098 by its stamp.
--
-- No rounds and no driver: a spin is ONE ledger transaction, whole or not at all, and writes its row in that transaction
-- (PostgresLedger.PostWithinLockedAsync). Business decisions - what a spin costs, draws and pays - live in C# (Games.Slots,
-- Platform.Infrastructure.Games.Slots). This file declares what must hold whatever the code does:
--   * a spin is written only while its game's switch is open                                        (assert-only trigger)
--   * a spin is one row per request, and is never rewritten: the runtime role can only insert it        (UNIQUE, grants)
--   * a jackpot is real money, one account per game and stake, and can never go below zero
--                                                                                    (ledger.account_kind, the CHECK there)
--   * a spin's symbols are as many as its version shows; its amounts add up            (CHECK)
--   * one order for a player's next spin of a game waits at a time; it is consumed once                 (partial unique)
-- Money never moves here.

-- ---------------------------------------------------------------------------------------------------
-- Jackpots: one per game and stake (the client shows one for each, Js[{J,aid,b}], MiniPokerGameView.ts:333).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.slot_pool (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id         smallint    NOT NULL,
    -- The client's stake: chip_values, MiniPokerGameView.ts:53.
    stake           bigint      NOT NULL,
    -- What the pool is brought back to once it pays, and what it shows before its first spin.
    seed            bigint      NOT NULL,
    -- Parts of ten thousand of a spin's total bet that go into the pool.
    contribution_bp integer     NOT NULL,
    CONSTRAINT uq_slot_pool UNIQUE (game_id, stake),
    CONSTRAINT ck_slot_pool_stake CHECK (stake > 0),
    CONSTRAINT ck_slot_pool_seed CHECK (seed > 0),
    CONSTRAINT ck_slot_pool_contribution CHECK (contribution_bp BETWEEN 1 AND 10000)
);

-- Approved 2026-11-01 (Q2): a seed of 5,000 stakes, 1% of what is bet, no ceiling.
INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT game.id, stake.value, 5000 * stake.value, 100
  FROM (VALUES (199::smallint), (202::smallint), (219::smallint)) AS game(id)
 CROSS JOIN (VALUES (100::bigint), (1000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Spins
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.slot_spin (
    -- Taken from its sequence before the transaction: it is the ledger reference's id, stated up front.
    id              bigint      PRIMARY KEY,
    -- The server's own, one per command: the ledger's idempotency key is made from it.
    request_id      uuid        NOT NULL,
    game_id         smallint    NOT NULL,
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    login_id        bigint      NOT NULL REFERENCES identity.login (id),
    pool_id         bigint      NOT NULL REFERENCES game.slot_pool (id),
    stake           bigint      NOT NULL,
    lines           smallint[]  NOT NULL,
    total_bet       bigint      NOT NULL,
    -- As the client lays them: sbs (docs/HOP-DONG-MINI-SLOT.md §4).
    symbols         smallint[]  NOT NULL,
    paid_lines      smallint[]  NOT NULL,
    -- What the spin put in the pool, what the house topped the pool up with, what the lines paid, what the pool paid.
    contribution    bigint      NOT NULL,
    top_up          bigint      NOT NULL,
    won             bigint      NOT NULL,
    jackpot_won     bigint      NOT NULL,
    -- 1 drawn, 2 forced by an operator, 3 the auto-lose (Games.Slots.OutcomeSource).
    outcome_from    smallint    NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT uq_slot_spin_request UNIQUE (request_id),
    CONSTRAINT ck_slot_spin_stake CHECK (stake > 0 AND total_bet >= stake),
    CONSTRAINT ck_slot_spin_lines CHECK (array_ndims(lines) = 1 AND cardinality(lines) BETWEEN 1 AND 27),
    CONSTRAINT ck_slot_spin_symbols CHECK (array_ndims(symbols) = 1 AND cardinality(symbols) IN (5, 9, 15)),
    CONSTRAINT ck_slot_spin_amounts CHECK (contribution BETWEEN 1 AND total_bet AND top_up >= 0 AND won >= 0 AND jackpot_won >= 0),
    CONSTRAINT ck_slot_spin_outcome_from CHECK (outcome_from IN (1, 2, 3))
);

CREATE SEQUENCE game.slot_spin_id_seq AS bigint OWNED BY game.slot_spin.id;

-- The history popup (fetchSlotMachineHistory) and the ranking (fetchTopSlotMachine).
CREATE INDEX ix_slot_spin_player ON game.slot_spin (player_id, game_id, id DESC);
CREATE INDEX ix_slot_spin_top ON game.slot_spin (game_id, (won + jackpot_won) DESC, id DESC) WHERE won + jackpot_won > 0;
CREATE INDEX ix_slot_spin_login ON game.slot_spin (login_id);

-- Only ever asserts (CLAUDE.md §3.3: a BEFORE trigger has no side effect). The store refuses a closed game itself, with a
-- word for the player; this is what holds whoever writes.
CREATE FUNCTION game.slot_spin_assert_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.game_switch AS s WHERE s.game_id = NEW.game_id AND s.open) THEN
        RAISE EXCEPTION 'game % is closed: a spin of it is refused', NEW.game_id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'slot_spin_while_open';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_slot_spin_assert_open
    BEFORE INSERT ON game.slot_spin
    FOR EACH ROW EXECUTE FUNCTION game.slot_spin_assert_open();

-- ---------------------------------------------------------------------------------------------------
-- An operator's levers (docs/TINH-NANG-CHO-PHEP.md): written by the admin host, read in the spin's transaction.
-- ---------------------------------------------------------------------------------------------------

-- A game's auto-lose: parts of ten thousand of its spins that draw until they pay nothing. No row: none.
CREATE TABLE game.slot_lever (
    game_id         smallint    PRIMARY KEY,
    auto_lose_bp    integer     NOT NULL DEFAULT 0,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text        NOT NULL,
    CONSTRAINT ck_slot_lever_auto_lose CHECK (auto_lose_bp BETWEEN 0 AND 10000)
);

-- An order for a player's next spin of a game: symbols to lay, or NULL to pop the jackpot.
CREATE TABLE game.slot_force (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id         smallint    NOT NULL,
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    symbols         smallint[],
    -- 1 waiting · 2 applied · 3 cancelled.
    status          smallint    NOT NULL DEFAULT 1,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    created_by      text        NOT NULL,
    -- No foreign key: a spin goes with the compaction (V171), the record of the order stays.
    applied_spin_id bigint,
    applied_at      timestamptz,
    CONSTRAINT ck_slot_force_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_slot_force_applied CHECK ((status = 2) = (applied_spin_id IS NOT NULL) AND (status = 2) = (applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_slot_force_waiting ON game.slot_force (game_id, player_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a jackpot's account, owned by its game.slot_pool id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.SlotJackpot (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (28, 'slot_jackpot', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The switches, CLOSED: an operator opens each game (game-switch <gid> open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (199, false, now(), 'migration V170', 'Mini Poker is brought in closed: it opens with game-switch 199 open'),
       (202, false, now(), 'migration V170', 'Kim Cuong is brought in closed: it opens with game-switch 202 open'),
       (219, false, now(), 'migration V170', 'Dragon Ball is brought in closed: it opens with game-switch 219 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: a spin is added and never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.slot_pool, game.slot_spin, game.slot_lever, game.slot_force TO platform_app;
GRANT USAGE ON SEQUENCE game.slot_spin_id_seq TO platform_app;
GRANT INSERT (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols, paid_lines,
              contribution, top_up, won, jackpot_won, outcome_from) ON game.slot_spin TO platform_app;

-- Consumed by the spin that applies it, in its transaction.
GRANT UPDATE (status, applied_spin_id, applied_at) ON game.slot_force TO platform_app;
