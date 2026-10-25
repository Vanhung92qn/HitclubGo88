-- Admin result control for Bầu Cua (set-result / auto-lose, docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2, LAB). The game host
-- forces a round's result at the CLOSE — the least-money animals for auto-lose, or the admin's chosen animals for
-- set-result — like Tài Xỉu writes its dice at the close. Bầu Cua draws its result at the OPEN and V021/V032's trigger
-- kept it immutable; this relaxes the trigger so the result (and Lộc Thú's reels) may change ONLY in the close transition
-- (status 1 -> 2), and stays immutable once the round is closed (2 -> 3, 5 -> 4): a settled or voided result is never
-- rewritten. The application controls WHEN a close rewrites it — only while public sign-up is closed, by the game host
-- (platform_app already holds UPDATE on the dice/reels, V032). The schedule and the frozen time stay immutable always.
--
-- This subsumes V032's jackpot-only exception (a pop is itself a 1 -> 2 change). Assert-only, no new object, no lock a
-- running round holds: a CREATE OR REPLACE of one trigger function. Numbered V046 (V044/V045 result_control + percent dial).

CREATE OR REPLACE FUNCTION game.baucua_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'baucua round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    -- The game, number, min stake and schedule never change, in any transition.
    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at,
        NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at,
        OLD.ends_at) THEN
        RAISE EXCEPTION 'baucua round % keeps the number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The result (three dice, and Lộc Thú's reels) may change ONLY at the close (status 1 -> 2) — where the cryptographic
    -- roll, a jackpot pop, and the admin's intervention are all finalised before the client is shown anything. It is
    -- immutable once the round is closed.
    IF (NEW.die1, NEW.die2, NEW.die3, NEW.reel1, NEW.reel2) IS DISTINCT FROM (OLD.die1, OLD.die2, OLD.die3, OLD.reel1, OLD.reel2)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'baucua round % keeps its result once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'baucua round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;
