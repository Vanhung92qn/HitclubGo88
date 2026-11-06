-- Thuy Cung (205), the second big slot (docs/THIET-KE-SLOT-LON.md §16, TC1-TC10 approved 2026-11-06). V223: the lane's own
-- number; its stamp (20261106043000) comes after Xeng's V252 (20261106042000), which production applied before it.
--
-- The family's tables carry it as they are (V170, V220): a spin's row, its free spins, its treasure round - bonus_multiplier is
-- 1 + its compasses, bonus_items its items in the order they open (-1 a compass, 0 a pearl, 1..6 a pot); it has no X2. Here: its
-- jackpots, its switch CLOSED, and the index its ranking reads. Money never moves here.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (TC6): Than Tai's mould - a seed of 5,000 stakes (500,000 / 5,000,000 / 50,000,000) and 1% of what is bet, no
-- ceiling. One pool per stake, as every slot of the family.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 205, stake.value, 5000 * stake.value, 100
  FROM (VALUES (100::bigint), (1000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- The ranking (fetchTopSlotMachine, TC9) of a version with a bonus round: its biggest spins, each whole - its lines, its treasure
-- round, its pop. The mini slots keep their own index (V170, won + jackpot_won); their bonus_won is always 0.
-- ---------------------------------------------------------------------------------------------------

CREATE INDEX ix_slot_spin_top_whole ON game.slot_spin (game_id, (won + bonus_won + jackpot_won) DESC, id DESC)
    WHERE won + bonus_won + jackpot_won > 0;

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 205 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (205, false, now(), 'migration V223', 'Thuy Cung is brought in closed: it opens with game-switch 205 open');
