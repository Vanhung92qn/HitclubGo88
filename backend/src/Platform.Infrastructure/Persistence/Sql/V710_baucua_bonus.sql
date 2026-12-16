-- Game lane #9 (đợt 3), Bầu Cua Bonus (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md; the lead approved the plan 2026-12-16).
-- Bầu Cua's Bonus version, canonical id 3012 — the Hitclub and Go88 Bầu Cua Bonus, the client's gid 97 on their minigame socket. A
-- version of the family: its rounds are rows of game.baucua_round with game_id 3012, its bets, totals and results the family's tables,
-- its escrow kind (23) and reference kind (7) the family's. What it adds: each round's BONUS CELLS — on an animal, a count of dice and
-- a profit: a bet on that animal returns stake × (1 + profit) when exactly that many dice show it (owner A16) —, drawn in the transaction
-- that CLOSES the bets (1 -> 2), never before: no cell exists while bets are taken (contract §7). 3000 + 12, as docs/cong/README.md §5
-- lays down (2012 is FourReels). V710: the lane's number from the lead; its stamp (20261220090000, the lane's block 2026122009xxxx).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals. Nothing writes a 3012 row yet: no table is approved (the
-- owner chooses one, A16), and with none the version opens no round; its switch comes in CLOSED.
--
--   1. 3012's lease row and its switch, CLOSED.
--   2. A round's cells: three arrays, index i the i-th cell (animal eid 0..5 as game.baucua_round.die*, dice 1..3, profit 1..1,000,000),
--      all three NULL — no cell: before the close, and every round of a version without cells — or all three of one length, 1 to 6.
--      ck_baucua_round_bonus holds that shape; ck_baucua_round_bonus_version that a round of 3012 closed (2) or settled (3) has its cells,
--      and that no other game's round has any.
--   3. The cells are decided once: an INSERT carries none; an UPDATE changes them only as it closes the round (1 -> 2), and then on
--      different animals. Assert-only (CLAUDE.md §8), a trigger of its own: V046's trigger of the round's transitions is left as it is.
--   4. Privileges: the runtime role may UPDATE the cells (the close), never INSERT them (the open): a second wall around "no cell before
--      the close".
--
-- The money is not here: the settlement computes each bet's return from the dice and the cells (Games.BauCua RoundRules.Settle).
-- No row of game.bot_game_settings: the version's virtual table and its guests' chat are off (lead, 2026-12-16).
--
-- Live: the three columns are nullable without a default — the catalog changes, no row is rewritten. Both CHECKs are added NOT VALID,
-- which reads no row: the lock is held for a moment, not for a scan of game.baucua_round; V711 validates them in a transaction of its own
-- under SHARE UPDATE EXCLUSIVE (rounds go on). No backfill: no row is updated, so no trigger runs. Backward compatible with the colour
-- still serving while this applies: its rounds are 16's and 12's, which never name a cell, and the new trigger asks nothing of them.

-- ---------------------------------------------------------------------------------------------------
-- 1. 3012's lease row and its switch, CLOSED.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (3012);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (3012, false, now(), 'migration V710', 'Bầu Cua Bonus (Hitclub, Go88) is brought in closed: it opens with game-switch 3012 open');

-- ---------------------------------------------------------------------------------------------------
-- 2. A round's cells.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.baucua_round
    ADD COLUMN bonus_gates   smallint[],
    ADD COLUMN bonus_dice    smallint[],
    ADD COLUMN bonus_payouts integer[];

COMMENT ON COLUMN game.baucua_round.bonus_gates IS
    'Bầu Cua Bonus: the animal (eid 0..5, as die1..die3) of each bonus cell, decided at the close (1 -> 2); NULL before it, and for a version without cells.';
COMMENT ON COLUMN game.baucua_round.bonus_dice IS
    'Bầu Cua Bonus: how many dice (1..3) must show the cell''s animal for it to pay; index i is the cell of bonus_gates[i].';
COMMENT ON COLUMN game.baucua_round.bonus_payouts IS
    'Bầu Cua Bonus: the cell''s profit per coin staked: a paid bet returns stake x (1 + profit), the stake included.';

-- The shape. Each test of the second branch is TRUE or FALSE, never NULL — a NULL CHECK passes: the arrays are named NOT NULL first, and
-- an element NULL is refused before any comparison with ALL.
ALTER TABLE game.baucua_round
    ADD CONSTRAINT ck_baucua_round_bonus CHECK (
        (bonus_gates IS NULL AND bonus_dice IS NULL AND bonus_payouts IS NULL)
        OR (bonus_gates IS NOT NULL AND bonus_dice IS NOT NULL AND bonus_payouts IS NOT NULL
            AND array_ndims(bonus_gates) = 1 AND array_ndims(bonus_dice) = 1 AND array_ndims(bonus_payouts) = 1
            AND cardinality(bonus_gates) BETWEEN 1 AND 6
            AND cardinality(bonus_dice) = cardinality(bonus_gates)
            AND cardinality(bonus_payouts) = cardinality(bonus_gates)
            AND array_position(bonus_gates, NULL) IS NULL
            AND array_position(bonus_dice, NULL) IS NULL
            AND array_position(bonus_payouts, NULL) IS NULL
            AND 0 <= ALL (bonus_gates) AND 5 >= ALL (bonus_gates)
            AND 1 <= ALL (bonus_dice) AND 3 >= ALL (bonus_dice)
            AND 1 <= ALL (bonus_payouts) AND 1000000 >= ALL (bonus_payouts))) NOT VALID;

-- Which rounds have cells: a round of 3012 once its bets are closed (2) or it is settled (3) — never paid as the classic game —, before
-- that (1) or when refunded (5 frozen to void, 4 voided) none; a round of any other game never.
ALTER TABLE game.baucua_round
    ADD CONSTRAINT ck_baucua_round_bonus_version CHECK (
        CASE WHEN game_id = 3012 THEN status IN (1, 4, 5) = (bonus_gates IS NULL)
             ELSE bonus_gates IS NULL END) NOT VALID;

-- ---------------------------------------------------------------------------------------------------
-- 3. The cells are decided once, at the close, on different animals.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.baucua_round_assert_bonus() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        IF NEW.bonus_gates IS NOT NULL OR NEW.bonus_dice IS NOT NULL OR NEW.bonus_payouts IS NOT NULL THEN
            RAISE EXCEPTION 'baucua round % has no bonus cell before its close', NEW.id
                USING ERRCODE = 'GAM02';
        END IF;
    ELSIF (NEW.bonus_gates, NEW.bonus_dice, NEW.bonus_payouts) IS DISTINCT FROM (OLD.bonus_gates, OLD.bonus_dice, OLD.bonus_payouts)
          AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'baucua round % decides its bonus cells at its close, and keeps them', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.bonus_gates IS NOT NULL
       AND (SELECT count(DISTINCT g) FROM unnest(NEW.bonus_gates) AS g) <> cardinality(NEW.bonus_gates) THEN
        RAISE EXCEPTION 'baucua round % has two bonus cells on one animal', NEW.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_baucua_round_assert_bonus
    BEFORE INSERT OR UPDATE ON game.baucua_round
    FOR EACH ROW EXECUTE FUNCTION game.baucua_round_assert_bonus();

-- ---------------------------------------------------------------------------------------------------
-- 4. Privileges: the close writes the cells; the open cannot.
-- ---------------------------------------------------------------------------------------------------

GRANT UPDATE (bonus_gates, bonus_dice, bonus_payouts) ON game.baucua_round TO platform_app;
