-- The slow half of V910 (Bầu Cua Mini 4012), stamp 20261228110100, in a transaction of its own: VALIDATE reads the rows
-- already there under SHARE UPDATE EXCLUSIVE — the hosts go on opening rounds, taking bets and settling them (V641 is the
-- same half of V640, V609 of V585). Every row there is a round of 12, 16, 2012 or 3012, jp_ticket NULL since V910 added it,
-- so none can fail; the scan is the price of a CHECK the catalog calls valid.
ALTER TABLE game.baucua_round VALIDATE CONSTRAINT ck_baucua_round_jp_ticket;
