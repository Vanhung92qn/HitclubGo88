-- V987 (stamp 20261227210200): Bát Môn 601's board with what its virtual table shows (ticket 10, package 4; docs/cong/go88/HOP-DONG-BAT-MON.md
-- §8.5, §15). game.batmon_admin_table (V752's) replaced: every key as it was, and
--   * virtual: the guests at the table and their stakes by gate ([{gate, stake, people}]), as a game host told them to
--     game.virtual_table_shown (V975), the stakes only of the round the board shows; null before a host told any.
-- Its owner (admin_board_reader, which may read the table since V975) and its grant stay.
--
-- Live-safe: a function replaced in place. The admin host still serving meanwhile reads the old keys, all here.

CREATE OR REPLACE FUNCTION game.batmon_admin_table(p_game_id smallint, p_counter bigint)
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
        'virtual', (
            -- The table's guests as a game host last told them; their stakes only of the round above, never the last one's.
            SELECT jsonb_build_object(
                       'people', v.people,
                       'gates', CASE WHEN v.round_id = (SELECT l.id FROM live AS l) THEN v.gates ELSE '[]'::jsonb END)
              FROM game.virtual_table_shown AS v
             WHERE v.game_id = p_game_id AND v.room = ''
        ),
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
