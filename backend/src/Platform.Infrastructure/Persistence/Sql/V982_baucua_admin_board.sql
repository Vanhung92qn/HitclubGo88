-- V982 (stamp 20261227200200): Bầu Cua's admin page, its second version (P8, read-only beside the levers it has): who bets, what the
-- table shows beside them, the jackpot's orders, the day so far, one round.
--   * game.baucua_admin_table (replaced, same signature; V048, V640): its round is the game's NEWEST one whatever became of it — the page
--     draws its finish and its end too —, its result still shown only once the round is closed (status 2, 3); each gate also carries its
--     players and the guests' money there (game.virtual_table_shown, V975: the round's alone, never the last one's); the round's players with their label, balance (main + safe) and bets; the round's pop; the last sixty
--     settled rounds with their money, their players, whether an admin set them and the pop; the jackpot's last ten orders.
--   * game.baucua_admin_day(p_game_id, p_since): the rounds that ended since p_since — 🔴 the start of the business day, which the admin
--     process computes with the business calendar (CLAUDE.md rule 14), never SQL.
--   * game.baucua_admin_round(p_game_id, p_gn): one round as the page opens it; null when the game has no such round.
-- Every function: SECURITY DEFINER owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone; the reader gets the
-- columns it reads. Live-safe: functions and grants only; nothing a bet reads or holds is touched.

GRANT SELECT (round_id, player_id, gate, amount) ON game.baucua_bet TO admin_board_reader;

