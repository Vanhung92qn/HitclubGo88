-- The slow half of V803 (Xóc Đĩa 2009's Phoenix jackpot: docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"), stamp 20261225100400, in a
-- transaction of its own: VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE — the hosts go on opening, closing and
-- settling rounds (V801 is the same half of V800). Every row there was written before V803 brought the four cells, so each has none, which
-- the CHECK admits; the scan is the price of a CHECK the catalog calls valid.
ALTER TABLE game.xocdia_round VALIDATE CONSTRAINT ck_xocdia_round_slot;
