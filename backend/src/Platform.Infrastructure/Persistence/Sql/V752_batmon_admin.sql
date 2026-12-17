-- Bát Môn 601's ADMIN reads and its jackpot ask, V752 (step B6 of the lane's plan; docs/cong/go88/HOP-DONG-BAT-MON.md §8.3, §8.4, §15) —
-- the chỉnh cầu page, as Keno 2415's board (V691) and Tài Xỉu's ask (V577): backoffice_app stays pinned off the round and bet tables
-- (BackofficeSchemaTests) and reaches them through two SECURITY DEFINER windows, each owned by its NOLOGIN role of V140 (never the role that
-- migrates). Neither exposes a token, a password or refresh material; the board writes nothing.
--
-- game.batmon_admin_table(game, counter) — admin_board_reader. The round numbered `counter`, or the game's NEWEST round when it is null:
--   * round: its schedule (the page draws the phases from the database's clock, "now"), status, how its outcome came (lever: 1 the admin's
--     set result, 2 auto-lose, null the draw or a pop), whether it popped, how many real players hold money in it. 🔴 Its cells and X2 cells
--     only once its bets are closed (status 2 closed, 3 settled): they do not exist before (V750's CHECK) and a refunded round has none.
--   * gates: the round's real money per gate and how many real players hold it — what a result would leave the house is worked out by the
--     game's own rules (BatMonResultAdmin: RoundRules.Settle), never by a second copy of them here.
--   * bettors: the round's real players (kind 1), as Keno 2415's board: name, label, balance (main + safe), lifetime net
--     (report.player_lifetime), the latest login's IP; its stake on each gate, its whole stake, what the settlement gave back (once settled).
--   * history: the newest 100 settled rounds: cells, X2 cells, lever, pop, the real players' stakes and returns (the jackpot shares apart).
--   * pending: the set result waiting for the game's next close.
--   * jackpot: the pool (amount, seed, rate, cap) and the newest ten asks with what came of them; null for a game with no pool.
--
-- game.admin_ask_batmon_jackpot(game, gate, by, note) — jackpot_asker. An ask that the round taking bets — a second from its close at least, as
-- every admin ask — pop on gate 0..7: refused 'gate', 'no_pool', 'closed' (no such round), 'forced' (a set result waits: it comes first, §8.3)
-- or 'standing' (the round has an ask); else {id, gn}. The round's close decides it (JackpotStore.CloseRoundWithinAsync), as the worker's.
--   The round is read FOR SHARE, as a bet and the worker's ask (BatMonJackpotAsker) read it: a close that comes while the ask's transaction
--   is open waits for it, then reads the ask; an ask that comes while a close runs waits for it, then finds the round closed. FOR SHARE needs
--   UPDATE on a column of the table: jackpot_asker has it on counter, which no UPDATE may change and which alone is no transition
--   (batmon_round_assert_transition refuses both) — and the function writes no round. The admin host refuses before the function when the
--   game's jackpot switch is off (JackpotPopAdmin, JackpotSwitch): the switch is configuration, which no SQL reads.
--
-- Cheap on every refresh (the page polls no faster than every 2 s): the round by its (game_id, counter) key, its bets and positions by
-- round_id, a handful of real bettors with keyed lookups, 100 settled rounds by ix_batmon_round_settled. Live-safe (LiveMigration): two
-- functions, their grants and owners — nothing a running round holds a lock on.

CREATE FUNCTION game.batmon_admin_table(p_game_id smallint, p_counter bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.counter, r.status, r.opens_at, r.closes_at, r.settles_at, r.ends_at, r.closed_at, r.settled_at, r.voided_at,
               r.result, r.bonus, r.steered, r.jackpot
          FROM game.batmon_round AS r
         WHERE r.game_id = p_game_id AND (p_counter IS NULL OR r.counter = p_counter)
         ORDER BY r.counter DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.counter,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.closes_at  AS "closesAt",
                       l.settles_at AS "settlesAt",
                       l.ends_at    AS "endsAt",
                       l.closed_at  AS "closedAt",
                       l.settled_at AS "settledAt",
                       l.voided_at  AS "voidedAt",
                       CASE WHEN l.status IN (2, 3) THEN to_jsonb(l.result) END AS cells,
                       CASE WHEN l.status IN (2, 3) THEN to_jsonb(l.bonus) END  AS bonus,
                       CASE WHEN NOT l.steered THEN NULL
                            WHEN EXISTS (SELECT 1 FROM game.batmon_result_override AS o WHERE o.applied_round_id = l.id) THEN 1
                            ELSE 2 END AS lever,
                       l.jackpot,
                       (SELECT count(*) FROM game.batmon_round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                         WHERE rp.round_id = l.id AND p.kind = 1) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake, 'players', g.players) ORDER BY g.gate)
              FROM (SELECT b.gate, sum(b.amount)::bigint AS stake, count(DISTINCT b.player_id) AS players
                      FROM game.batmon_bet AS b
                      JOIN live AS l ON l.id = b.round_id
                      JOIN identity.player AS p ON p.id = b.player_id
                     WHERE p.kind = 1
                     GROUP BY b.gate) AS g
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'stake', rp.stake,
                       'returned', rp.returned,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', s.gate, 'stake', s.stake) ORDER BY s.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                                     FROM game.batmon_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                                    GROUP BY b.gate) AS s
                       ), '[]'::jsonb),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM game.batmon_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'counter', h.counter, 'cells', to_jsonb(h.result), 'bonus', to_jsonb(h.bonus), 'lever', h.lever,
                       'jackpot', h.jackpot, 'settledAt', h.settled_at, 'players', h.players, 'stake', h.stake, 'returned', h.returned)
                   ORDER BY h.settled_at DESC, h.counter DESC)
              FROM (
                SELECT r.counter, r.result, r.bonus, r.jackpot, r.settled_at,
                       CASE WHEN NOT r.steered THEN NULL
                            WHEN EXISTS (SELECT 1 FROM game.batmon_result_override AS o WHERE o.applied_round_id = r.id) THEN 1
                            ELSE 2 END AS lever,
                       m.players, m.stake, m.returned
                  FROM game.batmon_round AS r
                  CROSS JOIN LATERAL (
                      SELECT count(*) AS players, coalesce(sum(rp.stake), 0)::bigint AS stake, coalesce(sum(rp.returned), 0)::bigint AS returned
                        FROM game.batmon_round_player AS rp
                        JOIN identity.player AS p ON p.id = rp.player_id
                       WHERE rp.round_id = r.id AND p.kind = 1) AS m
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.settled_at DESC
                 LIMIT 100
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT to_jsonb(o.result) AS cells, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.batmon_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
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

REVOKE ALL ON FUNCTION game.batmon_admin_table(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.batmon_admin_table(smallint, bigint) TO backoffice_app;

-- What the board reads of Bát Môn: its rounds, positions and set results; the bets' gate and amount by player (not their request ids or
-- logins); the pool, the asks and their shares (as V577 grants them, repeated so this file stands alone). The players, accounts, logins and
-- lifetime report are admin_board_reader's since V140/V192.
GRANT SELECT ON game.batmon_round, game.batmon_round_player, game.batmon_result_override TO admin_board_reader;
GRANT SELECT (round_id, player_id, gate, amount) ON game.batmon_bet TO admin_board_reader;
GRANT SELECT (game_id, amount, seed, contribution_bps, cap) ON game.jackpot_pool TO admin_board_reader;
GRANT SELECT (id, game_id, round_id, gn, gate, asked_by, asked_at, status, decided_at, reason, amount, note) ON game.jackpot_pop TO admin_board_reader;
GRANT SELECT (pop_id, wallet, won) ON game.jackpot_share TO admin_board_reader;
ALTER FUNCTION game.batmon_admin_table(smallint, bigint) OWNER TO admin_board_reader;

CREATE FUNCTION game.admin_ask_batmon_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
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
    IF p_gate IS NULL OR p_gate NOT BETWEEN 0 AND 7 THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.counter INTO v_round, v_gn
      FROM game.batmon_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.counter DESC
     LIMIT 1
       FOR SHARE OF r;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.batmon_result_override AS o WHERE o.game_id = p_game_id AND o.status = 1) THEN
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

REVOKE ALL ON FUNCTION game.admin_ask_batmon_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_batmon_jackpot(smallint, smallint, text, text) TO backoffice_app;

-- What the ask reads of Bát Môn: the round taking bets, held FOR SHARE (UPDATE on counter, which no UPDATE passes), and whether a set result
-- waits. The pool and the ask's own columns are jackpot_asker's since V140.
GRANT SELECT (id, counter, game_id, status, closes_at) ON game.batmon_round TO jackpot_asker;
GRANT UPDATE (counter) ON game.batmon_round TO jackpot_asker;
GRANT SELECT (game_id, status) ON game.batmon_result_override TO jackpot_asker;
ALTER FUNCTION game.admin_ask_batmon_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;
