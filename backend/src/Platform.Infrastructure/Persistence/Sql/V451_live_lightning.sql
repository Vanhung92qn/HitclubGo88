-- Live core lane, live-core-11 (the owner, 2026-11-18: Roulette C5 435 pays its straight bets by the Dealer's multiplier of the
-- round — the "lightning", Platform.Core.Live.LiveLightning). A C5 Dealer locks its round, then names the round's multipliers: the 101
-- frames from 'locked' on carry them, the 104 result frame never does, each row of the 100 history does. They may come a frame late
-- (Baccarat Long Bảo, capture of 17/11: '{}' on the first 'locked' frame, '{"either_pair":20}' a second later; '{}' on every betting
-- frame), so a lightning is final only beside its round's result: the 101 'result'/'starting' frames and the history carry both.
--
-- Four things change on game.live_round:
--   1. locked_at: when the feed first saw the Dealer's round locked (a lightning table's 101 past 'betting'), the database's clock;
--      written once. No round of ours opens and no bet is taken on a round locked so (the store, and the bet assertion below).
--   2. lightning: NULL — not known (and for every table without lightning); '' — the Dealer named none; else 'key=value,…' in its one
--      form. While the round has no result it is what the pages may show, and may change; it is written with the result — the
--      multipliers of the very frame that brought it — and kept from then on.
--   3. A result beside a lightning ends with '|' and that lightning: a lightning table's result is '<result>|<lightning>'.
--   4. The write-once assertion (V353, V388, V433) covers both; the bet insert assertion (V356) refuses a locked round.

ALTER TABLE game.live_round
    ADD COLUMN locked_at timestamptz,
    ADD COLUMN lightning text,
    -- LiveLightning's one form: values 1 … 10 000 (LiveLightning.MostValue), at most 16 entries and 400 characters (MostLength).
    ADD CONSTRAINT ck_live_round_lightning CHECK (
        lightning IS NULL
        OR (char_length(lightning) <= 400
            AND lightning ~ '^([a-z0-9_:]{1,32}=([1-9][0-9]{0,3}|10000)(,[a-z0-9_:]{1,32}=([1-9][0-9]{0,3}|10000)){0,15})?$')),
    ADD CONSTRAINT ck_live_round_result_carries_lightning CHECK (
        lightning IS NULL OR result_raw IS NULL OR right(result_raw, char_length(lightning) + 1) = '|' || lightning);

-- The write-once assertion, V433's with the two columns folded in: a round with its result changes none of these — its lightning and
-- lock included —; a lock once seen is kept; a lightning, while the round is open, may be shown anew but never taken away. Assert only —
-- it raises, it changes nothing (CLAUDE.md §3.3: a BEFORE trigger has no side effect).
CREATE OR REPLACE FUNCTION game.live_round_assert_result_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.phase = 2
       AND (NEW.phase, NEW.result_raw, NEW.result, NEW.result_at, NEW.result_recorded_at, NEW.bet_type_result, NEW.jackpot_raw,
            NEW.is_jackpot, NEW.round_key, NEW.jackpot_amount, NEW.jackpot_amount_at_result, NEW.jackpot_accumulation, NEW.jackpot_amount_minor,
            NEW.lightning, NEW.locked_at)
           IS DISTINCT FROM
           (OLD.phase, OLD.result_raw, OLD.result, OLD.result_at, OLD.result_recorded_at, OLD.bet_type_result, OLD.jackpot_raw,
            OLD.is_jackpot, OLD.round_key, OLD.jackpot_amount, OLD.jackpot_amount_at_result, OLD.jackpot_accumulation, OLD.jackpot_amount_minor,
            OLD.lightning, OLD.locked_at) THEN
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

    IF (OLD.locked_at IS NOT NULL AND NEW.locked_at IS DISTINCT FROM OLD.locked_at)
       OR (OLD.lightning IS NOT NULL AND NEW.lightning IS NULL) THEN
        RAISE EXCEPTION 'live round %/%: its lock is written once, and its lightning never taken away', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- Every statement that inserts bets or positions (V356's assertion, the lock added): all their rounds are open AND their Dealer round is
-- not locked. Both rows read FOR SHARE: a batch holds them (LiveBetStore.ReadBettingAsync), so a lock recorded beside it waits for it,
-- or it finds the lock there.
CREATE OR REPLACE FUNCTION game.live_assert_written_while_round_open() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status, l.locked_at IS NOT NULL AS locked
          FROM game.live_bet_round AS r
          JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE OF r, l
    LOOP
        IF seen.status <> 1 THEN
            RAISE EXCEPTION 'live round % is no longer open (status %): game.% takes no % for it',
                            seen.id, seen.status, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;

        IF seen.locked THEN
            RAISE EXCEPTION 'live round %: its Dealer has locked the round (its lightning is coming): game.% takes no % for it',
                            seen.id, TG_TABLE_NAME, lower(TG_OP)
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

-- Privileges: unchanged. game.live_round's grants are the table's (V352: the feed updates the new columns); the bet assertion reads
-- game.live_round FOR SHARE as the runtime role, which may (SELECT and UPDATE on the table, V352).
