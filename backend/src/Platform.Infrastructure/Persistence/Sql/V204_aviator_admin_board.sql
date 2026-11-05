-- Aviator (gid 506): the admin page, version 2 (docs/THIET-KE-AVIATOR.md section 18), P8, read-only. Who bet, what each one
-- won or lost, round by round and over the business day; nothing here writes.
--
--   * game.aviator_admin_table (replaced, same signature): each bet carries its player's id (the page draws the avatar the client
--     derives from it) and effective label (coalesce(label, kind), V034); the round's real shares of a pop (playerId, won); each
--     history round its players and the real shares it paid.
--   * game.aviator_admin_day(p_game_id, p_since): the rounds that ended since p_since - 🔴 the start of the business day, which the
--     admin process computes with the business calendar (CLAUDE.md rule 14), never SQL - their totals, each player's (stake, payout,
--     jackpot, refunds), and the rounds real players bet in, for the house's curve. A refunded bet is money back: counted apart, in
--     neither the stakes nor the payouts.
--   * game.aviator_admin_round(p_game_id, p_gn): one round as the page opens it - its bets with their players, its real shares, its
--     lever orders, its pop. A live round's crash is on the board already (only a superadmin reads either).
--
-- Every function: SECURITY DEFINER owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone; the reader gets
-- the columns it reads. Live-safe: functions and grants only.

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
                       'id', b.id, 'playerId', b.player_id, 'name', p.display_name, 'username', p.username,
                       'label', coalesce(p.label, p.kind), 'panel', b.eid,
                       'stake', b.stake, 'autoRate', b.auto_rate, 'status', b.status, 'cashRate', b.cash_rate, 'won', b.won, 'auto', b.auto,
                       'jackpot', b.jackpot, 'placedAt', b.placed_at, 'cashedAt', b.cashed_at)
                   ORDER BY b.id)
              FROM newest AS n
              JOIN game.aviator_bet AS b ON b.round_id = n.id
              JOIN identity.player AS p ON p.id = b.player_id
        ), '[]'::jsonb),
        'shares', coalesce((
            SELECT jsonb_agg(jsonb_build_object('playerId', s.player_id, 'stake', s.stake, 'won', s.won) ORDER BY s.won DESC, s.player_id)
              FROM newest AS n
              JOIN game.jackpot_pop AS k ON k.game_id = n.game_id AND k.round_id = n.id AND k.status = 2
              JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.wallet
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
                                                'jackpot', h.jackpot, 'players', h.players, 'jackpotPaid', h.jackpot_paid,
                                                'endedAt', h.settled_at) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.crash_rate, r.jackpot, r.settled_at,
                       coalesce((SELECT sum(b.stake) FROM game.aviator_bet AS b WHERE b.round_id = r.id), 0)::bigint AS stake,
                       coalesce((SELECT sum(b.won) FROM game.aviator_bet AS b WHERE b.round_id = r.id), 0)::bigint AS won,
                       (SELECT count(DISTINCT b.player_id) FROM game.aviator_bet AS b WHERE b.round_id = r.id) AS players,
                       coalesce((SELECT sum(s.won)
                                   FROM game.jackpot_pop AS k
                                   JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.wallet
                                  WHERE k.game_id = r.game_id AND k.round_id = r.id AND k.status = 2), 0)::bigint AS jackpot_paid,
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

-- ---------------------------------------------------------------------------------------------------
-- The business day so far: the rounds that ended (settled or refunded) since p_since.
-- {"since", "totals": {...}, "players": [...], "rounds": [...]}
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.aviator_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        -- ix_aviator_round_ended (V201) is on this very expression.
        SELECT r.id, r.gn, r.status, r.crash_rate, r.jackpot, coalesce(r.settled_at, r.voided_at) AS ended_at
          FROM game.aviator_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= p_since
    ),
    bets AS (
        SELECT b.round_id, b.player_id, b.status, b.cash_rate, b.placed_at,
               CASE WHEN b.status IN (2, 3) THEN b.stake ELSE 0 END AS stake,
               CASE WHEN b.status = 2 THEN b.won ELSE 0 END AS won,
               CASE WHEN b.status = 4 THEN b.stake ELSE 0 END AS refunded
          FROM ended AS e
          JOIN game.aviator_bet AS b ON b.round_id = e.id
    ),
    shares AS (
        SELECT k.round_id, s.player_id, s.won
          FROM ended AS e
          JOIN game.jackpot_pop AS k ON k.game_id = p_game_id AND k.round_id = e.id AND k.status = 2
          JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.wallet
    ),
    applied AS (
        SELECT o.round_id, o.kind
          FROM ended AS e
          JOIN game.aviator_crash_order AS o ON o.round_id = e.id AND o.status = 2
    ),
    by_player AS (
        SELECT b.player_id,
               count(DISTINCT b.round_id) AS rounds, count(*) AS bets,
               count(*) FILTER (WHERE b.status = 2) AS wins, count(*) FILTER (WHERE b.status = 3) AS losses,
               sum(b.stake)::bigint AS stake, sum(b.won)::bigint AS won, sum(b.refunded)::bigint AS refunded,
               max(b.cash_rate) AS best_rate, max(b.placed_at) AS last_at
          FROM bets AS b
         GROUP BY b.player_id
    ),
    by_round AS (
        SELECT e.gn, e.crash_rate, e.jackpot, e.ended_at, e.status,
               coalesce(sum(b.stake), 0)::bigint AS stake, coalesce(sum(b.won), 0)::bigint AS won,
               count(DISTINCT b.player_id) AS players,
               coalesce((SELECT sum(s.won) FROM shares AS s WHERE s.round_id = e.id), 0)::bigint AS jackpot_paid,
               EXISTS (SELECT 1 FROM applied AS a WHERE a.round_id = e.id) AS steered
          FROM ended AS e
          JOIN bets AS b ON b.round_id = e.id
         GROUP BY e.id, e.gn, e.crash_rate, e.jackpot, e.ended_at, e.status
    )
    SELECT jsonb_build_object(
        'since', p_since,
        'totals', jsonb_build_object(
            'rounds', (SELECT count(*) FROM ended WHERE status = 3),
            'voided', (SELECT count(*) FROM ended WHERE status = 4),
            'pops', (SELECT count(*) FROM ended WHERE jackpot),
            'roundsWithBets', (SELECT count(DISTINCT round_id) FROM bets),
            'players', (SELECT count(DISTINCT player_id) FROM bets),
            'bets', (SELECT count(*) FROM bets),
            'wins', (SELECT count(*) FROM bets WHERE status = 2),
            'losses', (SELECT count(*) FROM bets WHERE status = 3),
            'stake', (SELECT coalesce(sum(stake), 0) FROM bets)::bigint,
            'won', (SELECT coalesce(sum(won), 0) FROM bets)::bigint,
            'refunded', (SELECT coalesce(sum(refunded), 0) FROM bets)::bigint,
            'jackpotPaid', (SELECT coalesce(sum(won), 0) FROM shares)::bigint,
            'crashSet', (SELECT count(DISTINCT round_id) FROM applied WHERE kind IN (1, 2)),
            'autoLost', (SELECT count(DISTINCT round_id) FROM applied WHERE kind = 3)
        ),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', x.player_id, 'name', p.display_name, 'username', p.username, 'label', coalesce(p.label, p.kind),
                       'rounds', x.rounds, 'bets', x.bets, 'wins', x.wins, 'losses', x.losses,
                       'stake', x.stake, 'won', x.won, 'refunded', x.refunded,
                       'jackpot', coalesce((SELECT sum(s.won) FROM shares AS s WHERE s.player_id = x.player_id), 0)::bigint,
                       'bestRate', x.best_rate, 'lastAt', x.last_at)
                   ORDER BY x.stake DESC, x.player_id)
              FROM (SELECT * FROM by_player ORDER BY stake DESC, player_id LIMIT 200) AS x
              JOIN identity.player AS p ON p.id = x.player_id
        ), '[]'::jsonb),
        'rounds', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', y.gn, 'crashRate', y.crash_rate, 'jackpot', y.jackpot, 'endedAt', y.ended_at, 'voided', y.status = 4,
                       'stake', y.stake, 'won', y.won, 'players', y.players, 'jackpotPaid', y.jackpot_paid, 'steered', y.steered)
                   ORDER BY y.gn)
              FROM (SELECT * FROM by_round ORDER BY gn DESC LIMIT 500) AS y
        ), '[]'::jsonb)
    );
