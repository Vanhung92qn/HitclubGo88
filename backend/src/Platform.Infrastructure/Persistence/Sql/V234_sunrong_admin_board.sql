-- Sun Rong (gid 501): the admin page, version 2 (docs/THIET-KE-SUN-RONG.md section 9.2), P8, read-only. The owner, 2026-11-08: the
-- page was plain - modern, with motion, and full as Aviator's version 2 (V204); the auto-lose % lives on the auto-lose page alone.
-- Who bet, what each one won or lost, round by round and over the business day; nothing here writes.
--
--   * game.sunrong_admin_players(p_game_id, p_round_id): a round's real players (a position is a wallet's: the virtual table's
--     guests have no rows), as the boards of Rong Ho (V105), Xeng (V252) and Keno (V242) show them - username, display name, kind,
--     effective label (coalesce(label, kind), V034), balance (main + safe), lifetime net (report.player_lifetime, never a scan of
--     ledger.entry), the latest login's IP; its stake on each colour and in all, its bets, what it returned once settled (stake
--     included) and its share of a pop (version 2, V270: paid to its wallet). Invoker rights, owned by admin_board_reader: it runs
--     inside the three definer functions below, as their owner, and lends nobody else a right.
--   * game.sunrong_admin_table (replaced, same signature): 'players' of the newest round; 'last', the round that ended last
--     (settled or refunded) with its players, so each one's result is there to read once the next round opens - Sun Rong opens it
--     as soon as the last one ends; each history round its players and the real shares it paid; the pool's cap. 'bets' and
--     'autoLose' leave the board: the players carry their colours, and the % is set on the auto-lose page.
--   * game.sunrong_admin_day(p_game_id, p_since): the rounds that ended since p_since - 🔴 the start of the business day, which the
--     admin process computes with the business calendar (CLAUDE.md rule 14), never SQL - their totals, the colours they landed on,
--     each player's (stake, returned, jackpot, refunds) and the rounds real players bet in, for the house's curve. A refunded round
--     is money back: counted apart, in neither the stakes nor the returns.
--   * game.sunrong_admin_round(p_game_id, p_gn): one round as the page opens it - its turn, its colours' real money, its players,
--     its lever orders, its jackpot asks; null when the game has no such round. A round taking bets holds no turn (V230), so this
--     shows nothing of a result before the close.
--
-- Every function: owned by admin_board_reader (NOLOGIN, V140); the three definers EXECUTE to backoffice_app alone; the reader gets
-- the column it reads beyond V232, V233 and V204's grants (the pool's cap). Live-safe: functions and grants only.

CREATE FUNCTION game.sunrong_admin_players(p_game_id smallint, p_round_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', rp.player_id,
               'name', p.display_name,
               'username', p.username,
               'kind', p.kind,
               'effLabel', coalesce(p.label, p.kind),
               'stake', rp.stake,
               'returned', rp.returned,
               'gates', coalesce((
                   SELECT jsonb_agg(jsonb_build_object('gem', s.gate, 'stake', s.stake) ORDER BY s.gate)
                     FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                             FROM game.sunrong_bet AS b
                            WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                            GROUP BY b.gate) AS s
               ), '[]'::jsonb),
               'bets', (SELECT count(*) FROM game.sunrong_bet AS b WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id),
               'jackpot', (SELECT s.won
                             FROM game.jackpot_pop AS k
                             JOIN game.jackpot_share AS s ON s.pop_id = k.id
                            WHERE k.game_id = p_game_id AND k.round_id = rp.round_id AND k.status = 2
                              AND s.player_id = rp.player_id AND s.wallet),
               'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                     WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
               'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
               'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                       WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                       ORDER BY lg.last_used_at DESC
                       LIMIT 1),
               'firstBetAt', rp.first_bet_at)
           ORDER BY rp.stake DESC, rp.player_id), '[]'::jsonb)
      FROM game.sunrong_round_player AS rp
      JOIN identity.player AS p ON p.id = rp.player_id
     WHERE rp.round_id = p_round_id;
