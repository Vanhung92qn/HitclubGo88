-- Aviator Classic (2506) gets its own numbers and its jackpot (docs/cong/go88/HOP-DONG-AVIATOR.md §4, §8; the lead's answers of
-- 2026-12-14, question 1: x2,000; the plan approved 2026-12-16). Its curve reaches x2,000 (200000), where Sun Phung's (506) stops at x100
-- (10000); a round that does not pop crashes at x900 (90000) at most, and so does the admin's order; a round that pops flies past x1,000
-- and its open bets LOSE at the crash, where Sun Phung's win (the version's AviatorJackpotRule.OpenBetsWinAtCrash).
--
--   * game.aviator_version: what the database must know of each version's rules, one row a game, read by the guards below, by the admin's
--     crash lever and by the reconciliation; the rules themselves are C#'s (Games.Aviator.AviatorVersions), and a test holds the two
--     to each other. No role may change a row: a version's numbers change with a migration.
--   * the three rate CHECKs of the family (the round's crash, the cash-out's rate, the admin's order) go from 10000 to 200000, the
--     ceiling of every version (RateCurve.Ceiling): dropped and added back NOT VALID, in this migration's statements (V671 validates
--     them, without the lock of this one). What each version may reach is the round's guard's to say, from its row.
--   * the round's guard (V203's): a take-off's crash is at most its version's ordinary ceiling, or its curve's cap when it pops; an
--     admin's move in flight at most the ordinary ceiling. A game no version names flies nothing (a brake fails closed, CLAUDE.md §3.2
--     rule 16).
--   * the bet's guard (V203's): a popping round's open bet loses only in a version whose open bets lose at its crash, and is paid at the
--     crash by the jackpot only in one whose open bets win there.
--   * the admin's crash lever (V203's): at most the game's ordinary ceiling; a game no version names is refused ('rate').
--   * Classic's pool: as Sun Phung's (V203) — seed 50,000,000, 650 basis points of every round's stakes, no cap. Its jackpot stays OFF
--     (Jackpot__Games__2506__Enabled unset): no round feeds the pool or decides an ask until an operator turns it on.
--
-- Live-safe: a new table of two rows, a pool row, three CHECKs swapped for wider ones added NOT VALID (the drop and the add take a short
-- ACCESS EXCLUSIVE lock each, no scan), three functions replaced (CREATE OR REPLACE keeps their owners and grants), grants. Sun Phung's
-- rounds, bets and orders keep every value: nothing here writes them.

CREATE TABLE game.aviator_version (
    game_id               smallint PRIMARY KEY,
    -- The highest rate its curve reaches, in whole hundredths: a popping round's crash at most.
    curve_cap             integer  NOT NULL,
    -- The highest crash of a round that does not pop, and of the admin's order.
    ordinary_ceiling      integer  NOT NULL,
    -- A popping round's open bets win at its crash (Sun Phung), or lose there (Classic).
    open_bets_win_on_pop  boolean  NOT NULL,
    CONSTRAINT ck_aviator_version_rates CHECK (curve_cap BETWEEN 101 AND 200000 AND ordinary_ceiling BETWEEN 101 AND curve_cap)
);

INSERT INTO game.aviator_version (game_id, curve_cap, ordinary_ceiling, open_bets_win_on_pop) VALUES
    (506, 10000, 10000, true),
    (2506, 200000, 90000, false);

