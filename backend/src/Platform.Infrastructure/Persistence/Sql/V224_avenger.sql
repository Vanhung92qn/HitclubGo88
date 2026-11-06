-- Avenger (218), the third big slot (docs/THIET-KE-SLOT-LON.md §17, AV1-AV16 approved 2026-11-06). V224: the lane's own number;
-- its stamp (20261106170000) sorts after every stamp production had applied when it was written (20261106161000, Xi Hoang Gia's).
--
-- The family's tables carry it as they are (V170, V220): a spin's row holds the grid with its wild reels covered, its free spins,
-- its six-stone round - bonus_multiplier is its rate (1 or 2), bonus_items its items in the order they open, each its price in
-- line stakes; it has no X2. Here: its jackpots and its switch CLOSED. No ranking index: the client never asks Avenger for one
-- (AV13). Money never moves here.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (AV5): Than Tai's mould - a seed of 5,000 stakes (500,000 / 5,000,000 / 50,000,000) and 1% of what is bet, no
-- ceiling. One pool per stake, as every slot of the family.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 218, stake.value, 5000 * stake.value, 100
  FROM (VALUES (100::bigint), (1000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 218 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (218, false, now(), 'migration V224', 'Avenger is brought in closed: it opens with game-switch 218 open');