CREATE OR REPLACE FUNCTION game.baucua_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH newest AS (
        SELECT r.*
          FROM game.baucua_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    ),
    held AS (
        SELECT b.player_id, b.gate, sum(b.amount)::bigint AS amount
          FROM newest AS n
          JOIN game.baucua_bet AS b ON b.round_id = n.id
         GROUP BY b.player_id, b.gate
    ),
    shown AS (
        SELECT v.people, t.gate, t.stake, t.people AS holders
          FROM newest AS n
          JOIN game.virtual_table_shown AS v ON v.game_id = n.game_id AND v.room = '' AND v.round_id = n.id
          LEFT JOIN LATERAL jsonb_to_recordset(v.gates) AS t(gate integer, stake bigint, people integer) ON true
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT n.gn,
                       n.status,
                       n.opens_at   AS "opensAt",
                       n.betting_at AS "bettingAt",
                       n.closes_at  AS "closesAt",
                       n.reveals_at AS "revealsAt",
                       n.settles_at AS "settlesAt",
                       n.ends_at    AS "endsAt",
                       CASE WHEN n.status IN (2, 3) THEN n.die1 END AS die1,
                       CASE WHEN n.status IN (2, 3) THEN n.die2 END AS die2,
                       CASE WHEN n.status IN (2, 3) THEN n.die3 END AS die3,
                       CASE WHEN n.status IN (2, 3) AND n.reel1 IS NOT NULL
                            THEN array_remove(ARRAY[n.reel1, n.reel2, n.reel3, n.reel4], NULL) END AS reels,
                       EXISTS (SELECT 1 FROM game.baucua_result_override AS o
                                WHERE o.game_id = p_game_id AND o.applied_round_id = n.id) AS "set",
                       (SELECT coalesce(sum(p.stake), 0) FROM game.baucua_round_player AS p WHERE p.round_id = n.id)::bigint AS stake,
                       (SELECT sum(p.returned) FROM game.baucua_round_player AS p WHERE p.round_id = n.id)::bigint AS returned
                  FROM newest AS n
            ) AS x
        ),
        'gates', (
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', coalesce((SELECT sum(h.amount) FROM held AS h WHERE h.gate = g.gate), 0)::bigint,
                       'players', (SELECT count(*) FROM held AS h WHERE h.gate = g.gate),
                       'virtualStake', coalesce((SELECT s.stake FROM shown AS s WHERE s.gate = g.gate), 0),
                       'virtualPlayers', coalesce((SELECT s.holders FROM shown AS s WHERE s.gate = g.gate), 0))
                   ORDER BY g.gate)
              FROM generate_series(0, 5) AS g(gate)
        ),
        -- The guests in the room, betting or not; null when no host has told this round's.
        'guests', (SELECT max(s.people) FROM shown AS s),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', p.player_id, 'name', i.display_name, 'username', i.username, 'label', coalesce(i.label, i.kind),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = p.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'stake', p.stake, 'returned', p.returned, 'firstBetAt', p.first_bet_at,
                       'gates', coalesce((SELECT jsonb_agg(jsonb_build_object('gate', h.gate, 'amount', h.amount) ORDER BY h.gate)
                                            FROM held AS h WHERE h.player_id = p.player_id), '[]'::jsonb))
                   ORDER BY p.stake DESC, p.player_id)
              FROM newest AS n
              JOIN game.baucua_round_player AS p ON p.round_id = n.id
              JOIN identity.player AS i ON i.id = p.player_id
        ), '[]'::jsonb),
        'pop', (
            SELECT jsonb_build_object(
                       'gate', k.gate, 'amount', k.amount,
                       'shares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id),
                       'real', coalesce((SELECT jsonb_agg(jsonb_build_object('playerId', s.player_id, 'stake', s.stake, 'won', s.won)
                                                          ORDER BY s.won DESC, s.player_id)
                                           FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet), '[]'::jsonb))
              FROM newest AS n
              JOIN game.jackpot_pop AS k ON k.game_id = n.game_id AND k.round_id = n.id AND k.status = 2
        ),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn, 'die1', h.die1, 'die2', h.die2, 'die3', h.die3, 'reels', h.reels, 'set', h.set, 'popped', h.popped,
                       'endedAt', h.settled_at, 'stake', h.stake, 'returned', h.returned, 'players', h.players)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.die1, r.die2, r.die3, r.settled_at,
                       CASE WHEN r.reel1 IS NOT NULL THEN array_remove(ARRAY[r.reel1, r.reel2, r.reel3, r.reel4], NULL) END AS reels,
                       EXISTS (SELECT 1 FROM game.baucua_result_override AS o
                                WHERE o.game_id = p_game_id AND o.applied_round_id = r.id) AS set,
                       EXISTS (SELECT 1 FROM game.jackpot_pop AS k
                                WHERE k.game_id = p_game_id AND k.round_id = r.id AND k.status = 2) AS popped,
                       coalesce(m.stake, 0)::bigint AS stake, coalesce(m.returned, 0)::bigint AS returned, m.players
                  FROM (SELECT * FROM game.baucua_round AS b
                         WHERE b.game_id = p_game_id AND b.status = 3
                         ORDER BY b.gn DESC
                         LIMIT 60) AS r
                 CROSS JOIN LATERAL (SELECT sum(p.stake) AS stake, sum(p.returned) AS returned, count(*) AS players
                                       FROM game.baucua_round_player AS p WHERE p.round_id = r.id) AS m
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.die1, o.die2, o.die3, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.baucua_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'jackpot', (
            SELECT jsonb_build_object(
                       'pot', j.amount, 'seed', j.seed, 'cap', j.cap, 'contributionBps', j.contribution_bps,
                       'asks', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'askedBy', a.asked_by,
                                      'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                                      'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.gate, k.status, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS real_shares,
                                      (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s
                                        WHERE s.pop_id = k.id AND s.wallet)::bigint AS real_paid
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

-- ---------------------------------------------------------------------------------------------------
-- The business day so far: the rounds that ended (settled or refunded) since p_since.
-- {"since", "totals": {...}, "gates": [six], "players": [...]}
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.baucua_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        -- ix_baucua_round_ended (V022) is on this very expression.
        SELECT r.id, r.status, r.die1, r.die2, r.die3
          FROM game.baucua_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= p_since
    ),
    positions AS (
        SELECT p.player_id, p.first_bet_at,
               CASE WHEN e.status = 3 THEN p.stake ELSE 0 END AS stake,
               CASE WHEN e.status = 3 THEN coalesce(p.returned, 0) ELSE 0 END AS returned,
               CASE WHEN e.status = 4 THEN p.stake ELSE 0 END AS refunded,
               e.status, e.id AS round_id
          FROM ended AS e
          JOIN game.baucua_round_player AS p ON p.round_id = e.id
    ),
    shares AS (
        SELECT s.player_id, s.won
          FROM ended AS e
          JOIN game.jackpot_pop AS k ON k.game_id = p_game_id AND k.round_id = e.id AND k.status = 2
          JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.wallet
    ),
    by_player AS (
        SELECT p.player_id,
               count(*) AS rounds,
               count(*) FILTER (WHERE p.status = 3 AND p.returned > p.stake) AS wins,
               sum(p.stake)::bigint AS stake, sum(p.returned)::bigint AS returned, sum(p.refunded)::bigint AS refunded,
               max(p.first_bet_at) AS last_at
          FROM positions AS p
         GROUP BY p.player_id
    )
    SELECT jsonb_build_object(
        'since', p_since,
        'totals', jsonb_build_object(
            'rounds', (SELECT count(*) FROM ended WHERE status = 3),
            'voided', (SELECT count(*) FROM ended WHERE status = 4),
            'roundsWithBets', (SELECT count(DISTINCT round_id) FROM positions),
            'players', (SELECT count(*) FROM by_player),
            'stake', (SELECT coalesce(sum(stake), 0) FROM positions)::bigint,
            'returned', (SELECT coalesce(sum(returned), 0) FROM positions)::bigint,
            'refunded', (SELECT coalesce(sum(refunded), 0) FROM positions)::bigint,
            'pops', (SELECT count(*) FROM ended AS e JOIN game.jackpot_pop AS k
                         ON k.game_id = p_game_id AND k.round_id = e.id AND k.status = 2),
            'jackpotPaid', (SELECT coalesce(sum(won), 0) FROM shares)::bigint,
            'set', (SELECT count(*) FROM ended AS e JOIN game.baucua_result_override AS o
                        ON o.game_id = p_game_id AND o.applied_round_id = e.id)
        ),
        'gates', (
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'shown', (SELECT coalesce(sum((e.die1 = g.gate)::integer + (e.die2 = g.gate)::integer + (e.die3 = g.gate)::integer), 0)
                                   FROM ended AS e WHERE e.status = 3),
                       'stake', (SELECT coalesce(sum(t.stake), 0) FROM ended AS e JOIN game.baucua_round_gate AS t
                                     ON t.round_id = e.id AND t.gate = g.gate WHERE e.status = 3)::bigint)
                   ORDER BY g.gate)
              FROM generate_series(0, 5) AS g(gate)
        ),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', x.player_id, 'name', i.display_name, 'username', i.username, 'label', coalesce(i.label, i.kind),
                       'rounds', x.rounds, 'wins', x.wins, 'stake', x.stake, 'returned', x.returned, 'refunded', x.refunded,
                       'jackpot', coalesce((SELECT sum(s.won) FROM shares AS s WHERE s.player_id = x.player_id), 0)::bigint,
                       'lastAt', x.last_at)
                   ORDER BY x.stake DESC, x.player_id)
              FROM (SELECT * FROM by_player ORDER BY stake DESC, player_id LIMIT 100) AS x
              JOIN identity.player AS i ON i.id = x.player_id
        ), '[]'::jsonb)
    );