$$;

-- ---------------------------------------------------------------------------------------------------
-- One round by its number: {"round", "bets", "shares", "levers", "pop"}; null when the game has no such round.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.aviator_admin_round(p_game_id smallint, p_gn bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH one AS (
        SELECT r.*
          FROM game.aviator_round AS r
         WHERE r.game_id = p_game_id AND r.gn = p_gn
    ),
    pop AS (
        SELECT k.id, k.amount, k.asked_by, k.asked_at, k.decided_at
          FROM one AS n
          JOIN game.jackpot_pop AS k ON k.game_id = n.game_id AND k.round_id = n.id AND k.status = 2
    )
    SELECT jsonb_build_object(
        'round', to_jsonb(x),
        'bets', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', b.id, 'playerId', b.player_id, 'name', p.display_name, 'username', p.username,
                       'label', coalesce(p.label, p.kind), 'panel', b.eid,
                       'stake', b.stake, 'autoRate', b.auto_rate, 'status', b.status, 'cashRate', b.cash_rate, 'won', b.won, 'auto', b.auto,
                       'jackpot', b.jackpot, 'placedAt', b.placed_at, 'cashedAt', b.cashed_at)
                   ORDER BY b.id)
              FROM one AS n
              JOIN game.aviator_bet AS b ON b.round_id = n.id
              JOIN identity.player AS p ON p.id = b.player_id
        ), '[]'::jsonb),
        'shares', coalesce((
            SELECT jsonb_agg(jsonb_build_object('playerId', s.player_id, 'stake', s.stake, 'won', s.won) ORDER BY s.won DESC, s.player_id)
              FROM pop
              JOIN game.jackpot_share AS s ON s.pop_id = pop.id AND s.wallet
        ), '[]'::jsonb),
        'levers', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', o.id, 'kind', o.kind, 'status', o.status, 'crashRate', o.crash_rate, 'fromRate', o.from_rate,
                       'createdBy', o.created_by, 'createdAt', o.created_at, 'reason', o.reason, 'note', o.note)
                   ORDER BY o.id)
              FROM one AS n
              JOIN game.aviator_crash_order AS o ON o.round_id = n.id
        ), '[]'::jsonb),
        'pop', (
            SELECT jsonb_build_object(
                       'amount', pop.amount, 'askedBy', pop.asked_by, 'askedAt', pop.asked_at, 'decidedAt', pop.decided_at,
                       'shares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = pop.id),
                       'realShares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = pop.id AND s.wallet))
              FROM pop
        )
    )
      FROM (
        SELECT n.gn, n.status,
               n.opens_at AS "opensAt", n.closes_at AS "closesAt", n.flying_at AS "flyingAt", n.crash_rate AS "crashRate",
               n.crash_ms AS "crashMs", n.crash_at AS "crashAt", n.settled_at AS "settledAt", n.voided_at AS "voidedAt", n.jackpot
          FROM one AS n
      ) AS x;
$$;

REVOKE ALL ON FUNCTION game.aviator_admin_day(smallint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.aviator_admin_round(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.aviator_admin_day(smallint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.aviator_admin_round(smallint, bigint) TO backoffice_app;

GRANT SELECT (player_id, stake) ON game.jackpot_share TO admin_board_reader;
ALTER FUNCTION game.aviator_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.aviator_admin_round(smallint, bigint) OWNER TO admin_board_reader;
