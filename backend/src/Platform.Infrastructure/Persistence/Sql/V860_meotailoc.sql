-- Mèo Tài Lộc (605): the cluster-pays slot the Hitclub and Go88 clients call 224 (docs/cong/go88/HOP-DONG-SLOT-LON.md §6). It pays by how
-- many of a symbol the grid holds, not by lines, and clears what it pays so the rest fall and more drop in — a tumble, the first of its kind
-- here. 605 is the canonical id the lead gave (ticket 31, 2026-12-27), with V860-V869 and the stamps 20261228060000-20261228070000.
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on (CLAUDE.md §9).
-- Where no wire serves it, the game stays closed and is never shown to a player.
--
-- The family's tables carry it as they are (V170, V220): its spins in game.slot_spin, its free spins in game.slot_free_spin, its levers in
-- game.slot_lever and game.slot_force. Two things are new here: the one CHECK that counts a spin's symbols has to let a tumble's grids
-- through, and the game needs its jackpots and its switch.
--
-- Money never moves here. A pool's ledger account is made by the first spin of its game, in that spin's transaction (SlotSpinStore), so a
-- database that never opens 605 holds no account for it.
--
-- Live-safe: new rows, and one CHECK re-laid NOT VALID (no scan under the lock; V861 validates it).

-- ---------------------------------------------------------------------------------------------------
-- A tumble's symbols. Every slot before this one lays a spin flat in one grid: 5, 9 or 15 cells (V170 line 70). Mèo lays the first grid of
-- 30 (6 columns x 5 rows) and then one refill grid of 30 for every tier that paid, and keeps the free spins' multiplier in the last cell:
--
--     [ grid0 (30) | refill1 (30) | ... | refillW (30) | multiplier ]   =>  30 * (tiers + 1) + 1 cells
--
-- so a Mèo spin is 31, 61, 91 ... cells long. The rules re-draw a spin that would tumble past MeoTaiLocMachine.MaxTiers = 16 tiers, a
-- ceiling measured over 5,000,000 spins: the deepest seen was 12 tiers (HOP-DONG-SLOT-LON.md §6.4), so 511 is the longest a row can be.
-- The widened CHECK is strictly wider than the one it replaces - every row that satisfied the old one satisfies this one - but PostgreSQL
-- cannot know that, so it goes on NOT VALID and V861 validates it where a scan blocks no writer.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.slot_spin DROP CONSTRAINT ck_slot_spin_symbols;

ALTER TABLE game.slot_spin
  ADD CONSTRAINT ck_slot_spin_symbols CHECK (
      array_ndims(symbols) = 1
      AND (cardinality(symbols) IN (5, 9, 15)
           OR (cardinality(symbols) BETWEEN 31 AND 511 AND cardinality(symbols) % 30 = 1))
  ) NOT VALID;

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: the family's mould (V170, V220) at the client's five stakes (SlotCandyController.ts chip values, HOP-DONG-SLOT-LON.md §6.2).
-- A seed of 5,000 stakes and 1% of what is bet, no ceiling. One pool per stake, as every slot of the family. The 94.904% the rules were
-- measured at (± 0.187% over 5,000,000 paid spins) is reckoned on this mould: 2.046% of it is what the pool pays back.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 605, stake.value, 5000 * stake.value, 100
  FROM (VALUES (100::bigint), (500::bigint), (1000::bigint), (5000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: a portal that serves it opens it (game-switch 605 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (605, false, now(), 'migration V860',
        'Mèo Tài Lộc, for the gen-B portals, is brought in closed: it opens with game-switch 605 open');