-- Read by the guards as the role whose statement fires them (the runtime role; result_setter, the admin's lever), and by the lever.
GRANT SELECT ON game.aviator_version TO platform_app, result_setter;

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (2506, 50000000, 50000000, 650, NULL, now());

ALTER TABLE game.aviator_round DROP CONSTRAINT ck_aviator_round_crash;
ALTER TABLE game.aviator_round ADD CONSTRAINT ck_aviator_round_crash CHECK (
    crash_rate BETWEEN 100 AND 200000 AND crash_ms >= 0 AND crash_at = flying_at + crash_ms * interval '1 millisecond') NOT VALID;

ALTER TABLE game.aviator_bet DROP CONSTRAINT ck_aviator_bet_won;
ALTER TABLE game.aviator_bet ADD CONSTRAINT ck_aviator_bet_won CHECK (
    cash_rate BETWEEN 100 AND 200000 AND won = floor(stake::numeric * cash_rate / 100)) NOT VALID;

ALTER TABLE game.aviator_crash_order DROP CONSTRAINT ck_aviator_crash_order_rate;
ALTER TABLE game.aviator_crash_order ADD CONSTRAINT ck_aviator_crash_order_rate CHECK (
    crash_rate BETWEEN 100 AND 200000 AND (from_rate IS NULL OR from_rate BETWEEN 100 AND 200000)) NOT VALID;

-- ---------------------------------------------------------------------------------------------------
-- The round's guard, V203's, with the version's numbers: a take-off's crash at most the ordinary ceiling (the curve's cap when it pops),
-- an admin's move at most the ordinary ceiling.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.aviator_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    takes_flight boolean := OLD.status = 2 AND NEW.status = 2 AND OLD.flying_at IS NULL AND NEW.flying_at IS NOT NULL;
    moves_crash  boolean := OLD.status = 2 AND NEW.status = 2 AND OLD.flying_at IS NOT NULL AND NEW.flying_at = OLD.flying_at
                            AND current_user = 'result_setter'
                            AND NOT OLD.jackpot
                            AND OLD.crash_at > clock_timestamp() AND NEW.crash_at > clock_timestamp();
    v_version    game.aviator_version;
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status IN (3, 5))
         OR (OLD.status = 5 AND NEW.status = 4)
         OR takes_flight
         OR moves_crash) THEN
        RAISE EXCEPTION 'aviator round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.opens_at, NEW.closes_at, NEW.flies_at, NEW.ends_at, NEW.crash_to_end_ms, NEW.script_seed)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.opens_at, OLD.closes_at, OLD.flies_at, OLD.ends_at, OLD.crash_to_end_ms, OLD.script_seed) THEN
        RAISE EXCEPTION 'aviator round % keeps the number, schedule and seed it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The jackpot is the take-off's to say, once; a popping round's rest is longer, and no other round's rest ever changes.
    IF NEW.jackpot IS DISTINCT FROM OLD.jackpot AND NOT (takes_flight AND NEW.jackpot) THEN
        RAISE EXCEPTION 'aviator round % is marked popping only at its take-off', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.rest_ms IS DISTINCT FROM OLD.rest_ms
       AND NOT (takes_flight AND NEW.jackpot AND NEW.rest_ms > OLD.rest_ms AND NEW.rest_ms <= OLD.rest_ms + 60000) THEN
        RAISE EXCEPTION 'aviator round % keeps its rest, but a popping round rests longer from its take-off, by a minute at most', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- 🔴 A round takes off popping exactly when its ask popped, in the take-off's own transaction: the runtime role cannot make a round
    -- whose bets all win at the crash out of a round nobody asked to pop, nor fly a popped ask without its five feathers.
    IF takes_flight THEN
        IF NEW.jackpot IS DISTINCT FROM (EXISTS (SELECT 1 FROM game.jackpot_pop AS p
                                                  WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2)) THEN
            RAISE EXCEPTION 'aviator round % takes off popping only with its popped ask, and with it always', OLD.id
                USING ERRCODE = 'GAM02';
        END IF;
    END IF;

    -- 🔴 A crash within its version's numbers: a round that does not pop, and an admin's move, at most the ordinary ceiling (Classic's
    -- x900); a popping round at most its curve's cap. A game no version names flies nothing.
    IF takes_flight OR moves_crash THEN
        SELECT * INTO v_version FROM game.aviator_version AS v WHERE v.game_id = NEW.game_id;
        IF NOT FOUND OR NEW.crash_rate > (CASE WHEN NEW.jackpot THEN v_version.curve_cap ELSE v_version.ordinary_ceiling END) THEN
            RAISE EXCEPTION 'aviator round % of game % cannot crash at %: past what its version lets it', OLD.id, NEW.game_id, NEW.crash_rate
                USING ERRCODE = 'GAM02';
        END IF;
    END IF;

    IF NOT takes_flight AND NOT moves_crash
       AND (NEW.flying_at, NEW.crash_ms, NEW.crash_rate, NEW.crash_at) IS DISTINCT FROM (OLD.flying_at, OLD.crash_ms, OLD.crash_rate, OLD.crash_at) THEN
        RAISE EXCEPTION 'aviator round % keeps its crash once it flies', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF moves_crash AND EXISTS (SELECT 1 FROM game.aviator_bet AS b WHERE b.round_id = NEW.id AND b.status = 2 AND b.cash_rate > NEW.crash_rate) THEN
        RAISE EXCEPTION 'aviator round % paid a cash-out above the crash % it is moved to', OLD.id, NEW.crash_rate
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'aviator round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- The bet's guard, V203's, by the version: a popping round's open bets are paid at the crash by the jackpot where they win there (Sun
-- Phung), and lost by the settlement where they lose there (Classic) — never the other way. BEFORE and without effect of its own
-- (CLAUDE.md section 3.3).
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
    ELSIF NEW.status = 4 THEN
        IF round.status <> 4 THEN
            RAISE EXCEPTION 'aviator bet %: refunded only by the void of its round', OLD.id
                USING ERRCODE = 'GAM04';
        END IF;
    END IF;

    RETURN NEW;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- The crash lever, V203's, at most the game's ordinary ceiling: Sun Phung's x100 as before, Classic's x900.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_set_aviator_crash(p_game_id smallint, p_crash_rate integer, p_crash_ms integer, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_ceiling   integer;
    v_round     bigint;
    v_gn        bigint;
    v_flying_at timestamptz;
    v_from_rate integer;
    v_crash_at  timestamptz;
    v_jackpot   boolean;
    v_clock     timestamptz;
    v_id        bigint;
BEGIN
    SELECT v.ordinary_ceiling INTO v_ceiling FROM game.aviator_version AS v WHERE v.game_id = p_game_id;
    IF p_crash_rate IS NULL OR v_ceiling IS NULL OR p_crash_rate NOT BETWEEN 100 AND v_ceiling OR p_crash_ms IS NULL OR p_crash_ms < 0 THEN
        RETURN jsonb_build_object('refused', 'rate');
    END IF;

    -- 🔴 The lock first: a cash-out paid while this waited is below what the clock reads after it.
    SELECT r.id, r.gn, r.flying_at, r.crash_rate, r.crash_at, r.jackpot INTO v_round, v_gn, v_flying_at, v_from_rate, v_crash_at, v_jackpot
      FROM game.aviator_round AS r
     WHERE r.game_id = p_game_id AND r.status IN (1, 2)
     ORDER BY r.gn DESC
     LIMIT 1
       FOR UPDATE;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF v_flying_at IS NULL THEN
        UPDATE game.aviator_crash_order AS o
           SET status = 3, reason = 'Thay bằng lệnh mới.'
         WHERE o.game_id = p_game_id AND o.status = 1;

        INSERT INTO game.aviator_crash_order AS o (game_id, round_id, kind, crash_rate, created_by, note)
        VALUES (p_game_id, v_round, 1, p_crash_rate, p_by, p_note)
        RETURNING o.id INTO v_id;

        RETURN jsonb_build_object('id', v_id, 'gn', v_gn, 'phase', 'ground');
    END IF;

    IF v_jackpot THEN
        RETURN jsonb_build_object('refused', 'jackpot', 'gn', v_gn);
    END IF;

    v_clock := clock_timestamp();
    -- Past its crash the bird is dead, settled or not: moving it would let a hand that lost cash out.
    IF v_crash_at <= v_clock THEN
        RETURN jsonb_build_object('refused', 'closed', 'gn', v_gn);
    END IF;

    IF v_flying_at + p_crash_ms * interval '1 millisecond' < v_clock + interval '1 second' THEN
        RETURN jsonb_build_object('refused', 'soon', 'gn', v_gn);
    END IF;

    -- The guard reads the clock again, a moment after the one above: the crash may have passed between the two. Dead, as it says.
    BEGIN
        UPDATE game.aviator_round AS r
           SET crash_ms = p_crash_ms, crash_rate = p_crash_rate, crash_at = r.flying_at + p_crash_ms * interval '1 millisecond'
         WHERE r.id = v_round;
    EXCEPTION WHEN SQLSTATE 'GAM01' THEN
        RETURN jsonb_build_object('refused', 'closed', 'gn', v_gn);
    END;

    INSERT INTO game.aviator_crash_order AS o (game_id, round_id, kind, status, crash_rate, from_rate, created_by, applied_at, note)
    VALUES (p_game_id, v_round, 2, 2, p_crash_rate, v_from_rate, p_by, clock_timestamp(), p_note)
    RETURNING o.id INTO v_id;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn, 'phase', 'flight', 'fromRate', v_from_rate);
END
$$;
