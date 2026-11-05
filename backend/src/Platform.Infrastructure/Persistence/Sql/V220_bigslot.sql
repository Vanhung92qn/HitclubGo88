-- The big slots (docs/THIET-KE-SLOT-LON.md §6): new versions of the mini slot family (V170). V220: the lane's own number; it
-- applies after every migration of 2026-11-05 by its stamp (20261106010000).
--
-- Than Tai (204) first: its jackpots and its switch, CLOSED. The family gains what the big slots spin with: free spins, a
-- right the server keeps per player, game and stake and spends on plain spins; a spin's row telling whether it was free, what
-- its bonus round drew and paid, and the free spins it left; and X2, a win gambled pick by pick, its money on an escrow that
-- always holds the credit (ledger kind 62, reference 19). Business decisions live in C# (Games.Slots,
-- Platform.Infrastructure.Games.Slots). This file declares what must hold whatever the code does:
--   * a spin's bonus round is all there or not at all; its amounts are never below zero                          (CHECK)
--   * a player's free spins at a stake move only with a spin, never below zero; their lines change only once
--     they are spent                                                                        (CHECK, assert-only trigger)
--   * a gamble plays, then is collected or lost, once; one plays at a time per player and game; each pick is a
--     row of its own                                                         (partial unique, assert-only trigger, keys)
--   * an escrow is real money and can never go below zero                       (ledger.account_kind, the CHECK there)
-- Money never moves here.

