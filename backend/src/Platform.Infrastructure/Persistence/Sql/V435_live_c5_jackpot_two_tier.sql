-- C5 jackpot step B2 (the owner, 2026-11-18: shared as 305/306): the money of the two-tier C5 jackpot table Xóc Đĩa JP 329, like the
-- single-tier 324/327 of step B1 (V434; docs/THIET-KE-LIVE.md §5.14). A pop of one of its rounds shares the WHOLE pool of the tier that
-- popped — the 104 frame's jackpotAmount, kept as game.live_round.jackpot_amount_at_result (the live pop of 18/11: 45,473,620 = the locked
-- minorJP meter = the upstream's progressive) — among those on the bonus gate by stake, the players paid in coins, the guests shown.
-- This opens the two money tables to 329.
--
-- Flipped in the SAME change as the compile-enforced guard (LiveJackpotRulesGuardTests) and 329's rules (ILiveJackpotRules, PoolSource =
-- ResultAmount): a pop whose game is still not here rolls its pop's INSERT back (fail-closed, CLAUDE.md rule 16), never half-pays a
-- half-wired game. live_jackpot_share and live_guest_stake are reached by foreign key, so only their parents' game checks widen.

ALTER TABLE game.live_guest_close DROP CONSTRAINT ck_live_guest_close_game;
ALTER TABLE game.live_guest_close ADD CONSTRAINT ck_live_guest_close_game CHECK (game_id IN (305, 306, 324, 327, 329));

ALTER TABLE game.live_jackpot_pop DROP CONSTRAINT ck_live_jackpot_pop_game;
ALTER TABLE game.live_jackpot_pop ADD CONSTRAINT ck_live_jackpot_pop_game CHECK (game_id IN (305, 306, 324, 327, 329));

-- Its jackpot's start (V434): not yet, until the first decision of a host whose driver pays 329's pops.
INSERT INTO game.live_jackpot_start (game_id, since) VALUES (329, 'infinity');
