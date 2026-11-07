-- Hai Tac (217), the fourth and last big slot (docs/THIET-KE-SLOT-LON.md §18, HT1-HT18 approved 2026-11-07). V225: the lane's own
-- number; its stamp (20261107160000, the lane's range 2026110716xxxx from the lead) sorts after every stamp production had applied
-- when it was written (20261107152000, Co Up's).
--
-- The family's tables carry it as they are (V170, V220) with V226's two columns: a spin's row holds the grid with its Wild reels
-- covered - and in a chain of free spins, the reels it stuck - its free spins, its treasure hunt (bonus_multiplier the door's rate,
-- 1 to 5; bonus_items the items in the order they open, the skull, 0, last); its X2 plays on the family's escrow (kind 62,
-- reference 19). Here: its jackpots and its switch CLOSED. No ranking index: the client never asks Hai Tac for one (HT16). Money
-- never moves here.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (HT4): Than Tai's mould at its own stakes - a seed of 5,000 stakes, the 5,000,000 / 50,000,000 / 500,000,000 printed
-- on haitac_bangthuong_4.png, and 1% of what is bet, no ceiling. One pool per stake, as every slot of the family.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 217, stake.value, 5000 * stake.value, 100
  FROM (VALUES (1000::bigint), (10000::bigint), (100000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 217 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (217, false, now(), 'migration V225', 'Hai Tac is brought in closed: it opens with game-switch 217 open');