-- ---------------------------------------------------------------------------------------------------
-- Than Tai's jackpots (Q3, approved 2026-11-05): a seed of 5,000 stakes - the 500,000 / 5,000,000 / 50,000,000 printed on
-- thantai_bangthuong_1.png - and 1% of what is bet, no ceiling. One pool per stake, as every mini slot.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 204, stake.value, 5000 * stake.value, 100
  FROM (VALUES (100::bigint), (1000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- A spin's row: whether it was free, its free spins, its bonus round. A mini slot's rows keep the defaults.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.slot_spin
    -- Spent a free spin: nothing left the player's wallet. The house bet in its place (Q8), so the pool still had its share.
    ADD COLUMN free_spin        boolean     NOT NULL DEFAULT false,
    -- What its scatters awarded, and what was left at its game and stake once it was spun: 1302's fss.
    ADD COLUMN free_spins_won   smallint    NOT NULL DEFAULT 0,
    ADD COLUMN free_spins_left  integer     NOT NULL DEFAULT 0,
    -- The spin that last changed the player's free spins at its game and stake when this one read them, under its lock
    -- (game.slot_free_spin.last_spin_id); NULL when there were none to read. The chain of free spins, link by link, for the
    -- reconciliation: no clock, and no spin the compaction kept or took, decides it.
    ADD COLUMN free_spins_from  bigint,
    -- Its bonus round, drawn whole with it (Q9): the multiplier, the items in the order they open (the lamp last), what it paid.
    ADD COLUMN bonus_multiplier smallint,
    ADD COLUMN bonus_items      smallint[],
    ADD COLUMN bonus_won        bigint      NOT NULL DEFAULT 0,
    ADD CONSTRAINT ck_slot_spin_free_spins CHECK (free_spins_won >= 0 AND free_spins_left >= 0 AND (free_spins_from IS NULL OR free_spins_from <> id)),
    ADD CONSTRAINT ck_slot_spin_bonus CHECK (
        (bonus_multiplier IS NULL) = (bonus_items IS NULL)
        AND (bonus_multiplier IS NOT NULL OR bonus_won = 0)
        AND (bonus_multiplier IS NULL OR (bonus_multiplier >= 1 AND array_ndims(bonus_items) = 1 AND cardinality(bonus_items) >= 2))
        AND bonus_won >= 0);

GRANT INSERT (free_spin, free_spins_won, free_spins_left, free_spins_from, bonus_multiplier, bonus_items, bonus_won) ON game.slot_spin TO platform_app;

-- A game's pops, newest first: the big slots' jackpot history (fetchSlotJackpotHistory). Pops are rare, so this stays small.
CREATE INDEX ix_slot_spin_pop ON game.slot_spin (game_id, id DESC) WHERE jackpot_won > 0;

-- ---------------------------------------------------------------------------------------------------
-- Free spins (Q7): what a player has left at a game and stake, and the lines they play. Spent by the next spins at that stake,
-- in their transactions; never deleted - a row at zero waits for the next award.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.slot_free_spin (
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    game_id         smallint    NOT NULL,
    stake           bigint      NOT NULL,
    remaining       integer     NOT NULL,
    -- The lines of the spin that awarded them: a free spin plays these, whatever the client names.
    lines           smallint[]  NOT NULL,
    -- The spin that moved them last. No foreign key: a spin goes with the compaction (V171), its right stays.
    last_spin_id    bigint      NOT NULL,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (player_id, game_id, stake),
    CONSTRAINT ck_slot_free_spin_remaining CHECK (remaining >= 0),
    CONSTRAINT ck_slot_free_spin_lines CHECK (array_ndims(lines) = 1 AND cardinality(lines) BETWEEN 1 AND 27)
);

-- Only ever asserts (CLAUDE.md §3.3: a BEFORE trigger has no side effect).
CREATE FUNCTION game.slot_free_spin_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.player_id, NEW.game_id, NEW.stake) IS DISTINCT FROM (OLD.player_id, OLD.game_id, OLD.stake) THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: whose they are never changes', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    IF NEW.last_spin_id = OLD.last_spin_id AND (NEW.remaining, NEW.lines) IS DISTINCT FROM (OLD.remaining, OLD.lines) THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: they move only with a spin', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    IF NEW.lines IS DISTINCT FROM OLD.lines AND OLD.remaining <> 0 THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: their lines change only once they are spent', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_slot_free_spin_guard
    BEFORE UPDATE ON game.slot_free_spin
    FOR EACH ROW EXECUTE FUNCTION game.slot_free_spin_guard();

-- ---------------------------------------------------------------------------------------------------
-- X2 (Q10, Q11): a win gambled pick by pick. Its row is born with its first pick; while it plays, its escrow (kind 62, owner =
-- its id) holds exactly its credit; it ends collected - the credit paid into the wallet - or lost.
-- ---------------------------------------------------------------------------------------------------

CREATE SEQUENCE game.slot_gamble_id_seq AS bigint;

CREATE TABLE game.slot_gamble (
    -- Taken from its sequence before the first pick's transaction: the ledger reference's id and the escrow's owner.
    id              bigint      PRIMARY KEY,
    game_id         smallint    NOT NULL,
    player_id       bigint      NOT NULL REFERENCES identity.player (id),
    -- The spin whose win is gambled: one gamble a win. No foreign key: a spin goes with the compaction, as an order does.
    spin_id         bigint      NOT NULL,
    -- The win: what the first pick stakes, out of the wallet.
    base            bigint      NOT NULL,
    -- While it plays, what the escrow holds; once collected, what was paid; once lost, 0.
    credit          bigint      NOT NULL,
    -- The picks made: 1 with the row's birth.
    step            smallint    NOT NULL,
    -- 2 playing · 3 collected · 4 lost.
    status          smallint    NOT NULL,
    -- Who collected it: 1 the player (1309) · 2 the player's next spin · 3 left idle · 4 the ceiling of picks.
    collected_by    smallint,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    last_step_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    ended_at        timestamptz,
    CONSTRAINT uq_slot_gamble_spin UNIQUE (spin_id),
    CONSTRAINT ck_slot_gamble_status CHECK (status IN (2, 3, 4)),
    CONSTRAINT ck_slot_gamble_amounts CHECK (base BETWEEN 2 AND 9007199254740991 AND credit BETWEEN 0 AND 9007199254740991 AND step >= 1),
    CONSTRAINT ck_slot_gamble_ended CHECK ((status = 2) = (ended_at IS NULL)),
    CONSTRAINT ck_slot_gamble_lost CHECK (status <> 4 OR credit = 0),
    CONSTRAINT ck_slot_gamble_collected CHECK ((status = 3) = (collected_by IS NOT NULL) AND (collected_by IS NULL OR collected_by BETWEEN 1 AND 4))
);

-- One gamble plays at a time for a player and a game; the sweeper looks for the ones left idle.
CREATE UNIQUE INDEX uq_slot_gamble_playing ON game.slot_gamble (player_id, game_id) WHERE status = 2;
CREATE INDEX ix_slot_gamble_idle ON game.slot_gamble (last_step_at) WHERE status = 2;
CREATE INDEX ix_slot_gamble_player ON game.slot_gamble (player_id, game_id, id DESC);

CREATE FUNCTION game.slot_gamble_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 2 THEN
        RAISE EXCEPTION 'slot gamble %: an ended gamble never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_gamble_guard';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.spin_id, NEW.base, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.spin_id, OLD.base, OLD.created_at) THEN
        RAISE EXCEPTION 'slot gamble %: what it started with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_gamble_guard';
    END IF;

    IF NEW.step NOT IN (OLD.step, OLD.step + 1) THEN
        RAISE EXCEPTION 'slot gamble %: a pick moves by one', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_gamble_guard';
    END IF;

    -- Without a pick, a gamble is only collected, for what it holds.
    IF NEW.step = OLD.step AND (NEW.status <> 3 OR NEW.credit <> OLD.credit) THEN
        RAISE EXCEPTION 'slot gamble %: without a pick it is only collected, for its credit', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_gamble_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_slot_gamble_guard
    BEFORE UPDATE ON game.slot_gamble
    FOR EACH ROW EXECUTE FUNCTION game.slot_gamble_guard();

