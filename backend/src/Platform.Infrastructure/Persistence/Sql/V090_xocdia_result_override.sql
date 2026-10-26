-- Admin result control for Xóc Đĩa (set-cầu / auto-thua), P8, LAB. docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2. Mirrors Bầu Cua
-- V046. Xóc Đĩa draws its result at the OPEN (coin1..4 + the commitment's key and md5) and V023's trigger kept it
-- immutable in every transition; this relaxes the trigger so the result may change ONLY in the close transition
-- (status 1 -> 2) — where the admin's set-result and auto-lose are finalised before the client is shown anything — and
-- stays immutable once the round is closed. The game, room, number, min stake and schedule stay immutable always.
--
-- The four coins change WITH their key and md5, so ck_xocdia_round_commitment (md5 = md5(coins|key)) still holds; the
-- client accepts that this revealed md5 differs from the one it was shown at the open (owner, 2026-10-15: set-cầu
-- in-session, MD5 mismatch accepted, like Tài Xỉu / Bầu Cua). Per ROOM: one lease drives all rooms, and the override is
-- keyed by (game_id, room).
--
-- Also grants platform_app UPDATE of the result columns: V023 granted it only INSERT of the coins (at the open) and
-- UPDATE of (status, closed_at, settled_at, voided_at) — so the close could not rewrite the result. Live-safe: a
-- CREATE OR REPLACE of one assert-only trigger function + a column GRANT; no new object, no lock a running round holds.
-- Numbered V090 (above the game branches' V050-V089; Ba Cây's freed range).

CREATE OR REPLACE FUNCTION game.xocdia_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'xocdia round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    -- The game, room, number, min stake and schedule never change, in any transition.
    IF (NEW.game_id, NEW.room, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at,
        NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.room, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at,
        OLD.settles_at, OLD.ends_at) THEN
        RAISE EXCEPTION 'xocdia round % keeps the number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The result (four coins, and the key + md5 of its commitment) may change ONLY at the close (status 1 -> 2) — where
    -- the cryptographic roll and the admin's intervention are finalised before the client is shown anything. It is
    -- immutable once the round is closed. ck_xocdia_round_commitment still forces md5 = md5(coins|key).
    IF (NEW.coin1, NEW.coin2, NEW.coin3, NEW.coin4, NEW.result_key, NEW.md5)
       IS DISTINCT FROM (OLD.coin1, OLD.coin2, OLD.coin3, OLD.coin4, OLD.result_key, OLD.md5)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'xocdia round % keeps its result once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'xocdia round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- The close may now rewrite the result (V023 granted platform_app only the transition columns).
GRANT UPDATE (coin1, coin2, coin3, coin4, result_key, md5) ON game.xocdia_round TO platform_app;
