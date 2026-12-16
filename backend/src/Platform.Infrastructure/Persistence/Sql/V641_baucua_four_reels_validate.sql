-- The slow half of V640 (Bầu Cua 2012, FourReels: docs/cong/go88/HOP-DONG-BAU-CUA.md §19 H2, the lead's condition 1), stamp
-- 20261220031000, in a transaction of its own: VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE — the hosts go on
-- opening rounds, taking bets and settling them (V609 is the same half of V585, V588 of V587). Every row there is a round of 12 or 16,
-- reel3 and reel4 NULL since V640 added them, so none can fail; the scan is the price of CHECKs the catalog calls valid.
ALTER TABLE game.baucua_round VALIDATE CONSTRAINT ck_baucua_round_more_reels;
ALTER TABLE game.baucua_round VALIDATE CONSTRAINT ck_baucua_round_four_reels;
