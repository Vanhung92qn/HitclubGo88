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

-- When each jackpot game's pops began to be decided (the lead's review of step B, 2026-11-18). A round of ours settled before then was
-- settled by a host that decided no pop for its game: LivestreamJackpotPoppedAsItsRulesSay does not hold it to its rules — else every
-- 324/327 round settled in the last two days (the resettle window) whose Dealer popped would read "its rules pop … but it has no pop".
-- 305 and 306 have been decided since V389 ('-infinity'). A game turned on here starts 'infinity' (not yet): the first decision of the first
-- host whose driver pays its pops sets the instant, once (LiveJackpotStore) — the old hosts still settling rounds between this migration and
-- their restart are before it, with no margin to guess. A jackpot game with no row is held to its rules over the whole window (fail closed).
CREATE TABLE game.live_jackpot_start (
    game_id smallint PRIMARY KEY,
    since timestamptz NOT NULL
);

INSERT INTO game.live_jackpot_start (game_id, since) VALUES (305, '-infinity'), (306, '-infinity'), (324, 'infinity'), (327, 'infinity');

-- Set once, from 'infinity' to an instant: a start moved later would hide the rounds before it. Assert only (CLAUDE.md §3.3).
CREATE FUNCTION game.live_jackpot_start_assert_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.game_id IS DISTINCT FROM OLD.game_id OR OLD.since <> 'infinity'::timestamptz OR NEW.since IN ('infinity'::timestamptz, '-infinity'::timestamptz) THEN
        RAISE EXCEPTION 'live jackpot start of game %: set once, from not yet to an instant', OLD.game_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_jackpot_start_assert_once
    BEFORE UPDATE ON game.live_jackpot_start
    FOR EACH ROW EXECUTE FUNCTION game.live_jackpot_start_assert_once();

-- The driver's host sets the start; the reconciliation (the runtime role too) reads it. No insert, no delete.
GRANT SELECT, UPDATE (since) ON game.live_jackpot_start TO platform_app;
