-- Rong Ho (gid 507) jackpot, model A (docs/THIET-KE-HU.md; docs/THIET-KE-RONG-HO.md section 8), P8, LAB ONLY: a number beside
-- the game in game.jackpot_pool (V031) - no ledger account, no transaction, the reconciliation untouched - that never pops by
-- itself: an operator asks (the worker's jackpot-pop, or the admin page through the function below), and the close of a
-- round no wallet bet in and no result was forced in decides it, sharing it to the virtual table's names on the gate.
--
-- The pool: the owner's numbers of 2026-10-29 (Q7), Loc Thu's as V049 set them - seed 50,000,000, 650 basis points of every
-- round's stakes (the players' and the virtual table's), no cap. Inserted by the migration only: the runtime role may move
-- its amount, never make it or change its seed, rate or cap (V031).
--
-- The admin's ask: a SECURITY DEFINER function the admin host may EXECUTE (it never touches the round or jackpot tables
-- itself), as V047 / V091: it finds the game's round taking bets and writes an operator's ask (game.jackpot_pop, status 1) -
-- the row the worker's jackpot-pop writes. Only the three sides pop (1 Rong, 2 Ho, 3 Hoa; Q5: gold, purple, green); any
-- other gate, a game without a pool, no round taking bets, or an ask already standing for the round returns NULL.
--
-- The ask belongs to jackpot_asker (V140, as Bau Cua's and Xoc Dia's asks), given here the columns of the Rong Ho round it
-- reads; the pool's game and the ask itself (game.jackpot_pop) it has already (V140).
--
-- Live-safe: one row, a new function, grants; no lock a running round holds. Numbered V103 (V100-V102 are the game's),
-- stamped after V140 and Lo De's V130 / V131 (20261029111000).

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (507, 50000000, 50000000, 650, NULL, now());

CREATE FUNCTION game.admin_ask_rongho_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    IF p_gate NOT IN (1, 2, 3) THEN
        RETURN NULL;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN NULL;
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.rongho_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp()
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN NULL;
    END IF;

    INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status)
    VALUES (p_game_id, v_round, v_gn, p_gate, clock_timestamp(), p_by, p_note, 1)
    ON CONFLICT (game_id, round_id) WHERE status IN (1, 2) DO NOTHING
    RETURNING p.id INTO v_id;

    RETURN v_id;
END
$$;

REVOKE ALL ON FUNCTION game.admin_ask_rongho_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_rongho_jackpot(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, gn, game_id, status, closes_at) ON game.rongho_round TO jackpot_asker;
ALTER FUNCTION game.admin_ask_rongho_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;
