-- The slow half of V710 (Bầu Cua Bonus, 3012: docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md), stamp 20261220090100, in a transaction of its
-- own: VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE — the hosts go on opening, closing and settling rounds (V609
-- is the same half of V585). Every round there was written before V710 added the cells, so all three are NULL and its game is 16's or
-- 12's: none can fail; the scan is the price of CHECKs the catalog calls valid.
ALTER TABLE game.baucua_round VALIDATE CONSTRAINT ck_baucua_round_bonus;
ALTER TABLE game.baucua_round VALIDATE CONSTRAINT ck_baucua_round_bonus_version;
