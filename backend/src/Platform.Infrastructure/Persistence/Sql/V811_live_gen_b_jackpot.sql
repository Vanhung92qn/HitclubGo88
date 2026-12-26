-- V811: the jackpots of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (docs/THIET-KE-HU.md §13.10; the owner 2026-12-26: every jackpot grows by its own
-- portal's rounds and pops only when the admin asks) — the shared jackpot (V031), model A version 2, LAB ONLY: the pool is a number shown
-- beside the game, not money; a real player's share is paid from the house's capital before the round's settlement
-- (JackpotStore.PayWalletSharesAsync), never here. It is NOT the livestream jackpot of 305, 306 and the C5 tables (V389), which shares what
-- the source popped: these two take no pop from a source.
--
--   1. Two pools: seed 50,000,000 each, no cap; 2305 takes 100 ten-thousandths of a round's stakes, as Tài Xỉu 100 (V576), 2306 takes 50, as
--      Xóc Đĩa 2009 (V803). A round adds once, just before its settlement (LiveBetStore.DecidePortalJackpotAsync); a refunded round adds
--      nothing and pops nothing, its ask cancelled by the next round's decision.
--   2. game.admin_ask_live_jackpot(game, gate, by, note) — jackpot_asker. An ask that the round taking bets — a second from its close at
--      least, as every admin ask — pop on a gate of the rules: 1..2 for 2305 (Tài, Xỉu), 1..7 for 2306 (XocDiaLiveSevenGate). The clients'
--      own rules pick the gate apart from the dealer's result (assets/_atlas/TaiXiuLiveFaq.png, XDLiveFaq.png: "chọn ngẫu nhiên 1 trong 7
--      cửa để nổ"). Refused 'gate', 'no_pool', 'closed' (no such round) or 'standing' (the round has an ask); else {id, gn}, gn the dealer's
--      round number. The round is read FOR SHARE, as a bet batch reads it: its close waits for the ask's transaction, and the decision —
--      after the close — finds the ask. FOR SHARE needs UPDATE on a column of the table: jackpot_asker has it on session_id, which no UPDATE
--      changes (V389's trigger refuses it), and the function writes no round. The admin host refuses before the function while the game's
--      jackpot switch is off (JackpotPopAdmin).
--   3. game.live_jackpot_admin_table(game) — admin_board_reader. What the page "Hũ bàn Live" shows: the clock, the newest round (the dealer's
--      result only once ours has settled), the round's real money per gate and its real bettors, the pool and its newest ten asks.
--
-- Cheap on every refresh (the page polls every 2 s): the newest round by ix_live_bet_round_game, its bets and positions by round_id, a
-- handful of real bettors. Live-safe (LiveMigration): two rows, two functions, their grants and owners — nothing a running round locks.

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES
    (2305, 50000000, 50000000, 100, NULL, now()),
    (2306, 50000000, 50000000, 50, NULL, now());

CREATE FUNCTION game.admin_ask_live_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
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
    -- The two games alone: any other gid with a pool has an ask function of its own, on gates of its own.
    IF p_game_id IS NULL OR p_game_id NOT IN (2305, 2306) OR NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    IF p_gate IS NULL OR p_gate NOT BETWEEN 1 AND (CASE p_game_id WHEN 2305 THEN 2 ELSE 7 END) THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    SELECT r.id, r.session_id INTO v_round, v_gn
      FROM game.live_bet_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.id DESC
     LIMIT 1
       FOR SHARE OF r;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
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

REVOKE ALL ON FUNCTION game.admin_ask_live_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_live_jackpot(smallint, smallint, text, text) TO backoffice_app;

-- The pool and the ask's own columns are jackpot_asker's since V140; here the round taking bets, held FOR SHARE.
GRANT SELECT (id, game_id, session_id, status, closes_at) ON game.live_bet_round TO jackpot_asker;
GRANT UPDATE (session_id) ON game.live_bet_round TO jackpot_asker;
ALTER FUNCTION game.admin_ask_live_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;

CREATE FUNCTION game.live_jackpot_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.session_id, r.status, r.opens_at, r.closes_at, r.closed_at, r.settled_at, r.voided_at, r.result_raw
          FROM game.live_bet_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.id DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT jsonb_build_object(
                       'gn', l.session_id, 'status', l.status, 'opensAt', l.opens_at, 'closesAt', l.closes_at, 'closedAt', l.closed_at,
                       'settledAt', l.settled_at, 'voidedAt', l.voided_at, 'result', l.result_raw)
              FROM live AS l
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake, 'players', g.players) ORDER BY g.gate)
              FROM (SELECT b.gate, sum(b.amount)::bigint AS stake, count(DISTINCT b.player_id) AS players
                      FROM game.live_bet AS b
                      JOIN live AS l ON l.id = b.round_id
                     GROUP BY b.gate) AS g
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', lp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'stake', lp.stake,
                       'returned', lp.returned,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', s.gate, 'stake', s.stake) ORDER BY s.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                                     FROM game.live_bet AS b
                                    WHERE b.round_id = lp.round_id AND b.player_id = lp.player_id
                                    GROUP BY b.gate) AS s
                       ), '[]'::jsonb))
                   ORDER BY lp.stake DESC, lp.player_id)
              FROM game.live_bet_player AS lp
              JOIN live                 AS l ON l.id = lp.round_id
              JOIN identity.player      AS p ON p.id = lp.player_id
        ), '[]'::jsonb),
        'jackpot', (
            SELECT jsonb_build_object(
                       'amount', j.amount, 'seed', j.seed, 'contributionBps', j.contribution_bps, 'cap', j.cap,
                       'asks', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'askedBy', a.asked_by,
                                      'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                                      'note', a.note, 'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.gate, k.status, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount, k.note,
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

REVOKE ALL ON FUNCTION game.live_jackpot_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.live_jackpot_admin_table(smallint) TO backoffice_app;

-- What the board reads of the live rounds beyond V357's columns, and of the pool, the asks and their shares (as V577 grants them, repeated so
-- this file stands alone). The players are admin_board_reader's since V140.
GRANT SELECT (id, game_id, session_id, status, opens_at, closes_at, closed_at, settled_at, voided_at, result_raw) ON game.live_bet_round TO admin_board_reader;
GRANT SELECT (round_id, player_id, stake, returned) ON game.live_bet_player TO admin_board_reader;
GRANT SELECT (round_id, player_id, gate, amount) ON game.live_bet TO admin_board_reader;
GRANT SELECT (game_id, amount, seed, contribution_bps, cap) ON game.jackpot_pool TO admin_board_reader;
GRANT SELECT (id, game_id, round_id, gn, gate, asked_by, asked_at, status, decided_at, reason, amount, note) ON game.jackpot_pop TO admin_board_reader;
GRANT SELECT (pop_id, wallet, won) ON game.jackpot_share TO admin_board_reader;
ALTER FUNCTION game.live_jackpot_admin_table(smallint) OWNER TO admin_board_reader;
