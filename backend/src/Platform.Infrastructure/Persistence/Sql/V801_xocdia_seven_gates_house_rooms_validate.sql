-- The slow half of V800 (Xóc Đĩa 2009's house rooms: docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1), stamp 20261225100100, in a transaction
-- of its own: VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE — the hosts go on opening rounds, taking bets, writing
-- chat and the admin set-cầu (V609 is the same half of V585). Every row there was written under V585's and V091's lists, which V800's
-- only widen, so none can fail; the scan is the price of CHECKs the catalog calls valid.
ALTER TABLE game.xocdia_chat VALIDATE CONSTRAINT ck_xocdia_chat_room;
ALTER TABLE game.xocdia_round VALIDATE CONSTRAINT ck_xocdia_round_room;
ALTER TABLE game.xocdia_result_override VALIDATE CONSTRAINT ck_xro_room;
