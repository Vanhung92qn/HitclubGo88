-- The slow half of V585 (Xóc Đĩa SevenGates, 2009: docs/cong/go88/HOP-DONG-XOC-DIA.md §18 H2), stamp 20261215111000, in a transaction
-- of its own: VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE — the hosts go on opening rounds, taking bets and
-- writing chat (V588 is the same half of V587, V227 of V226). Every row there was written under V027's lists, which V585's only widen,
-- so none can fail; the scan is the price of CHECKs the catalog calls valid.
ALTER TABLE game.xocdia_chat VALIDATE CONSTRAINT ck_xocdia_chat_room;
ALTER TABLE game.xocdia_round VALIDATE CONSTRAINT ck_xocdia_round_room;
