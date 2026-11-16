-- Live core lane, C5 jackpot step A (docs/THIET-KE-LIVE.md §5.14; the owner, 2026-11-17: "every live game with a jackpot is real,
-- like 305/306"). The C5 feed learns three more Dealer tables' jackpots — Baccarat 324, Tài Xỉu JP 327, Xóc Đĩa JP 329 — and the
-- mirror keeps them for the clients' meter and their pop history (1963). This step is DISPLAY and the pop history only: no money.
-- The share-out (game.live_jackpot_pop / live_jackpot_share / live_guest_close) stays 305, 306 until step B, which wires the paying
-- driver and widens those checks with it.
--
-- Two things change:
--   1. A second meter column. Xóc Đĩa JP shows TWO running jackpots (GRAND and MINOR); 324 and 327 show one. jackpot_amount keeps the
--      one (or the GRAND tier); jackpot_amount_minor keeps the MINOR tier (null for the single-tier games). Written once, like the
--      others — folded into the write-once assertion.
--   2. The upstream-pop history opens to the three C5 jackpot games. game.live_sunwin_pop (the 1963 popup's source) is named after
--      Sunwin but holds every upstream pop the feed sees (live-core-7); its game check widens to the C5 jackpot games.

ALTER TABLE game.live_round
    ADD COLUMN jackpot_amount_minor bigint,
    -- The clients count in JavaScript numbers (CLAUDE.md §3.2 rule 13), as the other jackpot amounts.
    ADD CONSTRAINT ck_live_round_jackpot_amount_minor
        CHECK (jackpot_amount_minor IS NULL OR jackpot_amount_minor BETWEEN 0 AND 9007199254740991);

-- The MINOR meter is written once too (Xóc Đĩa JP's second tier, captured as the round opens): fold it into V388's assertion so a
-- later sighting can only agree with it, and a round with its result changes none of its jackpot columns, this one included.
-- Assert only — it raises, it changes nothing (CLAUDE.md §3.3: a BEFORE trigger has no side effect).
CREATE OR REPLACE FUNCTION game.live_round_assert_result_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.phase = 2
       AND (NEW.phase, NEW.result_raw, NEW.result, NEW.result_at, NEW.result_recorded_at, NEW.bet_type_result, NEW.jackpot_raw,
            NEW.is_jackpot, NEW.round_key, NEW.jackpot_amount, NEW.jackpot_amount_at_result, NEW.jackpot_accumulation, NEW.jackpot_amount_minor)
           IS DISTINCT FROM
           (OLD.phase, OLD.result_raw, OLD.result, OLD.result_at, OLD.result_recorded_at, OLD.bet_type_result, OLD.jackpot_raw,
            OLD.is_jackpot, OLD.round_key, OLD.jackpot_amount, OLD.jackpot_amount_at_result, OLD.jackpot_accumulation, OLD.jackpot_amount_minor) THEN
        RAISE EXCEPTION 'live round %/% already has its Dealer result: it is written once', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (OLD.jackpot_amount IS NOT NULL AND NEW.jackpot_amount IS DISTINCT FROM OLD.jackpot_amount)
       OR (OLD.jackpot_amount_at_result IS NOT NULL AND NEW.jackpot_amount_at_result IS DISTINCT FROM OLD.jackpot_amount_at_result)
       OR (OLD.jackpot_accumulation IS NOT NULL AND NEW.jackpot_accumulation IS DISTINCT FROM OLD.jackpot_accumulation)
       OR (OLD.jackpot_amount_minor IS NOT NULL AND NEW.jackpot_amount_minor IS DISTINCT FROM OLD.jackpot_amount_minor)
       OR (OLD.jackpot_raw IS NOT NULL AND NEW.jackpot_raw IS DISTINCT FROM OLD.jackpot_raw) THEN
        RAISE EXCEPTION 'live round %/%: its jackpot is written once', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- The upstream-pop history (the 1963 popup) opens to the three C5 jackpot games. The recorder (LiveSunwinPopRecorder) records a pop
-- here only when the game's own rules (ILiveJackpotRules) name the gates, so a game whose rules are not yet in the catalog records
-- nothing: this check only lets the row be inserted when they are.
ALTER TABLE game.live_sunwin_pop DROP CONSTRAINT ck_live_sunwin_pop_game;
ALTER TABLE game.live_sunwin_pop
    ADD CONSTRAINT ck_live_sunwin_pop_game CHECK (game_id IN (305, 306, 324, 327, 329));

-- Privileges: unchanged. game.live_round's grants are the table's (V352), so the new column is the feed's to update already; the
-- recorder's insert into game.live_sunwin_pop is granted by V430.
