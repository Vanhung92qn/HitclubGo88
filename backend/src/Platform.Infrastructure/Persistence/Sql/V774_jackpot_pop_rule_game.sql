-- V774: a pop by the game's rule (game.jackpot_pop.origin 2, V772) is Tai Xiu's (100) alone - by the database, not by convention (Phieu B
-- M3-b; the lead 2026-12-18). Only Tai Xiu's close passes a rule (TaiXiuRoundStore -> JackpotStore.CloseRoundWithinAsync with a
-- JackpotByRule; JackpotStore.PopByRuleAsync is the one writer of origin 2); every other game's pop is an operator's ask (origin 1) - Aviator,
-- Bat Mon 601, Bau Cua, Rong Ho, Tam Hoa 602, Xoc Dia. ck_jackpot_pop_rule_game keeps it so: a game that comes to pop by its own rule widens
-- this CHECK in a migration of its own, on purpose. V774 and its stamp (20261224100000): the block the lead gave the lane (V774-V776,
-- 20261224100000-20261224110000).
--
-- Measured before (the lead, 2026-12-18, read-only on both portals): hitclub 0 rows of origin 2; go88 2, both game 100 (round 3612, 1-1-1 on
-- Xiu; round 3652, 6-6-6 on Tai) - no row breaks it, so one step, validated as it is added (no NOT VALID). A row that broke it would stop
-- this migration (23514), and the deploy with it, before anything changed.
--
-- Live-safe (LiveMigration): the CHECK scans the table once (a few rows a day) under the ALTER's ACCESS EXCLUSIVE lock on game.jackpot_pop -
-- a close that reads or writes the table waits those milliseconds. A colour before this version writes origin 2 for game 100 alone (V772's
-- rule), or origin 1: it runs beside this one.

ALTER TABLE game.jackpot_pop
    ADD CONSTRAINT ck_jackpot_pop_rule_game CHECK (origin = 1 OR game_id = 100);

COMMENT ON CONSTRAINT ck_jackpot_pop_rule_game ON game.jackpot_pop IS
    'A pop by the game''s rule (origin 2) is Tai Xiu''s (100) alone: no other game''s close passes a rule (V774).';
