-- Ky Lan / Qilin (gid 508): the jackpot, model A version 2 (docs/THIET-KE-HU.md; docs/THIET-KE-QILIN.md section 11; the owner
-- 2026-11-06, Q8), P8, LAB ONLY. The pool is a number beside the game, never itself money: seed 50,000,000, 650 basis points of every
-- round's stakes, no cap. It pops only when an operator asks, on a GATE (0 Chan .. 6 Lam), for the round taking bets: the round's close
-- decides the ask in its own transaction (QilinRoundStore.CloseAsync, after the admin's set result, which comes first and cancels it) -
-- anyone on the gate, a name the virtual table showed or a real player, and the qilin stops on a tile that wins the gate, three gems of
-- it beside; nobody there, and the ask is cancelled with its reason. A pop is shared to everyone on the gate by one rule: the virtual
-- table's names shown, the real players paid by the house through the ledger at the round's settlement (JackpotStore.PayWalletSharesAsync).
--
--   * the pool row (game.jackpot_pool): here, as Sun Rong's came with V230 - it grows and pops only while the jackpot is switched on.
--   * the admin's ask (game.admin_ask_qilin_jackpot, jackpot_asker): the round taking bets, a second from its close at least.
--   * a pop of 508 (GAM02): a gate, laid as three gems of it, by its round's close.
--   * the round's guard: a round closes popping exactly when its ask popped, on the gate its gems show - and never leaves betting any
--     other way with a popped ask. That the stop wins that gate is V290's CHECK (ck_qilin_round_jackpot).
--   * the board shows the pool and the newest asks with what came of them.
--
-- Live-safe: one pool row, a trigger function replaced (CREATE OR REPLACE keeps its trigger), one new trigger, two functions created or
-- replaced (keeping their owners and grants), grants; no lock a running round holds for long.

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (508, 50000000, 50000000, 650, NULL, now());

-- ---------------------------------------------------------------------------------------------------
-- The round's guard, V290's, with the jackpot: on leaving betting, the round pops exactly when its ask popped, on the gate its gems
-- show. The pop is decided first in the close's transaction (game.jackpot_pop), the throw written after it: the runtime role cannot lay
-- three alike over a round nobody asked to pop, nor close (or freeze to void) a round whose ask popped without its pop.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.qilin_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'qilin round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.max_stake, NEW.opens_at, NEW.closes_at, NEW.start_position)
       IS DISTINCT FROM (OLD.game_id, OLD.gn, OLD.min_stake, OLD.max_stake, OLD.opens_at, OLD.closes_at, OLD.start_position) THEN
        RAISE EXCEPTION 'qilin round % keeps the number, the stakes, the start and the close it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The throw, the settlement and the end may change ONLY at the close (1 -> 2): the client is told the throw right after
    -- it, and nothing it was told is ever rewritten.
    IF (NEW.d1, NEW.d2, NEW.d3, NEW.end_position, NEW.gem1, NEW.gem2, NEW.gem3, NEW.jackpot, NEW.source, NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM (OLD.d1, OLD.d2, OLD.d3, OLD.end_position, OLD.gem1, OLD.gem2, OLD.gem3, OLD.jackpot, OLD.source, OLD.settles_at, OLD.ends_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'qilin round % keeps its throw and its schedule once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- 🔴 The jackpot is the close's to say, once, and only with the popped ask of the round, on the gate its gems show.
    IF OLD.status = 1 THEN
        IF NEW.jackpot IS DISTINCT FROM (EXISTS (SELECT 1 FROM game.jackpot_pop AS p
                                                  WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2))
           OR (NEW.jackpot AND NOT EXISTS (SELECT 1 FROM game.jackpot_pop AS p
                                            WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2 AND p.gate = NEW.gem1)) THEN
            RAISE EXCEPTION 'qilin round % pops only with its popped ask, on the gate its gems show, and with it always', OLD.id
                USING ERRCODE = 'GAM02';
        END IF;
    END IF;

    IF OLD.status = 1 AND NEW.status = 2
       AND (NEW.settles_at < NEW.closed_at
            OR NEW.settles_at > NEW.closed_at + interval '1 minute'
            OR NEW.ends_at > NEW.settles_at + interval '1 minute') THEN
        RAISE EXCEPTION 'qilin round % settles after its close and within a minute of it, and ends within a minute of that', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'qilin round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- The guard of a pop of 508 (GAM02, as V233's for 501): a gate (0..6), laid as three gems of it, decided by its round's close - the
-- round still betting in that transaction (its throw is written after the pop) and past its close time. It reads as the role that
-- pops (platform_app reads the rounds, V290); a BEFORE trigger with no side effect (CLAUDE.md section 3.3); another game's pops pass
-- by (the trigger's WHEN).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.qilin_jackpot_assert_pop() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.gate NOT BETWEEN 0 AND 6
       OR NEW.results IS DISTINCT FROM array_fill(NEW.gate, ARRAY[3])
       OR NOT EXISTS (SELECT 1
                        FROM game.qilin_round AS r
                       WHERE r.id = NEW.round_id AND r.game_id = NEW.game_id AND r.status = 1 AND r.closes_at <= clock_timestamp()) THEN
        RAISE EXCEPTION 'qilin jackpot pop % pops a gate (0..6), as three gems of it, only at its round''s close', NEW.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_qilin_jackpot_assert_pop
    BEFORE INSERT OR UPDATE OF status ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.game_id = 508 AND NEW.status = 2)
    EXECUTE FUNCTION game.qilin_jackpot_assert_pop();

-- ---------------------------------------------------------------------------------------------------
-- jackpot ask: the admin host's (backoffice_app may EXECUTE; it never touches the round or the ask itself), as Sun Rong's V233. A
-- gate (0..6) for the round taking bets, a second from its close at least. {"id", "gn"} written, or {"refused": "gate" | "no_pool" |
-- "closed" | "forced" | "standing", "gn"?}: 'forced' when the admin set the round's tile (an order waiting for its close) - the set
-- result comes first. A set made after the ask still comes first: the close cancels the ask with its reason.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_ask_qilin_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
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
    IF p_gate IS NULL OR p_gate NOT BETWEEN 0 AND 6 THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.qilin_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.qilin_result_override AS o WHERE o.game_id = p_game_id AND o.round_id = v_round AND o.status = 1) THEN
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

REVOKE ALL ON FUNCTION game.admin_ask_qilin_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_qilin_jackpot(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, gn, game_id, status, closes_at) ON game.qilin_round TO jackpot_asker;
GRANT SELECT (game_id, round_id, status) ON game.qilin_result_override TO jackpot_asker;
ALTER FUNCTION game.admin_ask_qilin_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------
-- board, V292's, with the jackpot: the pool and the ten newest asks - their gate, what came of them, the real players' shares.
-- Read-only.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.qilin_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH newest AS (
        SELECT r.*
          FROM game.qilin_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT n.gn, n.status,
                       n.opens_at AS "opensAt", n.closes_at AS "closesAt", n.settles_at AS "settlesAt", n.ends_at AS "endsAt",
                       n.closed_at AS "closedAt", n.settled_at AS "settledAt", n.voided_at AS "voidedAt",
                       n.start_position AS "start", n.end_position AS "end", n.d1, n.d2, n.d3, n.gem1, n.gem2, n.gem3, n.jackpot, n.source
                  FROM newest AS n
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM newest AS n
              JOIN game.qilin_round_gate AS g ON g.round_id = n.id
        ), '[]'::jsonb),
        'bets', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'name', p.display_name, 'username', p.username, 'label', p.label, 'gate', b.gate, 'stake', b.stake)
                   ORDER BY b.stake DESC, p.id, b.gate)
              FROM (
                SELECT bet.player_id, bet.gate, sum(bet.amount)::bigint AS stake
                  FROM newest AS n
                  JOIN game.qilin_bet AS bet ON bet.round_id = n.id
                 GROUP BY bet.player_id, bet.gate
              ) AS b
              JOIN identity.player AS p ON p.id = b.player_id
        ), '[]'::jsonb),
        'lever', (
            SELECT to_jsonb(y) FROM (
                SELECT o.kind, o.status, o.tile, o.triple, o.from_tile AS "fromTile", o.created_by AS "createdBy",
                       o.created_at AS "createdAt", o.reason, o.note
                  FROM newest AS n
                  JOIN game.qilin_result_override AS o ON o.round_id = n.id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS y
        ),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.tile, o.triple, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note,
                       (SELECT r.gn FROM game.qilin_round AS r WHERE r.id = o.round_id) AS gn
                  FROM game.qilin_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'autoLose', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'log', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', l.id, 'gn', l.gn, 'kind', l.kind, 'status', l.status, 'tile', l.tile, 'triple', l.triple,
                       'fromTile', l.from_tile, 'createdBy', l.created_by, 'createdAt', l.created_at, 'reason', l.reason, 'note', l.note)
                   ORDER BY l.id DESC)
              FROM (
                SELECT o.id, r.gn, o.kind, o.status, o.tile, o.triple, o.from_tile, o.created_by, o.created_at, o.reason, o.note
                  FROM game.qilin_result_override AS o
                  LEFT JOIN game.qilin_round AS r ON r.id = o.round_id
                 WHERE o.game_id = p_game_id
                 ORDER BY o.id DESC
                 LIMIT 30
              ) AS l
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn, 'start', h.start_position, 'end', h.end_position, 'd1', h.d1, 'd2', h.d2, 'd3', h.d3,
                       'source', h.source, 'jackpot', h.jackpot, 'stake', h.stake, 'returned', h.returned)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.start_position, r.end_position, r.d1, r.d2, r.d3, r.source, r.jackpot,
                       coalesce((SELECT sum(p.stake) FROM game.qilin_round_player AS p WHERE p.round_id = r.id), 0)::bigint AS stake,
                       coalesce((SELECT sum(p.returned) FROM game.qilin_round_player AS p WHERE p.round_id = r.id), 0)::bigint AS returned
                  FROM game.qilin_round AS r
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
                                      'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'askedBy', a.asked_by,
                                      'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                                      'note', a.note, 'shares', a.shares, 'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.gate, k.status, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount, k.note,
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

-- The pool, the asks and their shares, for the board (as V203 grants them to the same role; repeated here so this file stands alone).
GRANT SELECT (game_id, amount, seed, contribution_bps) ON game.jackpot_pool TO admin_board_reader;
GRANT SELECT (id, game_id, round_id, gn, gate, asked_by, asked_at, status, decided_at, reason, amount, note) ON game.jackpot_pop TO admin_board_reader;
GRANT SELECT (pop_id, wallet, won) ON game.jackpot_share TO admin_board_reader;
