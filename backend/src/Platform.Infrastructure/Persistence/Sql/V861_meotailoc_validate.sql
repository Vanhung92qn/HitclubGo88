-- V860's widened CHECK on game.slot_spin validated, in a transaction of its own: VALIDATE CONSTRAINT takes SHARE UPDATE EXCLUSIVE, so the
-- slots' writers go on while it scans (the same shape as V227 and V804).

ALTER TABLE game.slot_spin VALIDATE CONSTRAINT ck_slot_spin_symbols;