$$;

-- ---------------------------------------------------------------------------------------------------
-- One round by its number: {"round", "bettors", "pop", "set"}; null when the game has no such round. The round running keeps its
-- result to itself until it is closed, as the board does.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.baucua_admin_round(p_game_id smallint, p_gn bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH one AS (
        SELECT r.*
          FROM game.baucua_round AS r
         WHERE r.game_id = p_game_id AND r.gn = p_gn
    )
    SELECT jsonb_build_object(
        'round', to_jsonb(x),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', p.player_id, 'name', i.display_name, 'username', i.username, 'label', coalesce(i.label, i.kind),
                       'stake', p.stake, 'returned', p.returned, 'firstBetAt', p.first_bet_at,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', h.gate, 'amount', h.amount) ORDER BY h.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS amount
                                     FROM game.baucua_bet AS b
                                    WHERE b.round_id = p.round_id AND b.player_id = p.player_id
                                    GROUP BY b.gate) AS h
                       ), '[]'::jsonb))
                   ORDER BY p.stake DESC, p.player_id)
              FROM one AS n
              JOIN game.baucua_round_player AS p ON p.round_id = n.id
              JOIN identity.player AS i ON i.id = p.player_id
        ), '[]'::jsonb),
        'pop', (
            SELECT jsonb_build_object(
                       'gate', k.gate, 'amount', k.amount, 'askedBy', k.asked_by, 'askedAt', k.asked_at,
                       'shares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id),
                       'real', coalesce((SELECT jsonb_agg(jsonb_build_object('playerId', s.player_id, 'stake', s.stake, 'won', s.won)
                                                          ORDER BY s.won DESC, s.player_id)
                                           FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet), '[]'::jsonb))
              FROM one AS n
              JOIN game.jackpot_pop AS k ON k.game_id = n.game_id AND k.round_id = n.id AND k.status = 2
        ),
        'set', (
            SELECT to_jsonb(y) FROM (
                SELECT o.created_by AS "createdBy", o.created_at AS "createdAt"
                  FROM one AS n
                  JOIN game.baucua_result_override AS o ON o.game_id = n.game_id AND o.applied_round_id = n.id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS y
        )
    )
      FROM (
        SELECT n.gn, n.status,
               n.opens_at AS "opensAt", n.closes_at AS "closesAt", n.settled_at AS "settledAt", n.voided_at AS "voidedAt",
               CASE WHEN n.status IN (2, 3) THEN n.die1 END AS die1,
               CASE WHEN n.status IN (2, 3) THEN n.die2 END AS die2,
               CASE WHEN n.status IN (2, 3) THEN n.die3 END AS die3,
               CASE WHEN n.status IN (2, 3) AND n.reel1 IS NOT NULL
                    THEN array_remove(ARRAY[n.reel1, n.reel2, n.reel3, n.reel4], NULL) END AS reels
          FROM one AS n
      ) AS x;
$$;

REVOKE ALL ON FUNCTION game.baucua_admin_day(smallint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.baucua_admin_round(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.baucua_admin_day(smallint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.baucua_admin_round(smallint, bigint) TO backoffice_app;
ALTER FUNCTION game.baucua_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.baucua_admin_round(smallint, bigint) OWNER TO admin_board_reader;
