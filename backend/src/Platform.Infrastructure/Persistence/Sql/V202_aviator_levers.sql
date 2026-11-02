-- Aviator (gid 506): the admin's levers on the crash point, P8, LAB (docs/THIET-KE-AVIATOR.md section 15, the owner 2026-11-02). A
-- legitimate virtual-coin sandbox control (sign-up closed, the only real player is the owner).
--
-- set before the flight: an order names the round taking bets or taking off, and only that round's take-off applies it
--   (AviatorRoundStore.FlyAsync, under the round's lock); the take-off of any other round cancels it with a reason.
-- moved in flight: game.admin_set_aviator_crash, under the round's row FOR UPDATE, so it excludes every cash-out (FOR SHARE) and
--   the settlement (an UPDATE of the row), then reads the database's clock AFTER it has the lock, and refuses a point less than a
--   second ahead of the bird. 🔴 So every cash-out already paid stays below the new point, and a settlement decided by crash_at
--   reads the point as it now stands.
-- auto-lose: the shared game.result_control dial; the take-off writes what it did here.
-- board: game.aviator_admin_table, read-only, for the admin page: the only place a live round's crash leaves the host before it
--   happens.
--
-- 🔴 The trigger is relaxed for result_setter alone: the runtime role, which writes the crash at take-off, still cannot move it.
-- Live-safe: a new table of a few rows, a function replaced, new functions and grants; no lock a running round holds.
-- Money never moves here: a moved crash only changes when the settlement may run and at what rate.

-- ---------------------------------------------------------------------------------------------------
-- The orders: one row a lever pulled. Kept when its round is compacted away (round_id names it, no foreign key), as Rong Ho's.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.aviator_crash_order (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL,
    round_id    bigint      NOT NULL,
    -- 1 set before the flight - 2 moved in flight - 3 auto-lose at take-off.
    kind        smallint    NOT NULL,
    -- 1 pending - 2 applied - 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    crash_rate  integer     NOT NULL,
    -- What the round would have crashed at: known once applied.
    from_rate   integer,
    created_by  text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    applied_at  timestamptz,
    reason      text,
    note        text,
    CONSTRAINT ck_aviator_crash_order_kind CHECK (kind IN (1, 2, 3)),
    CONSTRAINT ck_aviator_crash_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_aviator_crash_order_rate CHECK (crash_rate BETWEEN 100 AND 10000 AND (from_rate IS NULL OR from_rate BETWEEN 100 AND 10000)),
    -- Only an order set before the flight ever waits; an applied one says what it replaced and when.
    CONSTRAINT ck_aviator_crash_order_pending CHECK (status <> 1 OR kind = 1),
    CONSTRAINT ck_aviator_crash_order_applied CHECK ((status = 2) = (applied_at IS NOT NULL) AND (status = 2) = (from_rate IS NOT NULL)),
    CONSTRAINT ck_aviator_crash_order_reason CHECK (reason IS NULL OR (status = 3 AND length(reason) <= 500)),
    CONSTRAINT ck_aviator_crash_order_note CHECK (note IS NULL OR length(note) <= 500)
);

-- One order waits per game: a new one replaces it.
CREATE UNIQUE INDEX uq_aviator_crash_order_pending ON game.aviator_crash_order (game_id) WHERE status = 1;

-- A round's orders, newest first: the board; and the log, newest first.
CREATE INDEX ix_aviator_crash_order_round ON game.aviator_crash_order (round_id, id DESC);
CREATE INDEX ix_aviator_crash_order_game ON game.aviator_crash_order (game_id, id DESC);

-- An order only ever leaves pending, once, and says nothing new after. Assert-only, no side effect.
CREATE FUNCTION game.aviator_crash_order_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT (OLD.status = 1 AND NEW.status IN (2, 3)) THEN
        RAISE EXCEPTION 'aviator crash order % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.round_id, NEW.kind, NEW.crash_rate, NEW.created_by, NEW.created_at, NEW.note)
       IS DISTINCT FROM (OLD.game_id, OLD.round_id, OLD.kind, OLD.crash_rate, OLD.created_by, OLD.created_at, OLD.note) THEN
        RAISE EXCEPTION 'aviator crash order % keeps what it asked', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_aviator_crash_order_assert_update
    BEFORE UPDATE ON game.aviator_crash_order
    FOR EACH ROW EXECUTE FUNCTION game.aviator_crash_order_assert_update();

