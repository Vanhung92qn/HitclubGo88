-- Roulette (gid 427) jackpot, model A (docs/THIET-KE-HU.md; docs/THIET-KE-ROULETTE.md section 4.15), P8, LAB ONLY: a number beside the game in game.jackpot_pool (V031) - no ledger account, no
-- transaction, the reconciliation untouched - that never pops by itself: an operator asks (the worker's jackpot-pop, or the admin page through the function below), and the close of a round decides it,
-- sharing it to the virtual table's names on the gate.
--
-- The pool: the owner's numbers of 2026-11-01 (Q4) - seed 50,000,000, 50 basis points of every round's stakes (the players' and the virtual table's), no cap. Inserted by the migration only: the runtime role
-- may move its amount, never make it or change its seed, rate or cap (V031).
--
-- The gate of an ask is a NUMBER's straight gate, 1 to 37 (number + 1): the Wealth God's gold lies on single numbers (the rules page; GameDefine3959.ts). ck_jackpot_pop_gate, 0 to 31 until now, takes them.
--
-- The admin's ask: a SECURITY DEFINER function the admin host may EXECUTE, as Rong Ho's (V104), answering in jsonb: {"id", "gn"}, or {"refused", "gn"?}. Refused on a gate a wallet holds a stake on, or a round
-- whose number the admin set: the owner's rule of 2026-10-29 for Rong Ho, the same here. The ask belongs to jackpot_asker (V140), given here the columns it reads.
--
-- Live-safe: one row, a CHECK widened on a table of a few rows, a new function, grants; no lock a running round holds.

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (427, 50000000, 50000000, 50, NULL, now());

ALTER TABLE game.jackpot_pop
    DROP CONSTRAINT ck_jackpot_pop_gate,
    ADD CONSTRAINT ck_jackpot_pop_gate CHECK (gate BETWEEN 0 AND 37);

CREATE FUNCTION game.admin_ask_roulette_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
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
    IF p_gate NOT BETWEEN 1 AND 37 THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.roulette_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.roulette_round_gate AS g WHERE g.round_id = v_round AND g.gate = p_gate AND g.stake > 0) THEN
        RETURN jsonb_build_object('refused', 'wallet', 'gn', v_gn);
    END IF;

    IF EXISTS (SELECT 1 FROM game.roulette_result_override AS o WHERE o.game_id = p_game_id AND o.status = 1) THEN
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

REVOKE ALL ON FUNCTION game.admin_ask_roulette_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_roulette_jackpot(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, gn, game_id, status, closes_at) ON game.roulette_round TO jackpot_asker;
GRANT SELECT (round_id, gate, stake) ON game.roulette_round_gate TO jackpot_asker;
GRANT SELECT (game_id, status) ON game.roulette_result_override TO jackpot_asker;
ALTER FUNCTION game.admin_ask_roulette_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;
