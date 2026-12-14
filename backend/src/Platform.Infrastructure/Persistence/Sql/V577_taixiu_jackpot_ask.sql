-- Tai Xiu (100): the admin's ask that a round pop its virtual jackpot, and the pool as the admin's board reads it (docs/THIET-KE-HU.md
-- section 13.8, LAB ONLY; Pha 3 step 4b, C4a). The pool row is V576's; the round's close decides an ask (TaiXiuRoundStore.CloseAsync,
-- in the close's transaction) and pays a real player's share before the round's settlement. V577: the migration number the lead
-- assigned; its stamp (20261212222000) sorts after every stamp of main when it was written (20261212221000, V576's).
--
-- Both functions are SECURITY DEFINER and belong to the NOLOGIN roles of V140 (jackpot_asker for the ask, admin_board_reader for the
-- read), with only the columns they read granted to them: backoffice_app may EXECUTE them and reads or writes none of these tables
-- itself. The admin host refuses before either when the game's jackpot switch is off (JackpotPopAdmin, JackpotSwitch).
--
-- On EVERY database, Sunwin's too (CLAUDE.md section 9): a database whose Tai Xiu jackpot is off has the functions and never runs them.
--
-- The pool's numbers, the owner's decision of 2026-12-14 (docs/THIET-KE-HU.md section 13.8): seed 50,000,000, 100 basis points of what
-- both sides matched (the crowd's and the bots' too: TaiXiuJackpotRule.ContributionBase, as C4a wrote it), no cap. They replace the
-- lane's proposal V576 brought (1,000,000,000 / 100 / cap 50,000,000,000; V576 ran on every database and is not edited). A row no round
-- has added to yet (last_round_id 0: the jackpot is off on every portal) starts again at the new seed; one a round has grown keeps its
-- amount (never below the seed: ck_jackpot_pool_amount). The precedents: V235 (Sun Rong), V049 (Bau Cua). The pool is a number shown
-- beside the game, not money (V031, V576): no ledger account moves. No trigger is on game.jackpot_pool; a close reads the row FOR UPDATE
-- (JackpotStore), so this update and a close beside it take turns on the row.
--
-- Live-safe: two new functions, column grants and one row's numbers; no table altered, nothing a running round reads or holds is locked
-- for long.

UPDATE game.jackpot_pool
   SET seed = 50000000, contribution_bps = 100, cap = NULL,
       amount = CASE WHEN last_round_id = 0 THEN 50000000 ELSE GREATEST(amount, 50000000) END,
       updated_at = clock_timestamp()
 WHERE game_id = 100;

-- ---------------------------------------------------------------------------------------------------
-- jackpot ask: gate 1 (Tai) or 2 (Xiu), the side's number. {"id", "gn"} written - gn is the round's session (sid) -, or {"refused":
-- "gate" | "no_pool" | "closed" | "forced" | "standing", "gn"?}: 'forced' while a set result (game.taixiu_result_override, V037)
-- waits for the next close - the set result first (THIET-KE-HU section 7); 'closed' when no round takes bets for one more second.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_ask_taixiu_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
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
    IF p_gate IS NULL OR p_gate NOT IN (1, 2) THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.sid INTO v_round, v_gn
      FROM game.round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.sid DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.taixiu_result_override AS o WHERE o.game_id = p_game_id AND o.status = 1) THEN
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

REVOKE ALL ON FUNCTION game.admin_ask_taixiu_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_taixiu_jackpot(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, sid, game_id, status, closes_at) ON game.round TO jackpot_asker;
GRANT SELECT (game_id, status) ON game.taixiu_result_override TO jackpot_asker;
ALTER FUNCTION game.admin_ask_taixiu_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------
-- the board's pool: what it shows, its seed, rate and cap, and the newest ten asks with what came of them - how many names shared a
-- pop, how many of them real players, what those were paid. Null for a game with no pool.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.taixiu_admin_jackpot(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'amount', j.amount, 'seed', j.seed, 'contributionBps', j.contribution_bps, 'cap', j.cap,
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
     WHERE j.game_id = p_game_id;
$$;

REVOKE ALL ON FUNCTION game.taixiu_admin_jackpot(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.taixiu_admin_jackpot(smallint) TO backoffice_app;

-- The pool, the asks and their shares (as V203, V233 and V234 grant them to the same role; repeated here so this file stands alone).
GRANT SELECT (game_id, amount, seed, contribution_bps, cap) ON game.jackpot_pool TO admin_board_reader;
GRANT SELECT (id, game_id, round_id, gn, gate, asked_by, asked_at, status, decided_at, reason, amount, note) ON game.jackpot_pop TO admin_board_reader;
GRANT SELECT (pop_id, wallet, won) ON game.jackpot_share TO admin_board_reader;
ALTER FUNCTION game.taixiu_admin_jackpot(smallint) OWNER TO admin_board_reader;
