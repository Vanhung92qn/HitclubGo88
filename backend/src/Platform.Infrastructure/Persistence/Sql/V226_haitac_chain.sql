-- Hai Tac's chain of free spins on the family's live tables (docs/THIET-KE-SLOT-LON.md §18: HT8 the reels its Wilds stick, HT9 the
-- multiplier of a chain five Free symbols open). V226, stamp 20261107161000.
--
-- game.slot_free_spin and game.slot_spin are written all day - the mini slots, the big slots, the jackpot bots - so this does only
-- what PostgreSQL 18 does in its catalog (lead, 2026-11-07): each column is ADDed NOT NULL with a constant DEFAULT, which rewrites no
-- row; each new CHECK is added NOT VALID, which reads no row. V227 validates them in a migration, and so a transaction, of its own:
-- there the scan holds SHARE UPDATE EXCLUSIVE alone and the game's writes go on, where here it would hold the ACCESS EXCLUSIVE the
-- ADD COLUMN takes for as long as it read (the V050 / V059 pair). The tables are locked in the order a spin takes them: the free
-- spins first, then the spin's row. The guard of a player's free spins is rebuilt from its newest definition on main,
-- V220_bigslot.sql, with the two columns. Money never moves here.
--
-- What must hold whatever the code does:
--   * no chain, no state: free spins at zero keep no stuck reel and no multiplier                                     (CHECK)
--   * a chain opens with no reel stuck - a first award inserted, or an award to free spins at zero - (HT8)
--     and keeps its multiplier and every reel it stuck until it ends; both move only with a spin
--                                                                       (assert-only trigger, now on INSERT as on UPDATE)
--   * a paid spin is never multiplied and sticks no reel (HT8, HT9)                                                  (CHECK)

-- ---------------------------------------------------------------------------------------------------
-- A player's free spins at a game and stake: the state of their chain.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.slot_free_spin
    -- The reels the chain has stuck Wild, a bit a reel (bit n: the reel at index n, reel 1 being 0); 0 when none.
    ADD COLUMN sticky_reels smallint NOT NULL DEFAULT 0,
    -- What every free spin of the chain multiplies its lines' pay by: 2 for Hai Tac's five Free symbols, else 1.
    ADD COLUMN multiplier   smallint NOT NULL DEFAULT 1,
    ADD CONSTRAINT ck_slot_free_spin_chain CHECK (
        sticky_reels BETWEEN 0 AND 31
        AND multiplier IN (1, 2)
        AND (remaining > 0 OR (sticky_reels = 0 AND multiplier = 1))) NOT VALID;

-- ---------------------------------------------------------------------------------------------------
-- A spin's row: for a free spin of a chain, the reels stuck once it was spun - what the next free spin finds - and the multiplier
-- it was paid at. The reconciliation follows the chain by them, spin by spin.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.slot_spin
    ADD COLUMN sticky_reels smallint NOT NULL DEFAULT 0,
    ADD COLUMN multiplier   smallint NOT NULL DEFAULT 1,
    ADD CONSTRAINT ck_slot_spin_chain CHECK (
        sticky_reels BETWEEN 0 AND 31
        AND multiplier IN (1, 2)
        AND (free_spin OR (sticky_reels = 0 AND multiplier = 1))) NOT VALID;

GRANT INSERT (sticky_reels, multiplier) ON game.slot_spin TO platform_app;
GRANT INSERT (sticky_reels, multiplier) ON game.slot_free_spin TO platform_app;
GRANT UPDATE (sticky_reels, multiplier) ON game.slot_free_spin TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The guard, rebuilt from V220_bigslot.sql: its three checks as they were, the move-only-with-a-spin check over the two columns
-- too, a chain opened with no reel stuck, and its multiplier and stuck reels held while it runs. Only ever asserts (CLAUDE.md §3.3:
-- a BEFORE trigger has no side effect). CREATE OR REPLACE keeps its owner and its grants; its trigger now fires on INSERT as well.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.slot_free_spin_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    -- A first award opens its chain with no reel stuck (HT8): the Wilds of the spin that won it do not carry over.
    IF TG_OP = 'INSERT' THEN
        IF NEW.sticky_reels <> 0 THEN
            RAISE EXCEPTION 'slot free spins of player % game % stake %: a chain opens with no reel stuck', NEW.player_id, NEW.game_id, NEW.stake
                USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
        END IF;

        RETURN NEW;
    END IF;

    IF (NEW.player_id, NEW.game_id, NEW.stake) IS DISTINCT FROM (OLD.player_id, OLD.game_id, OLD.stake) THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: whose they are never changes', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    IF NEW.last_spin_id = OLD.last_spin_id
       AND (NEW.remaining, NEW.lines, NEW.sticky_reels, NEW.multiplier) IS DISTINCT FROM (OLD.remaining, OLD.lines, OLD.sticky_reels, OLD.multiplier) THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: they move only with a spin', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    IF NEW.lines IS DISTINCT FROM OLD.lines AND OLD.remaining <> 0 THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: their lines change only once they are spent', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    -- An award to free spins at zero opens a chain, again with no reel stuck.
    IF OLD.remaining = 0 AND NEW.remaining <> 0 AND NEW.sticky_reels <> 0 THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: a chain opens with no reel stuck', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    -- While a chain runs - spins left before and after - it keeps its multiplier, and a reel it stuck stays stuck (HT8, HT9). It
    -- ends with its last spin, back to the defaults (ck_slot_free_spin_chain); the next award opens it again.
    IF OLD.remaining <> 0 AND NEW.remaining <> 0 AND NEW.multiplier IS DISTINCT FROM OLD.multiplier THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: their chain keeps its multiplier until it ends', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    IF OLD.remaining <> 0 AND NEW.remaining <> 0 AND (NEW.sticky_reels & OLD.sticky_reels) <> OLD.sticky_reels THEN
        RAISE EXCEPTION 'slot free spins of player % game % stake %: a reel their chain stuck stays stuck until it ends', OLD.player_id, OLD.game_id, OLD.stake
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_slot_free_spin_guard';
    END IF;

    RETURN NEW;
END;
$$;

-- The guard on INSERT as on UPDATE: a first award is checked too. On the table V226 has already locked above.
CREATE OR REPLACE TRIGGER trg_slot_free_spin_guard
    BEFORE INSERT OR UPDATE ON game.slot_free_spin
    FOR EACH ROW EXECUTE FUNCTION game.slot_free_spin_guard();