$$;

CREATE OR REPLACE FUNCTION game.sunrong_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH newest AS (
        SELECT r.*
          FROM game.sunrong_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    ),
    ended AS (
        -- The round that ended last: the newest itself between its end and the next opening.
        SELECT r.*
          FROM game.sunrong_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4)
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
                       n.segment, n.gem, n.stop_style AS "stopStyle", n.gem1, n.gem2, n.gem3, n.jackpot, n.source
                  FROM newest AS n
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gem', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM newest AS n
              JOIN game.sunrong_round_gate AS g ON g.round_id = n.id
        ), '[]'::jsonb),
        'players', coalesce((SELECT game.sunrong_admin_players(p_game_id, n.id) FROM newest AS n), '[]'::jsonb),
        'last', (
            SELECT jsonb_build_object(
                       'gn', e.gn, 'status', e.status, 'segment', e.segment, 'gem', e.gem, 'source', e.source, 'jackpot', e.jackpot,
                       'gem1', e.gem1, 'gem2', e.gem2, 'gem3', e.gem3, 'endedAt', coalesce(e.settled_at, e.voided_at),
                       'players', game.sunrong_admin_players(p_game_id, e.id))
              FROM ended AS e
        ),
        'lever', (
            SELECT to_jsonb(y) FROM (
                SELECT o.kind, o.status, o.gem, o.from_gem AS "fromGem", o.created_by AS "createdBy", o.created_at AS "createdAt",
                       o.reason, o.note
                  FROM newest AS n
                  JOIN game.sunrong_result_override AS o ON o.round_id = n.id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS y
        ),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.gem, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note,
                       (SELECT r.gn FROM game.sunrong_round AS r WHERE r.id = o.round_id) AS gn
                  FROM game.sunrong_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'log', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', l.id, 'gn', l.gn, 'kind', l.kind, 'status', l.status, 'gem', l.gem, 'fromGem', l.from_gem,
                       'createdBy', l.created_by, 'createdAt', l.created_at, 'reason', l.reason, 'note', l.note)
                   ORDER BY l.id DESC)
              FROM (
                SELECT o.id, r.gn, o.kind, o.status, o.gem, o.from_gem, o.created_by, o.created_at, o.reason, o.note
                  FROM game.sunrong_result_override AS o
                  LEFT JOIN game.sunrong_round AS r ON r.id = o.round_id
                 WHERE o.game_id = p_game_id
                 ORDER BY o.id DESC
                 LIMIT 30
              ) AS l
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn, 'segment', h.segment, 'gem', h.gem, 'source', h.source, 'jackpot', h.jackpot,
                       'stake', h.stake, 'returned', h.returned, 'players', h.players, 'jackpotPaid', h.jackpot_paid,
                       'endedAt', h.settled_at)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.segment, r.gem, r.source, r.jackpot, r.settled_at,
                       coalesce((SELECT sum(p.stake) FROM game.sunrong_round_player AS p WHERE p.round_id = r.id), 0)::bigint AS stake,
                       coalesce((SELECT sum(p.returned) FROM game.sunrong_round_player AS p WHERE p.round_id = r.id), 0)::bigint AS returned,
                       (SELECT count(*) FROM game.sunrong_round_player AS p WHERE p.round_id = r.id) AS players,
                       coalesce((SELECT sum(s.won)
                                   FROM game.jackpot_pop AS k
                                   JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.wallet
                                  WHERE k.game_id = p_game_id AND k.round_id = r.id AND k.status = 2), 0)::bigint AS jackpot_paid
                  FROM game.sunrong_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 60
              ) AS h
        ), '[]'::jsonb),
        'jackpot', (
            SELECT jsonb_build_object(
                       'amount', j.amount, 'seed', j.seed, 'contributionBps', j.contribution_bps, 'cap', j.cap,
                       'asks', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'gem', a.gate, 'status', a.status, 'askedBy', a.asked_by,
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

-- ---------------------------------------------------------------------------------------------------
-- The business day so far: {"since", "totals", "gems", "players", "rounds"}.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.sunrong_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        -- ix_sunrong_round_ended (V231) is on this very expression.
        SELECT r.id, r.gn, r.status, r.gem, r.source, r.jackpot, coalesce(r.settled_at, r.voided_at) AS ended_at
          FROM game.sunrong_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= p_since
    ),
    shares AS (
        SELECT k.round_id, s.player_id, s.won
          FROM ended AS e
          JOIN game.jackpot_pop AS k ON k.game_id = p_game_id AND k.round_id = e.id AND k.status = 2
          JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.wallet
    ),
    positions AS (
        SELECT e.id AS round_id, e.ended_at, rp.player_id,
               CASE WHEN e.status = 3 THEN rp.stake ELSE 0 END AS stake,
               CASE WHEN e.status = 3 THEN coalesce(rp.returned, 0) ELSE 0 END AS returned,
               CASE WHEN e.status = 4 THEN rp.stake ELSE 0 END AS refunded,
               coalesce((SELECT sum(s.won) FROM shares AS s WHERE s.round_id = e.id AND s.player_id = rp.player_id), 0) AS jackpot
          FROM ended AS e
          JOIN game.sunrong_round_player AS rp ON rp.round_id = e.id
    ),
    by_player AS (
        SELECT x.player_id,
               count(*) FILTER (WHERE x.stake > 0) AS rounds,
               count(*) FILTER (WHERE x.stake > 0 AND x.returned + x.jackpot > x.stake) AS wins,
               count(*) FILTER (WHERE x.stake > 0 AND x.returned + x.jackpot < x.stake) AS losses,
               sum(x.stake)::bigint AS stake, sum(x.returned)::bigint AS returned, sum(x.jackpot)::bigint AS jackpot,
               sum(x.refunded)::bigint AS refunded, max(x.ended_at) AS last_at
          FROM positions AS x
         GROUP BY x.player_id
    ),
    by_round AS (
        SELECT e.gn, e.gem, e.source, e.jackpot, e.ended_at, e.status,
               sum(x.stake)::bigint AS stake, sum(x.returned)::bigint AS returned, sum(x.refunded)::bigint AS refunded,
               count(*) AS players, sum(x.jackpot)::bigint AS jackpot_paid
          FROM ended AS e
          JOIN positions AS x ON x.round_id = e.id
         GROUP BY e.id, e.gn, e.gem, e.source, e.jackpot, e.ended_at, e.status
    )
    SELECT jsonb_build_object(
        'since', p_since,
        'totals', jsonb_build_object(
            'rounds', (SELECT count(*) FROM ended WHERE status = 3),
            'voided', (SELECT count(*) FROM ended WHERE status = 4),
            'pops', (SELECT count(*) FROM ended WHERE jackpot),
            'roundsWithBets', (SELECT count(DISTINCT round_id) FROM positions),
            'players', (SELECT count(DISTINCT player_id) FROM positions),
            'stake', (SELECT coalesce(sum(stake), 0) FROM positions)::bigint,
            'returned', (SELECT coalesce(sum(returned), 0) FROM positions)::bigint,
            'refunded', (SELECT coalesce(sum(refunded), 0) FROM positions)::bigint,
            'jackpotPaid', (SELECT coalesce(sum(won), 0) FROM shares)::bigint,
            'steered', (SELECT count(*) FROM ended WHERE status = 3 AND source = 2),
            'autoLost', (SELECT count(*) FROM ended WHERE status = 3 AND source = 3)
        ),
        'gems', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gem', g.gem, 'rounds', g.rounds) ORDER BY g.gem)
              FROM (SELECT e.gem, count(*) AS rounds FROM ended AS e WHERE e.status = 3 GROUP BY e.gem) AS g
        ), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', x.player_id, 'name', p.display_name, 'username', p.username, 'effLabel', coalesce(p.label, p.kind),
                       'rounds', x.rounds, 'wins', x.wins, 'losses', x.losses,
                       'stake', x.stake, 'returned', x.returned, 'jackpot', x.jackpot, 'refunded', x.refunded, 'lastAt', x.last_at)
                   ORDER BY x.stake DESC, x.player_id)
              FROM (SELECT * FROM by_player ORDER BY stake DESC, player_id LIMIT 200) AS x
              JOIN identity.player AS p ON p.id = x.player_id
        ), '[]'::jsonb),
        'rounds', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', y.gn, 'gem', y.gem, 'source', y.source, 'jackpot', y.jackpot, 'endedAt', y.ended_at, 'voided', y.status = 4,
                       'stake', y.stake, 'returned', y.returned, 'refunded', y.refunded, 'players', y.players, 'jackpotPaid', y.jackpot_paid)
                   ORDER BY y.gn)
              FROM (SELECT * FROM by_round ORDER BY gn DESC LIMIT 500) AS y
        ), '[]'::jsonb)
    );
