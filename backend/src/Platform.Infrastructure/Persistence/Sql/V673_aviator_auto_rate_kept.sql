-- A bet leaving open keeps its automatic rate (the lead's review of package 2, 2026-12-16). V672 holds a lost bet to its automatic
-- rate by reading NEW.auto_rate, and only a cash-out kept the rate it had (V200's clause, status 2): a statement that writes a bet lost
-- and clears its rate (or moves it past the crash) in the same UPDATE passed the guard, and the reconciliation, which reads the rate as
-- written, found nothing either — both layers slipped together. The runtime role holds UPDATE (auto_rate) (V200_aviator.sql:281) for
-- the open bet's change of rate; no code writes it otherwise (AviatorRoundStore writes auto_rate only WHERE status = open), so this was
-- a hole, not a fault running.
--
--   * the bet's guard (V672's, whole): the rate is fixed once the bet leaves open — cashed out, lost or refunded —, one clause for
--     every status but open; the cash-out's own clause of it goes, the new one holds it. It only raises: BEFORE and without effect of
--     its own (CLAUDE.md section 3.3).
--
-- Live-safe: one function replaced (CREATE OR REPLACE keeps its owner, its grants and its trigger); no table is locked or scanned, no
-- row is written.

-- ---------------------------------------------------------------------------------------------------
-- The bet's guard, V672's, with its automatic rate fixed when the bet leaves open: a popping round's open bets are paid at the crash by
-- the jackpot where they win there (Sun Phung), and lost by the settlement where they lose there (Classic) — never the other way; in
-- every round, a bet whose automatic rate the bird reached is never lost; and that rate is the one the bet was placed or changed with.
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

    -- A bet leaving open keeps the automatic rate it had, whichever way it leaves: the clauses below read it from the row being written,
    -- and the reconciliation reads it as written — a rate cleared or moved in the statement that writes the bet lost would pass both.
    IF NEW.status <> 1 AND NEW.auto_rate IS DISTINCT FROM OLD.auto_rate THEN
        RAISE EXCEPTION 'aviator bet %: a bet leaving open keeps the automatic rate it had', OLD.id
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