-- Every pick: what the history shows, what the reconciliation follows from the base to the end.
CREATE TABLE game.slot_gamble_step (
    gamble_id       bigint      NOT NULL REFERENCES game.slot_gamble (id),
    step            smallint    NOT NULL,
    won             boolean     NOT NULL,
    credit_before   bigint      NOT NULL,
    credit_after    bigint      NOT NULL,
    -- An operator's lever lost this pick (docs/TINH-NANG-CHO-PHEP.md): marked.
    steered         boolean     NOT NULL DEFAULT false,
    at              timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (gamble_id, step),
    CONSTRAINT ck_slot_gamble_step_step CHECK (step >= 1),
    CONSTRAINT ck_slot_gamble_step_credit CHECK (credit_before BETWEEN 2 AND 9007199254740991 AND credit_after BETWEEN 0 AND 9007199254740991),
    -- A won pick keeps 198/100 of the credit, rounded down; a lost one keeps nothing. A lever only ever loses a pick.
    CONSTRAINT ck_slot_gamble_step_outcome CHECK (CASE WHEN won THEN credit_after = credit_before * 198 / 100 ELSE credit_after = 0 END),
    CONSTRAINT ck_slot_gamble_step_steered CHECK (NOT (steered AND won))
);

-- ---------------------------------------------------------------------------------------------------
-- Levers (docs/TINH-NANG-CHO-PHEP.md): a game's X2 lose, beside its auto-lose. No row: none.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.slot_lever
    ADD COLUMN gamble_lose_bp integer NOT NULL DEFAULT 0,
    ADD CONSTRAINT ck_slot_lever_gamble_lose CHECK (gamble_lose_bp BETWEEN 0 AND 10000);

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a gamble's escrow, owned by its game.slot_gamble id. The name is the snake_case of AccountKind.SlotGambleEscrow.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (62, 'slot_gamble_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- Than Tai's switch, CLOSED: an operator opens it (game-switch 204 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (204, false, now(), 'migration V220', 'Than Tai is brought in closed: it opens with game-switch 204 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.slot_free_spin, game.slot_gamble, game.slot_gamble_step TO platform_app;
GRANT INSERT (player_id, game_id, stake, remaining, lines, last_spin_id) ON game.slot_free_spin TO platform_app;
GRANT UPDATE (remaining, lines, last_spin_id, changed_at) ON game.slot_free_spin TO platform_app;

GRANT USAGE ON SEQUENCE game.slot_gamble_id_seq TO platform_app;
GRANT INSERT (id, game_id, player_id, spin_id, base, credit, step, status, collected_by, last_step_at, ended_at) ON game.slot_gamble TO platform_app;
GRANT UPDATE (credit, step, status, collected_by, last_step_at, ended_at) ON game.slot_gamble TO platform_app;
GRANT INSERT (gamble_id, step, won, credit_before, credit_after, steered) ON game.slot_gamble_step TO platform_app;