$$;

-- ---------------------------------------------------------------------------------------------------
-- One round by its number: {"round", "gates", "players", "levers", "asks"}; null when the game has no such round.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.sunrong_admin_round(p_game_id smallint, p_gn bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'round', jsonb_build_object(
            'gn', n.gn, 'status', n.status,
            'opensAt', n.opens_at, 'closesAt', n.closes_at, 'settlesAt', n.settles_at, 'endsAt', n.ends_at,
            'closedAt', n.closed_at, 'settledAt', n.settled_at, 'voidedAt', n.voided_at,
            'segment', n.segment, 'gem', n.gem, 'stopStyle', n.stop_style, 'gem1', n.gem1, 'gem2', n.gem2, 'gem3', n.gem3,
            'jackpot', n.jackpot, 'source', n.source),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gem', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM game.sunrong_round_gate AS g
             WHERE g.round_id = n.id
        ), '[]'::jsonb),
        'players', game.sunrong_admin_players(p_game_id, n.id),
        'levers', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', o.id, 'kind', o.kind, 'status', o.status, 'gem', o.gem, 'fromGem', o.from_gem,
                       'createdBy', o.created_by, 'createdAt', o.created_at, 'reason', o.reason, 'note', o.note)
                   ORDER BY o.id)
              FROM game.sunrong_result_override AS o
             WHERE o.round_id = n.id
        ), '[]'::jsonb),
        'asks', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', k.id, 'gem', k.gate, 'status', k.status, 'askedBy', k.asked_by, 'askedAt', k.asked_at,
                       'decidedAt', k.decided_at, 'reason', k.reason, 'amount', k.amount, 'note', k.note,
                       'shares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id),
                       'realShares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet),
                       'realPaid', (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet)::bigint)
                   ORDER BY k.id)
              FROM game.jackpot_pop AS k
             WHERE k.game_id = p_game_id AND k.round_id = n.id
        ), '[]'::jsonb)
    )
      FROM game.sunrong_round AS n
     WHERE n.game_id = p_game_id AND n.gn = p_gn;
$$;

REVOKE ALL ON FUNCTION game.sunrong_admin_players(smallint, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.sunrong_admin_day(smallint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.sunrong_admin_round(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.sunrong_admin_day(smallint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.sunrong_admin_round(smallint, bigint) TO backoffice_app;

-- The pool's cap, for the board (V233 granted the rest of the row).
GRANT SELECT (cap) ON game.jackpot_pool TO admin_board_reader;
ALTER FUNCTION game.sunrong_admin_players(smallint, bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.sunrong_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.sunrong_admin_round(smallint, bigint) OWNER TO admin_board_reader;
