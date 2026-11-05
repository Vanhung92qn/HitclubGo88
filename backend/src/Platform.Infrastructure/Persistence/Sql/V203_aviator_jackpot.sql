-- Aviator (gid 506): the jackpot, model A version 2 (docs/THIET-KE-HU.md; docs/THIET-KE-AVIATOR.md section 17), P8, LAB ONLY. A
-- number beside the game in game.jackpot_pool (V031), never itself money, that pops only when an operator asks: the round's
-- take-off decides the ask, in its own transaction, and a round that pops shows five feathers, lets no bet lose (every bet the bird
-- did not carry to its automatic rate wins at the crash, as the client draws it) and is shared to everyone who bet in it - the
-- virtual table's names shown, the real players paid by the house through the ledger (JackpotStore.PayWalletSharesAsync).
--
--   * the pool: seed 50,000,000, 650 basis points of every round's stakes (the players' and the virtual table's), no cap - Rong Ho's
--     and Loc Thu's numbers (section 17, J1). The runtime role may move its amount, never make it or change its seed, rate or cap.
--   * game.aviator_round.jackpot: the round pops - written at take-off, with the crash, and never after; its rest grows then (the
--     client rests tFS + tfjp after a popping round's end).
--   * game.aviator_bet.jackpot: a bet won at the crash because its round popped. Only there, only by the settlement, only at the
--     crash, never by the server's automatic cash-out. A popping round loses no bet.
--   * the admin's ask (game.admin_ask_aviator_jackpot, jackpot_asker): the round taking bets, gate 0 (every bet of the round).
--   * the admin's crash lever refuses a popping round in flight ('jackpot'); the board shows the pool and the asks.
--
-- Live-safe: two columns with constant defaults (no rewrite), a CHECK added NOT VALID then validated, functions replaced (CREATE OR
-- REPLACE keeps their owners and grants), one new function, grants; no lock a running round holds for long.

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (506, 50000000, 50000000, 650, NULL, now());

ALTER TABLE game.aviator_round ADD COLUMN jackpot boolean NOT NULL DEFAULT false;
ALTER TABLE game.aviator_bet ADD COLUMN jackpot boolean NOT NULL DEFAULT false;

-- A bet the jackpot paid is a cash-out, at the crash, by no hand and no automatic rate.
ALTER TABLE game.aviator_bet ADD CONSTRAINT ck_aviator_bet_jackpot CHECK (NOT jackpot OR (status = 2 AND NOT auto)) NOT VALID;
ALTER TABLE game.aviator_bet VALIDATE CONSTRAINT ck_aviator_bet_jackpot;

GRANT UPDATE (jackpot, rest_ms) ON game.aviator_round TO platform_app;
GRANT UPDATE (jackpot) ON game.aviator_bet TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The round's guard, V202's, with the jackpot: the take-off may mark the round popping and lengthen its rest (only then, only
-- longer); nothing else ever changes either; a popping round's crash never moves.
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
-- The bet's guard, V200's, with the jackpot: a bet the jackpot pays is the settlement's, of a popping round, at its crash; a popping
-- round loses none. BEFORE and without effect of its own (CLAUDE.md section 3.3).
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
            IF NOT round.jackpot OR round.status <> 3 OR NEW.cash_rate IS DISTINCT FROM round.crash_rate THEN
                RAISE EXCEPTION 'aviator bet %: only the settlement of a round that popped the jackpot pays a bet at its crash', OLD.id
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

        IF round.jackpot THEN
            RAISE EXCEPTION 'aviator bet %: round % popped the jackpot, where no bet loses', OLD.id, round.id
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
-- jackpot ask: the admin host's (backoffice_app may EXECUTE; it never touches the round or the ask itself), as Rong Ho's V270. Gate
-- 0 alone: a pop is every bet of the round. {"id", "gn"} written, or {"refused": "gate" | "no_pool" | "closed" | "forced" |
-- "standing", "gn"?}: 'forced' when the admin set the round's crash (an order waiting for its take-off) - the set result first.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_ask_aviator_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    IF p_gate IS DISTINCT FROM 0 THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.aviator_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.aviator_crash_order AS o WHERE o.game_id = p_game_id AND o.round_id = v_round AND o.status = 1) THEN
        RETURN jsonb_build_object('refused', 'forced', 'gn', v_gn);
    END IF;

    INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status)
    VALUES (p_game_id, v_round, v_gn, p_gate, clock_timestamp(), p_by, p_note, 1)
    ON CONFLICT (game_id, round_id) WHERE status IN (1, 2) DO NOTHING
    RETURNING p.id INTO v_id;
    IF v_id IS NULL THEN
        RETURN jsonb_build_object('refused', 'standing', 'gn', v_gn);
    END IF;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

