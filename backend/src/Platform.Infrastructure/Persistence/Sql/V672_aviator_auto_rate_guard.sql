-- An open bet whose automatic rate the bird reached is paid that rate at the crash, whatever the round: RoundRules.Crash pays it, and
-- Payout.AutoWins says the bird reaches a rate on the crash point itself too (autoRate <= crashRate). V670 lets Classic's open bets lose at
-- a popping round's crash, and no guard held a lost bet to its automatic rate in any round: a bet with an automatic rate of x2 lost in a
-- round that crashed at x1,197.27 (or at x3 without a pop) was written whole, and the reconciliation, which compares the ledger to the
-- bets as written, found nothing wrong (the lead's review of package 1, 2026-12-16).
--
--   * the bet's guard (V670's, whole, one clause added): a bet lost by its round's settlement has no automatic rate, or one above its
--     round's crash. It only raises: BEFORE and without effect of its own (CLAUDE.md section 3.3).
--   * the reconciliation reads the same of every round already written (AviatorReconciliation, AviatorAutoRateReachedIsNeverLost).
--
-- Live-safe: one function replaced (CREATE OR REPLACE keeps its owner, its grants and its trigger); no table is locked or scanned, no row
-- is written.

-- ---------------------------------------------------------------------------------------------------
-- The bet's guard, V670's: a popping round's open bets are paid at the crash by the jackpot where they win there (Sun Phung), and lost by
-- the settlement where they lose there (Classic) — never the other way; and now, in every round, a bet whose automatic rate the bird
-- reached is never lost.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.aviator_bet_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    round game.aviator_round;
BEGIN
    IF (NEW.round_id, NEW.player_id, NEW.login_id, NEW.eid, NEW.stake, NEW.placed_at)
       IS DISTINCT FROM (OLD.round_id, OLD.player_id, OLD.login_id, OLD.eid, OLD.stake, OLD.placed_at) THEN
        RAISE EXCEPTION 'an aviator bet keeps its round, player, login, panel, stake and time'
            USING ERRCODE = 'GAM04';
    END IF;

    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'aviator bet % has left open already (status %)', OLD.id, OLD.status
            USING ERRCODE = 'GAM04';
    END IF;

    SELECT * INTO STRICT round FROM game.aviator_round AS r WHERE r.id = NEW.round_id;

    IF NEW.status = 1 THEN
        -- Only the automatic rate may change, before the crash, while the round can still reach it.
        IF round.status NOT IN (1, 2) OR (round.crash_at IS NOT NULL AND clock_timestamp() >= round.crash_at) THEN
            RAISE EXCEPTION 'aviator bet %: round % takes no change of its rate any more', OLD.id, round.id
                USING ERRCODE = 'GAM04';
        END IF;
    ELSIF NEW.status = 2 THEN
        IF round.flying_at IS NULL OR round.status NOT IN (2, 3) OR NEW.cash_rate > round.crash_rate THEN
            RAISE EXCEPTION 'aviator bet %: a cash-out at % is not in round %''s flight', OLD.id, NEW.cash_rate, round.id
                USING ERRCODE = 'GAM04';
        END IF;

        IF NEW.jackpot THEN
            IF NOT round.jackpot OR round.status <> 3 OR NEW.cash_rate IS DISTINCT FROM round.crash_rate
               OR NOT EXISTS (SELECT 1 FROM game.aviator_version AS v WHERE v.game_id = round.game_id AND v.open_bets_win_on_pop) THEN
                RAISE EXCEPTION 'aviator bet %: only the settlement of a round that popped the jackpot, of a version whose open bets win at its crash, pays a bet at its crash', OLD.id
                    USING ERRCODE = 'GAM04';
            END IF;
        ELSIF NEW.auto IS DISTINCT FROM true AND (round.status <> 2 OR NEW.cashed_at >= round.crash_at OR NEW.cash_rate >= round.crash_rate) THEN
            RAISE EXCEPTION 'aviator bet %: round % has crashed, no hand cashes out', OLD.id, round.id
                USING ERRCODE = 'GAM05';
        END IF;

        IF NEW.auto_rate IS DISTINCT FROM OLD.auto_rate THEN
            RAISE EXCEPTION 'aviator bet %: a cash-out keeps the automatic rate the bet had', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;

        IF NEW.auto AND NEW.auto_rate IS DISTINCT FROM NEW.cash_rate THEN
            RAISE EXCEPTION 'aviator bet %: an automatic cash-out pays its own rate', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;
    ELSIF NEW.status = 3 THEN
        IF round.status <> 3 THEN
            RAISE EXCEPTION 'aviator bet %: lost only by the settlement of its round', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;

        IF round.jackpot
           AND NOT EXISTS (SELECT 1 FROM game.aviator_version AS v WHERE v.game_id = round.game_id AND NOT v.open_bets_win_on_pop) THEN
            RAISE EXCEPTION 'aviator bet %: round % popped the jackpot, where no bet of its version loses', OLD.id, round.id
                USING ERRCODE = 'GAM04';
        END IF;

        -- RoundRules.Crash, Payout.AutoWins: the bird reaches an automatic rate on the crash point itself too.
        IF NEW.auto_rate IS NOT NULL AND NEW.auto_rate <= round.crash_rate THEN
            RAISE EXCEPTION 'aviator bet %: round % crashed at %, at or past its automatic rate %: it is paid, never lost', OLD.id, round.id, round.crash_rate, NEW.auto_rate
                USING ERRCODE = 'GAM04';
        END IF;
    ELSIF NEW.status = 4 THEN
        IF round.status <> 4 THEN
            RAISE EXCEPTION 'aviator bet %: refunded only by the void of its round', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;
    END IF;

    RETURN NEW;
END
$$;
