-- The slow half of V226 (docs/THIET-KE-SLOT-LON.md §18, lead 2026-11-07), stamp 20261107162000, in a transaction of its own:
-- VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE - the slots' spins, free spins included, go on writing (V059
-- is the same half of V050). Every row there holds the constant defaults V226 gave it, so neither can fail; the scan is the price
-- of a CHECK the catalog calls valid.

ALTER TABLE game.slot_free_spin VALIDATE CONSTRAINT ck_slot_free_spin_chain;
ALTER TABLE game.slot_spin VALIDATE CONSTRAINT ck_slot_spin_chain;
