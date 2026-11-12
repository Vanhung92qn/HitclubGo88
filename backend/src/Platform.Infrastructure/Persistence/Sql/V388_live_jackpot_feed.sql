-- Live core lane, live-core-4 step 1 (docs/THIET-KE-LIVE.md §5.14): the Sunwin feed keeps what upstream says of each round's
-- jackpot, for our own share-out when Sunwin pops (Tài Xỉu Live 305, Xóc Đĩa Live 306):
--   1955 (round open)    jackpotAmount                    -> jackpot_amount            (the owner's Q-J3: the jackpot AT OPEN is shared)
--   1962 (after close)   jackpotResultRaw                 -> jackpot_raw               (written early: today only 1956 wrote it)
--   1956 (result)        jackpotAmount, jackpotAccumulation -> jackpot_amount_at_result, jackpot_accumulation (a pop pays only when
--                                                             the two amounts agree; the accumulation is the round's contribution)
-- Each is written ONCE, while the round is still open (phase 1); a result never clears what 1962 wrote (the settle keeps it). The write-once
-- assertion of V353 is replaced by one that guards these too. Captured frames (13/11): 1955's amount = 1956's for a round; the next
-- round's 1955 = it + the accumulation. totalBetJackpotAmount is the seed account's own stake (always 0): not kept.

ALTER TABLE game.live_round
    ADD COLUMN jackpot_amount           bigint,
    ADD COLUMN jackpot_amount_at_result bigint,
    ADD COLUMN jackpot_accumulation     bigint,
    -- The clients count in JavaScript numbers (CLAUDE.md §3.2 rule 13).
    ADD CONSTRAINT ck_live_round_jackpot_amount
        CHECK (jackpot_amount IS NULL OR jackpot_amount BETWEEN 0 AND 9007199254740991),
    ADD CONSTRAINT ck_live_round_jackpot_amount_at_result
        CHECK (jackpot_amount_at_result IS NULL OR jackpot_amount_at_result BETWEEN 0 AND 9007199254740991),
    ADD CONSTRAINT ck_live_round_jackpot_accumulation
        CHECK (jackpot_accumulation IS NULL OR jackpot_accumulation BETWEEN 0 AND 9007199254740991);

-- The result and the jackpot are written ONCE (CLAUDE.md §3 rules 18, 20). V353's assertion, widened:
--   - a round with its result (phase 2) changes none of its result's columns, the jackpot's included;
--   - a jackpot column once set changes no more, the round still open or not (a later sighting can only agree with it).
-- Assert only — it raises, it changes nothing (CLAUDE.md §3.3: a BEFORE trigger has no side effect).
CREATE OR REPLACE FUNCTION game.live_round_assert_result_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.phase = 2
       AND (NEW.phase, NEW.result_raw, NEW.result, NEW.result_at, NEW.result_recorded_at, NEW.bet_type_result, NEW.jackpot_raw,
            NEW.is_jackpot, NEW.round_key, NEW.jackpot_amount, NEW.jackpot_amount_at_result, NEW.jackpot_accumulation)
           IS DISTINCT FROM
           (OLD.phase, OLD.result_raw, OLD.result, OLD.result_at, OLD.result_recorded_at, OLD.bet_type_result, OLD.jackpot_raw,
            OLD.is_jackpot, OLD.round_key, OLD.jackpot_amount, OLD.jackpot_amount_at_result, OLD.jackpot_accumulation) THEN
        RAISE EXCEPTION 'live round %/% already has its Dealer result: it is written once', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (OLD.jackpot_amount IS NOT NULL AND NEW.jackpot_amount IS DISTINCT FROM OLD.jackpot_amount)
       OR (OLD.jackpot_amount_at_result IS NOT NULL AND NEW.jackpot_amount_at_result IS DISTINCT FROM OLD.jackpot_amount_at_result)
       OR (OLD.jackpot_accumulation IS NOT NULL AND NEW.jackpot_accumulation IS DISTINCT FROM OLD.jackpot_accumulation)
       OR (OLD.jackpot_raw IS NOT NULL AND NEW.jackpot_raw IS DISTINCT FROM OLD.jackpot_raw) THEN
        RAISE EXCEPTION 'live round %/%: its jackpot is written once', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- Privileges: unchanged (V352 granted the table, and so its new columns, to platform_app; V355's monitor reader reads named columns).