-- ---------------------------------------------------------------------------------------------------
-- The round's guard, V200's, and one more way through: result_setter moves the crash of a round in flight, from a point not yet
-- passed to a point not yet reached, above every cash-out already paid. Everybody else still finds it written once.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.aviator_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    takes_flight boolean := OLD.status = 2 AND NEW.status = 2 AND OLD.flying_at IS NULL AND NEW.flying_at IS NOT NULL;
    moves_crash  boolean := OLD.status = 2 AND NEW.status = 2 AND OLD.flying_at IS NOT NULL AND NEW.flying_at = OLD.flying_at
                            AND current_user = 'result_setter'
                            AND OLD.crash_at > clock_timestamp() AND NEW.crash_at > clock_timestamp();
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status IN (3, 5))
         OR (OLD.status = 5 AND NEW.status = 4)
         OR takes_flight
         OR moves_crash) THEN
        RAISE EXCEPTION 'aviator round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.opens_at, NEW.closes_at, NEW.flies_at, NEW.ends_at, NEW.crash_to_end_ms, NEW.rest_ms, NEW.script_seed)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.opens_at, OLD.closes_at, OLD.flies_at, OLD.ends_at, OLD.crash_to_end_ms, OLD.rest_ms, OLD.script_seed) THEN
        RAISE EXCEPTION 'aviator round % keeps the number, schedule and seed it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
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
-- set: the live round, under its lock. In flight the crash moves now; before it, the order waits for the take-off, replacing the
-- game's pending one. {"id", "gn", "phase": "ground" | "flight", "fromRate"?} written, or {"refused": "rate" | "closed" | "soon",
-- "gn"?}. crash_ms is the curve's for the rate: C#'s (RateCurve.MsOf). backoffice_app alone may EXECUTE it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_aviator_crash(p_game_id smallint, p_crash_rate integer, p_crash_ms integer, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round     bigint;
    v_gn        bigint;
    v_flying_at timestamptz;
    v_from_rate integer;
    v_crash_at  timestamptz;
    v_clock     timestamptz;
    v_id        bigint;
BEGIN
    IF p_crash_rate IS NULL OR p_crash_rate NOT BETWEEN 100 AND 10000 OR p_crash_ms IS NULL OR p_crash_ms < 0 THEN
        RETURN jsonb_build_object('refused', 'rate');
    END IF;

    -- 🔴 The lock first: a cash-out paid while this waited is below what the clock reads after it.
    SELECT r.id, r.gn, r.flying_at, r.crash_rate, r.crash_at INTO v_round, v_gn, v_flying_at, v_from_rate, v_crash_at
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

REVOKE ALL ON FUNCTION game.admin_set_aviator_crash(smallint, integer, integer, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_aviator_crash(smallint, integer, integer, text, text) TO backoffice_app;

GRANT SELECT (id, game_id, gn, status, flying_at, crash_ms, crash_rate, crash_at), UPDATE (crash_ms, crash_rate, crash_at) ON game.aviator_round TO result_setter;
GRANT SELECT (round_id, status, cash_rate) ON game.aviator_bet TO result_setter;
GRANT SELECT (id, game_id, status),
      INSERT (game_id, round_id, kind, status, crash_rate, from_rate, created_by, applied_at, note),
      UPDATE (status, reason) ON game.aviator_crash_order TO result_setter;
ALTER FUNCTION game.admin_set_aviator_crash(smallint, integer, integer, text, text) OWNER TO result_setter;

-- The admin host only cancels what waits; the game host applies, cancels another round's, and writes what auto-lose did.
GRANT SELECT (id, game_id, status), UPDATE (status, reason) ON game.aviator_crash_order TO backoffice_app;
GRANT SELECT ON game.aviator_crash_order TO platform_app;
GRANT INSERT (game_id, round_id, kind, status, crash_rate, from_rate, created_by, applied_at),
      UPDATE (status, from_rate, applied_at, reason) ON game.aviator_crash_order TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- board: the newest round whatever its status, its crash once it flies, its bets with their players, what waits, the round's
-- newest lever, the dial, the log and the settled rounds. Read-only. 🔴 The one place a live round's crash leaves the host.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.aviator_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH newest AS (
        SELECT r.*
          FROM game.aviator_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT n.gn, n.status,
                       n.opens_at AS "opensAt", n.closes_at AS "closesAt", n.flies_at AS "fliesAt",
                       n.flying_at AS "flyingAt", n.crash_rate AS "crashRate", n.crash_ms AS "crashMs", n.crash_at AS "crashAt",
                       n.settled_at AS "settledAt", n.voided_at AS "voidedAt",
                       n.crash_to_end_ms AS "crashToEndMs", n.rest_ms AS "restMs"
                  FROM newest AS n
            ) AS x
        ),
        'bets', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', b.id, 'name', p.display_name, 'username', p.username, 'label', p.label, 'panel', b.eid,
                       'stake', b.stake, 'autoRate', b.auto_rate, 'status', b.status, 'cashRate', b.cash_rate, 'won', b.won, 'auto', b.auto)
                   ORDER BY b.id)
              FROM newest AS n
              JOIN game.aviator_bet AS b ON b.round_id = n.id
              JOIN identity.player AS p ON p.id = b.player_id
        ), '[]'::jsonb),
        'lever', (
            SELECT to_jsonb(y) FROM (
                SELECT o.kind, o.status, o.crash_rate AS "crashRate", o.from_rate AS "fromRate", o.created_by AS "createdBy",
                       o.created_at AS "createdAt", o.reason, o.note
                  FROM newest AS n
                  JOIN game.aviator_crash_order AS o ON o.round_id = n.id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS y
        ),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.crash_rate AS "crashRate", o.created_by AS "createdBy", o.created_at AS "createdAt", o.note,
                       (SELECT r.gn FROM game.aviator_round AS r WHERE r.id = o.round_id) AS gn
                  FROM game.aviator_crash_order AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'autoLose', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'log', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', l.id, 'gn', l.gn, 'kind', l.kind, 'status', l.status, 'crashRate', l.crash_rate, 'fromRate', l.from_rate,
                       'createdBy', l.created_by, 'createdAt', l.created_at, 'reason', l.reason, 'note', l.note)
                   ORDER BY l.id DESC)
              FROM (
                SELECT o.id, r.gn, o.kind, o.status, o.crash_rate, o.from_rate, o.created_by, o.created_at, o.reason, o.note
                  FROM game.aviator_crash_order AS o
                  LEFT JOIN game.aviator_round AS r ON r.id = o.round_id
                 WHERE o.game_id = p_game_id
                 ORDER BY o.id DESC
                 LIMIT 30
              ) AS l
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'crashRate', h.crash_rate, 'stake', h.stake, 'won', h.won, 'steered', h.steered) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.crash_rate,
                       coalesce((SELECT sum(b.stake) FROM game.aviator_bet AS b WHERE b.round_id = r.id), 0)::bigint AS stake,
                       coalesce((SELECT sum(b.won) FROM game.aviator_bet AS b WHERE b.round_id = r.id), 0)::bigint AS won,
                       EXISTS (SELECT 1 FROM game.aviator_crash_order AS o WHERE o.round_id = r.id AND o.status = 2) AS steered
                  FROM game.aviator_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 60
              ) AS h
        ), '[]'::jsonb)
    );
$$;

REVOKE ALL ON FUNCTION game.aviator_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.aviator_admin_table(smallint) TO backoffice_app;

GRANT SELECT ON game.aviator_crash_order TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;
ALTER FUNCTION game.aviator_admin_table(smallint) OWNER TO admin_board_reader;
