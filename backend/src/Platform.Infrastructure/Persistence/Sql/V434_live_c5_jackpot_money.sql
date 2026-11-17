-- C5 jackpot step B1 (the owner, 2026-11-17): the money of the single-tier C5 jackpot tables — Baccarat 324 and Tài Xỉu JP 327 — like
-- Sunwin's 305/306 (docs/THIET-KE-LIVE.md §5.14). A pop of one of their rounds, decided by the round's driver before its settlement, shares
-- the WHOLE pool the round froze at the lock (the 104 frame's jackpotAmount, kept as game.live_round.jackpot_amount_at_result — the ticking
-- open meter is not the pool) among those on the popped gates by stake, the players paid in coins, the guests shown. This opens the two
-- money tables to 324 and 327; the two-tier Xóc Đĩa JP 329 waits for step B2 (which tier its 104 names is not yet known).
--
-- Flipped in the SAME change as the compile-enforced guard (LiveJackpotRulesGuardTests) and each game's rules (ILiveJackpotRules.PoolSource
-- = ResultAmount): a pop whose game is still not here rolls its pop's INSERT back (fail-closed, CLAUDE.md rule 16), never half-pays a
-- half-wired game. live_jackpot_share and live_guest_stake are reached by foreign key, so only their parents' game checks widen.

ALTER TABLE game.live_guest_close DROP CONSTRAINT ck_live_guest_close_game;
ALTER TABLE game.live_guest_close ADD CONSTRAINT ck_live_guest_close_game CHECK (game_id IN (305, 306, 324, 327));

ALTER TABLE game.live_jackpot_pop DROP CONSTRAINT ck_live_jackpot_pop_game;
ALTER TABLE game.live_jackpot_pop ADD CONSTRAINT ck_live_jackpot_pop_game CHECK (game_id IN (305, 306, 324, 327));