REVOKE ALL ON FUNCTION game.admin_ask_aviator_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_aviator_jackpot(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, gn, game_id, status, closes_at) ON game.aviator_round TO jackpot_asker;
GRANT SELECT (game_id, round_id, status) ON game.aviator_crash_order TO jackpot_asker;
ALTER FUNCTION game.admin_ask_aviator_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------
-- the crash lever, V202's, refusing a popping round in flight: its five feathers come before a floor the crash keeps.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_set_aviator_crash(p_game_id smallint, p_crash_rate integer, p_crash_ms integer, p_by text, p_note text)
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
    v_jackpot   boolean;
    v_clock     timestamptz;
    v_id        bigint;
BEGIN
    IF p_crash_rate IS NULL OR p_crash_rate NOT BETWEEN 100 AND 10000 OR p_crash_ms IS NULL OR p_crash_ms < 0 THEN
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

GRANT SELECT (jackpot) ON game.aviator_round TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- board, V202's, with the jackpot: the round's and each bet's mark, the pool, the newest asks with what came of them, and which
-- settled rounds popped. Read-only.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.aviator_admin_table(p_game_id smallint)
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
                       n.crash_to_end_ms AS "crashToEndMs", n.rest_ms AS "restMs", n.jackpot
                  FROM newest AS n
            ) AS x
        ),
        'bets', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', b.id, 'name', p.display_name, 'username', p.username, 'label', p.label, 'panel', b.eid,
                       'stake', b.stake, 'autoRate', b.auto_rate, 'status', b.status, 'cashRate', b.cash_rate, 'won', b.won, 'auto', b.auto,
                       'jackpot', b.jackpot)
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
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'crashRate', h.crash_rate, 'stake', h.stake, 'won', h.won, 'steered', h.steered,
                                                'jackpot', h.jackpot) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.crash_rate, r.jackpot,
                       coalesce((SELECT sum(b.stake) FROM game.aviator_bet AS b WHERE b.round_id = r.id), 0)::bigint AS stake,
                       coalesce((SELECT sum(b.won) FROM game.aviator_bet AS b WHERE b.round_id = r.id), 0)::bigint AS won,
                       EXISTS (SELECT 1 FROM game.aviator_crash_order AS o WHERE o.round_id = r.id AND o.status = 2) AS steered
                  FROM game.aviator_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 60
              ) AS h
        ), '[]'::jsonb),
        'jackpot', (
            SELECT jsonb_build_object(
                       'amount', j.amount, 'seed', j.seed, 'contributionBps', j.contribution_bps,
                       'asks', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'status', a.status, 'askedBy', a.asked_by, 'askedAt', a.asked_at,
                                      'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount, 'note', a.note,
                                      'shares', a.shares, 'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.status, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount, k.note,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id) AS shares,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS real_shares,
                                      (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet)::bigint AS real_paid
                                 FROM game.jackpot_pop AS k
                                WHERE k.game_id = p_game_id
                                ORDER BY k.id DESC
                                LIMIT 10
                             ) AS a
                       ), '[]'::jsonb))
              FROM game.jackpot_pool AS j
             WHERE j.game_id = p_game_id
        )
    );
$$;

GRANT SELECT (game_id, amount, seed, contribution_bps) ON game.jackpot_pool TO admin_board_reader;
GRANT SELECT (id, game_id, round_id, gn, gate, asked_by, asked_at, status, decided_at, reason, amount, note) ON game.jackpot_pop TO admin_board_reader;
GRANT SELECT (pop_id, wallet, won) ON game.jackpot_share TO admin_board_reader;
