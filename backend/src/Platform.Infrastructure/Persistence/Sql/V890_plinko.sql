-- Plinko (608), the Hitclub and Go88 vgs_270 (docs/cong/go88/HOP-DONG-PLINKO.md). V890: the lane's own number; it applies
-- after the stamps before it by its EF stamp, 20261228090000.
--
-- No rounds and no driver: a spin is ONE ledger transaction, whole or not at all, and writes its row in that transaction
-- (PostgresLedger.PostWithinLockedAsync). Everything a spin decides - where its balls fall, whether its Spin Bonus bar earns
-- the lucky wheel, what the mini game gives - lives in C# (Games.Plinko, Platform.Infrastructure.Games.Plinko). This file
-- declares what must hold whatever the code does:
--   * a spin is written only while its game's switch is open                                        (assert-only trigger)
--   * a spin is one row per request, and is never rewritten: the runtime role can only insert it        (UNIQUE, grants)
--   * a jackpot is real money, one account per bet level, and can never go below zero
--                                                                                    (ledger.account_kind, the CHECK there)
--   * a spin's bins are as many as its balls, and its amounts add up                                              (CHECK)
--   * a "Thử Vận May" is tried once per request, however often the button is pressed          (UNIQUE on the try's request)
--   * one order for a player's next spin of a game waits at a time; it is consumed once             (partial unique)
-- Money never moves here.

-- ---------------------------------------------------------------------------------------------------
-- Jackpots: one per bet level, as the client shows one for each (Js[{b,J}], PlinkoController.ts:732-745).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.plinko_pool (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id         smallint    NOT NULL,
    -- What one ball is bet: lsBetLevel, PlinkoController.ts:96.
    stake           bigint      NOT NULL,
    -- What the pool is brought back to once it pays, and what it shows before its first spin.
    seed            bigint      NOT NULL,
    -- Parts of ten thousand of a spin's total bet that go into the pool. A mini game's free balls bet nothing and put in nothing.
    contribution_bp integer     NOT NULL,
    CONSTRAINT uq_plinko_pool UNIQUE (game_id, stake),
    CONSTRAINT ck_plinko_pool_stake CHECK (stake > 0),
    CONSTRAINT ck_plinko_pool_seed CHECK (seed > 0),
    CONSTRAINT ck_plinko_pool_contribution CHECK (contribution_bp BETWEEN 1 AND 10000)
);

-- A seed of 5,000 balls at the level, 1% of what is bet, no ceiling (PlinkoGame.JackpotSeedStakes, JackpotContributionBp).
INSERT INTO game.plinko_pool (game_id, stake, seed, contribution_bp)
SELECT 608::smallint, stake.value, 5000 * stake.value, 100
  FROM (VALUES (100::bigint), (500::bigint), (1000::bigint), (5000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Spins. A row is either a paid spin (kind 1) or the mini game a won "Thử Vận May" opened (kind 2),
-- which bets nothing: both pay out of the same transaction shape and share one ledger reference kind.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.plinko_spin (
    -- Taken from its sequence before the transaction: it is the ledger reference's id, stated up front.
    id              bigint      PRIMARY KEY,
    -- The server's own, one per command: the ledger's idempotency key is made from it.
    request_id      uuid        NOT NULL,
    -- 1 a paid spin, 2 the mini game a won "Thử Vận May" opened.
    kind            smallint    NOT NULL,
    game_id         smallint    NOT NULL,
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    login_id        bigint      NOT NULL REFERENCES identity.login (id),
    pool_id         bigint      NOT NULL REFERENCES game.plinko_pool (id),
    stake           bigint      NOT NULL,
    balls           smallint    NOT NULL,
    total_bet       bigint      NOT NULL,
    -- Where each ball fell, as steps out from the middle bin (0-7). The wire names a bin by its multiplier, never its number.
    steps           smallint[]  NOT NULL,
    -- The lucky wheel the Spin Bonus bar earned, in parts of ten thousand; 0 is the BONUS slice, NULL no wheel.
    wheel_bp        integer,
    -- The mini game, whole, as Games.Plinko drew it: its rounds, their levels, each level's bins and wheel. NULL for none.
    mini            jsonb,
    -- What the bins paid, what the lucky wheel paid, what the mini game paid (its jackpot apart).
    bins_won        bigint      NOT NULL,
    wheel_won       bigint      NOT NULL,
    mini_won        bigint      NOT NULL,
    -- What the spin put in the pool, what the house topped the pool up with, what the pool paid.
    contribution    bigint      NOT NULL,
    top_up          bigint      NOT NULL,
    jackpot_won     bigint      NOT NULL,
    -- What each of its balls added to this player's "Thử Vận May" meter at this bet level: 0, or a bonus peg's points.
    -- Per ball, because the client picks a ball's path by whether it carries points (PlinkoController.ts:481-500).
    meter_points    smallint[]  NOT NULL,
    -- 1 drawn, 2 laid by an operator, 3 the auto-lose (Games.Plinko.OutcomeSource).
    outcome_from    smallint    NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT uq_plinko_spin_request UNIQUE (request_id),
    CONSTRAINT ck_plinko_spin_kind CHECK (kind IN (1, 2)),
    CONSTRAINT ck_plinko_spin_stake CHECK (stake > 0),
    -- A paid spin drops 10, 30 or 60 balls and bets its level on each; the mini game of a won try bets nothing and drops none.
    CONSTRAINT ck_plinko_spin_balls CHECK ((kind = 1) = (balls > 0) AND balls BETWEEN 0 AND 60),
    CONSTRAINT ck_plinko_spin_total_bet CHECK (total_bet = stake * balls),
    CONSTRAINT ck_plinko_spin_steps CHECK (cardinality(steps) = balls AND (balls = 0 OR array_ndims(steps) = 1)),
    -- A wheel only on a paid spin, and only one the client can stop on: 0 (BONUS) or a rate it has an animation for.
    CONSTRAINT ck_plinko_spin_wheel CHECK (wheel_bp IS NULL
                                           OR (kind = 1 AND wheel_bp IN (0, 5000, 10000, 20000, 50000, 100000, 200000, 1000000))),
    -- Either the spin opened a mini game, or it is a paid spin that opened none and so paid no mini game money.
    CONSTRAINT ck_plinko_spin_mini CHECK (mini IS NOT NULL OR (kind = 1 AND mini_won = 0 AND jackpot_won = 0)),
    CONSTRAINT ck_plinko_spin_amounts CHECK (bins_won >= 0 AND wheel_won >= 0 AND mini_won >= 0
                                             AND contribution BETWEEN 0 AND total_bet AND top_up >= 0 AND jackpot_won >= 0
                                             AND (kind = 1) = (contribution > 0)),
    CONSTRAINT ck_plinko_spin_meter CHECK (cardinality(meter_points) = balls AND (balls = 0 OR array_ndims(meter_points) = 1)),
    CONSTRAINT ck_plinko_spin_outcome_from CHECK (outcome_from IN (1, 2, 3))
);

CREATE SEQUENCE game.plinko_spin_id_seq AS bigint OWNED BY game.plinko_spin.id;

-- The bet history popup and the day's ranking.
CREATE INDEX ix_plinko_spin_player ON game.plinko_spin (player_id, game_id, id DESC);
CREATE INDEX ix_plinko_spin_login ON game.plinko_spin (login_id);
-- The jackpot history (jackpot_history_url?game_id=270, T074/SlotLSHView.ts:43).
CREATE INDEX ix_plinko_spin_pops ON game.plinko_spin (game_id, id DESC) WHERE jackpot_won > 0;

-- Only ever asserts (CLAUDE.md §3.3: a BEFORE trigger has no side effect). The store refuses a closed game itself, with a
-- word for the player; this is what holds whoever writes.
CREATE FUNCTION game.plinko_spin_assert_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.game_switch AS s WHERE s.game_id = NEW.game_id AND s.open) THEN
        RAISE EXCEPTION 'game % is closed: a spin of it is refused', NEW.game_id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'plinko_spin_while_open';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_plinko_spin_assert_open
    BEFORE INSERT ON game.plinko_spin
    FOR EACH ROW EXECUTE FUNCTION game.plinko_spin_assert_open();

-- ---------------------------------------------------------------------------------------------------
-- The "Thử Vận May" meter: points a player holds at each bet level, and the tries that spend them.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.plinko_meter (
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    game_id         smallint    NOT NULL,
    stake           bigint      NOT NULL,
    points          integer     NOT NULL DEFAULT 0,
    updated_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT pk_plinko_meter PRIMARY KEY (player_id, game_id, stake),
    CONSTRAINT ck_plinko_meter_points CHECK (points >= 0)
);

-- Every press of the button, won or lost: what makes a second press of the SAME request change nothing. A lost try moves no
-- money and so has no ledger key of its own; this row is its key.
CREATE TABLE game.plinko_try (
    request_id      uuid        PRIMARY KEY,
    game_id         smallint    NOT NULL,
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    login_id        bigint      NOT NULL REFERENCES identity.login (id),
    stake           bigint      NOT NULL,
    -- The meter the try was taken at, and what it was out of: the chance it won.
    spent_points    integer     NOT NULL,
    total_points    integer     NOT NULL,
    won             boolean     NOT NULL,
    -- The mini game row a won try opened; NULL when it lost. No foreign key: a spin goes with the ledger compaction, the
    -- record of the try stays.
    spin_id         bigint,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_plinko_try_points CHECK (spent_points BETWEEN 0 AND total_points AND total_points > 0),
    CONSTRAINT ck_plinko_try_spin CHECK (won = (spin_id IS NOT NULL))
);

CREATE INDEX ix_plinko_try_player ON game.plinko_try (player_id, game_id, created_at DESC);

-- ---------------------------------------------------------------------------------------------------
-- An operator's levers (docs/TINH-NANG-CHO-PHEP.md): written by the admin host, read in the spin's transaction.
-- ---------------------------------------------------------------------------------------------------

-- A game's auto-lose: parts of ten thousand of its spins whose balls are drawn only from the losing bins. No row: none.
CREATE TABLE game.plinko_lever (
    game_id         smallint    PRIMARY KEY,
    auto_lose_bp    integer     NOT NULL DEFAULT 0,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text        NOT NULL,
    CONSTRAINT ck_plinko_lever_auto_lose CHECK (auto_lose_bp BETWEEN 0 AND 10000)
);

-- An order for a player's next spin of a game: where every ball of it falls, as steps out from the middle bin.
CREATE TABLE game.plinko_force (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id         smallint    NOT NULL,
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    steps           smallint[]  NOT NULL,
    -- 1 waiting · 2 applied · 3 cancelled.
    status          smallint    NOT NULL DEFAULT 1,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    created_by      text        NOT NULL,
    -- No foreign key: a spin goes with the compaction, the record of the order stays.
    applied_spin_id bigint,
    applied_at      timestamptz,
    CONSTRAINT ck_plinko_force_steps CHECK (array_ndims(steps) = 1 AND cardinality(steps) BETWEEN 1 AND 60),
    CONSTRAINT ck_plinko_force_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_plinko_force_applied CHECK ((status = 2) = (applied_spin_id IS NOT NULL) AND (status = 2) = (applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_plinko_force_waiting ON game.plinko_force (game_id, player_id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a jackpot's account, owned by its game.plinko_pool id.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.PlinkoJackpot (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (80, 'plinko_jackpot', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The switch, CLOSED: an operator opens the game (game-switch 608 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (608, false, now(), 'migration V890', 'Plinko is brought in closed: it opens with game-switch 608 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: a spin and a try are added and never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.plinko_pool, game.plinko_spin, game.plinko_meter, game.plinko_try, game.plinko_lever, game.plinko_force TO platform_app;
GRANT USAGE ON SEQUENCE game.plinko_spin_id_seq TO platform_app;
GRANT INSERT (id, request_id, kind, game_id, player_id, login_id, pool_id, stake, balls, total_bet, steps, wheel_bp, mini,
              bins_won, wheel_won, mini_won, contribution, top_up, jackpot_won, meter_points, outcome_from) ON game.plinko_spin TO platform_app;
GRANT INSERT (request_id, game_id, player_id, login_id, stake, spent_points, total_points, won, spin_id) ON game.plinko_try TO platform_app;

-- The meter is the player's own running total: added to by their spins, wiped by their tries.
GRANT INSERT (player_id, game_id, stake, points) ON game.plinko_meter TO platform_app;
GRANT UPDATE (points, updated_at) ON game.plinko_meter TO platform_app;

-- Consumed by the spin that applies it, in its transaction.
GRANT UPDATE (status, applied_spin_id, applied_at) ON game.plinko_force TO platform_app;
