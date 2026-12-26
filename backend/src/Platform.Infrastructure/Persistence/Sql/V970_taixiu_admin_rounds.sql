-- Tài Xỉu's chỉnh cầu page (ticket 07, package 3; the owner, 2026-12-26: a stage, the two gates with the real money, the crowd's and what
-- the house keeps on each, the bettors of this round and of the last, the rounds with a drawer). V970, the lane's first number (V970–V974).
-- game.taixiu_admin_table (V042) and game.taixiu_admin_jackpot (V772) are unchanged: the page reads them beside these.
--
--   * game.taixiu_admin_board(game) — the round on the table: its gates, real players and the rest apart, and — while it takes bets —
--     each real player's bet with what its own side took after it ("later"). That is all balancing needs to say what the bet would get back
--     (docs/THIET-KE-P5.md §4.1: the heavier side's last coins first); the money itself is worked out by the game's own rules
--     (Games.TaiXiu.RealMoney), never by a second copy of them here. Once closed, what it left the house. And the last round ended, whole.
--   * game.taixiu_admin_round(game, sid) — one round whole: its gates, its real players with what each got back, the set result it was laid
--     by, its jackpot pop. NULL when the game has no such round.
--   * game.taixiu_admin_day(game, since) — the settled rounds since the start of the business day, which the admin process computes with
--     the business calendar (CLAUDE.md rule 14), and the newest 100 rounds ended.
--   * game.taixiu_admin_gates(round) — the gates of a round, for the three above alone.
--
-- "Real" is a player of kind 1, as in V042. The rest of a side is the bots' and the crowd's: its money by difference; its people as the
-- players are shown them (TaiXiuRoundStore.ReadSideTotalsAsync: a pool's position counts as the crowd names of its chunks).
--
-- Read-only windows for backoffice_app, which stays off the round and bet tables (BackofficeSchemaTests): SECURITY DEFINER, owned by V140's
-- admin_board_reader, search_path pinned. Nothing here holds a result before its close: the dice are read from game.round, which has none
-- until then; Tài Xỉu MD5's commitment (game.taixiu_md5_round) is not read.
--
-- Live-safe: functions and grants; no table altered, no lock a running round waits on.

CREATE FUNCTION game.taixiu_admin_gates(p_round bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_agg(jsonb_build_object(
               'side', g.side,
               'realStake', g.real_stake,
               'realPlayers', g.real_players,
               'realBets', g.real_bets,
               'crowdStake', coalesce(s.stake, 0) - g.real_stake,
               'crowdPlayers', greatest(coalesce(s.players, 0) - g.real_players - g.pools + g.crowd_names, 0))
           ORDER BY g.side)
      FROM (
        SELECT v.side,
               (SELECT coalesce(sum(rp.stake), 0)::bigint FROM game.round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                 WHERE rp.round_id = p_round AND rp.side = v.side AND p.kind = 1) AS real_stake,
               (SELECT count(*) FROM game.round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                 WHERE rp.round_id = p_round AND rp.side = v.side AND p.kind = 1) AS real_players,
               (SELECT coalesce(sum(rp.bets), 0)::bigint FROM game.round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                 WHERE rp.round_id = p_round AND rp.side = v.side AND p.kind = 1) AS real_bets,
               (SELECT count(*) FROM game.round_player AS rp JOIN game.crowd_pool AS cp ON cp.player_id = rp.player_id
                 WHERE rp.round_id = p_round AND rp.side = v.side) AS pools,
               (SELECT count(DISTINCT i.id) FROM game.crowd_chunk AS c
                  JOIN game.bet AS b ON b.request_id = c.request_id AND b.round_id = c.round_id
                 CROSS JOIN LATERAL unnest(c.identity_ids) AS i (id)
                 WHERE c.round_id = p_round AND c.side = v.side) AS crowd_names
          FROM (VALUES (1::smallint), (2::smallint)) AS v (side)
      ) AS g
      LEFT JOIN game.round_side AS s ON s.round_id = p_round AND s.side = g.side
$$;

CREATE FUNCTION game.taixiu_admin_round(p_game_id smallint, p_sid bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'sid', r.sid,
               'status', r.status,
               'opensAt', r.opens_at,
               'closesAt', r.closes_at,
               'endedAt', coalesce(r.settled_at, r.voided_at),
               'die1', r.die1, 'die2', r.die2, 'die3', r.die3,
               'matched', r.matched,
               'rakeBp', r.rake_bp,
               'gates', game.taixiu_admin_gates(r.id),
               -- Each real player's round: what balancing gave back, what it was paid, its share of the jackpot. A voided round gave the
               -- stake back whole (game.round.status 4), and holds no outcome.
               'people', coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                              'id', rp.player_id,
                              'name', p.display_name,
                              'username', p.username,
                              'effLabel', coalesce(p.label, p.kind),
                              'side', rp.side,
                              'stake', rp.stake,
                              'bets', rp.bets,
                              'refund', CASE WHEN r.status = 4 THEN rp.stake ELSE rp.refund END,
                              'payout', CASE WHEN r.status = 4 THEN 0 ELSE rp.payout END,
                              'jackpot', coalesce((
                                  SELECT sum(js.won) FROM game.jackpot_pop AS k JOIN game.jackpot_share AS js ON js.pop_id = k.id
                                   WHERE k.game_id = r.game_id AND k.round_id = r.id AND k.status = 2
                                     AND js.player_id = rp.player_id AND js.wallet), 0)::bigint)
                          ORDER BY rp.stake DESC, rp.player_id)
                     FROM game.round_player AS rp
                     JOIN identity.player AS p ON p.id = rp.player_id
                    WHERE rp.round_id = r.id AND p.kind = 1
               ), '[]'::jsonb),
               'set', (
                   SELECT jsonb_build_object('die1', o.die1, 'die2', o.die2, 'die3', o.die3, 'by', o.created_by, 'at', o.created_at, 'note', o.note)
                     FROM game.taixiu_result_override AS o
                    WHERE o.game_id = r.game_id AND o.status = 2 AND o.applied_round_id = r.id
                    ORDER BY o.id DESC
                    LIMIT 1),
               'pop', (
                   SELECT jsonb_build_object(
                              'gate', k.gate, 'status', k.status, 'origin', k.origin, 'by', k.asked_by, 'at', k.asked_at, 'amount', k.amount,
                              'realPaid', (SELECT coalesce(sum(js.won), 0)::bigint FROM game.jackpot_share AS js WHERE js.pop_id = k.id AND js.wallet))
                     FROM game.jackpot_pop AS k
                    WHERE k.game_id = r.game_id AND k.round_id = r.id AND k.status IN (1, 2)))
      FROM game.round AS r
     WHERE r.game_id = p_game_id AND r.sid = p_sid
$$;

CREATE FUNCTION game.taixiu_admin_board(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        -- As V042's: open, closed (paying) or frozen; one a game (uq_round_live).
        SELECT r.id, r.sid, r.status, r.pay_ms, r.rake_bp, r.closed_at
          FROM game.round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
         ORDER BY r.sid DESC
         LIMIT 1
    ), placed AS (
        SELECT b.player_id, b.side, b.amount,
               coalesce(sum(b.amount) OVER (PARTITION BY b.side ORDER BY b.id DESC ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0)::bigint AS later
          FROM game.bet AS b
          JOIN live AS l ON l.id = b.round_id AND l.status = 1
    )
    SELECT jsonb_build_object(
        -- The page counts down by the database's clock, not by the machine it is open on.
        'now', clock_timestamp(),
        'live', (
            SELECT jsonb_build_object(
                       'sid', l.sid,
                       'status', l.status,
                       'payMs', l.pay_ms,
                       'rakeBp', l.rake_bp,
                       'closedAt', l.closed_at,
                       'gates', game.taixiu_admin_gates(l.id),
                       'bets', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('player', q.player_id, 'side', q.side, 'amount', q.amount, 'later', q.later))
                             FROM placed AS q JOIN identity.player AS p ON p.id = q.player_id
                            WHERE p.kind = 1), '[]'::jsonb),
                       -- Closed: what the house keeps of its real players' stakes, the outcome being written (jackpot shares apart).
                       'net', CASE WHEN l.status = 2 THEN (
                           SELECT coalesce(sum(rp.stake - rp.refund - rp.payout), 0)::bigint
                             FROM game.round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                            WHERE rp.round_id = l.id AND p.kind = 1) END)
              FROM live AS l),
        'last', (
            SELECT game.taixiu_admin_round(p_game_id, x.sid)
              FROM (SELECT r.sid FROM game.round AS r
                     WHERE r.game_id = p_game_id AND r.status IN (3, 4) ORDER BY r.sid DESC LIMIT 1) AS x))
$$;

CREATE FUNCTION game.taixiu_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH today AS MATERIALIZED (
        SELECT r.id, r.die1 + r.die2 + r.die3 AS total
          FROM game.round AS r
         WHERE r.game_id = p_game_id AND r.status = 3 AND r.settled_at >= p_since
    ), recent AS MATERIALIZED (
        SELECT r.id, r.sid, r.status, r.die1, r.die2, r.die3, coalesce(r.settled_at, r.voided_at) AS ended_at
          FROM game.round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4)
         ORDER BY r.sid DESC
         LIMIT 100
    ), since AS MATERIALIZED (
        SELECT least((SELECT min(t.id) FROM today AS t), (SELECT min(c.id) FROM recent AS c)) AS id
    ), held AS MATERIALIZED (
        -- From the real players, who are few, to their rounds (ix_round_player_player): never every position of every round.
        SELECT rp.round_id, rp.player_id, rp.stake,
               CASE WHEN r.status = 4 THEN rp.stake ELSE rp.refund + rp.payout END AS returned
          FROM identity.player AS p
          JOIN game.round_player AS rp ON rp.player_id = p.id
          JOIN game.round AS r ON r.id = rp.round_id
         WHERE p.kind = 1 AND rp.round_id >= (SELECT s.id FROM since AS s) AND r.game_id = p_game_id AND r.status IN (3, 4)
    ), pops AS MATERIALIZED (
        SELECT k.round_id, k.gate, k.amount,
               (SELECT coalesce(sum(js.won), 0)::bigint FROM game.jackpot_share AS js WHERE js.pop_id = k.id AND js.wallet) AS real_paid
          FROM game.jackpot_pop AS k
         WHERE k.game_id = p_game_id AND k.status = 2 AND k.round_id >= (SELECT s.id FROM since AS s)
    ), laid AS MATERIALIZED (
        SELECT o.applied_round_id AS round_id
          FROM game.taixiu_result_override AS o
         WHERE o.game_id = p_game_id AND o.status = 2 AND o.applied_round_id >= (SELECT s.id FROM since AS s)
    )
    SELECT jsonb_build_object(
        'day', (
            SELECT jsonb_build_object(
                       'rounds', (SELECT count(*) FROM today),
                       'tai', (SELECT count(*) FROM today AS t WHERE t.total > 10),
                       'realRounds', count(DISTINCT h.round_id),
                       'players', count(DISTINCT h.player_id),
                       'staked', coalesce(sum(h.stake), 0)::bigint,
                       'returned', coalesce(sum(h.returned), 0)::bigint,
                       'jackpotPaid', (SELECT coalesce(sum(k.real_paid), 0)::bigint FROM pops AS k JOIN today AS t ON t.id = k.round_id),
                       'pops', (SELECT count(*) FROM pops AS k JOIN today AS t ON t.id = k.round_id),
                       'set', (SELECT count(*) FROM laid AS l JOIN today AS t ON t.id = l.round_id))
              FROM held AS h JOIN today AS t ON t.id = h.round_id),
        'rounds', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'sid', c.sid, 'status', c.status, 'die1', c.die1, 'die2', c.die2, 'die3', c.die3, 'endedAt', c.ended_at,
                       'players', (SELECT count(*) FROM held AS h WHERE h.round_id = c.id),
                       'stake', (SELECT coalesce(sum(h.stake), 0)::bigint FROM held AS h WHERE h.round_id = c.id),
                       'returned', (SELECT coalesce(sum(h.returned), 0)::bigint FROM held AS h WHERE h.round_id = c.id),
                       'set', EXISTS (SELECT 1 FROM laid AS l WHERE l.round_id = c.id),
                       'pop', (SELECT jsonb_build_object('gate', k.gate, 'amount', k.amount, 'realPaid', k.real_paid) FROM pops AS k WHERE k.round_id = c.id))
                   ORDER BY c.sid DESC)
              FROM recent AS c), '[]'::jsonb))
$$;

REVOKE ALL ON FUNCTION game.taixiu_admin_gates(bigint), game.taixiu_admin_round(smallint, bigint), game.taixiu_admin_board(smallint),
                       game.taixiu_admin_day(smallint, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.taixiu_admin_round(smallint, bigint), game.taixiu_admin_board(smallint), game.taixiu_admin_day(smallint, timestamptz)
    TO backoffice_app;

-- What they read (V140, V577 and V772 grant part of it to the same role; repeated so that this file stands alone). Of a bet: no login.
GRANT SELECT ON game.round, game.round_side, game.round_player, game.taixiu_result_override TO admin_board_reader;
GRANT SELECT (id, request_id, round_id, player_id, side, amount) ON game.bet TO admin_board_reader;
GRANT SELECT (round_id, side, request_id, identity_ids) ON game.crowd_chunk TO admin_board_reader;
GRANT SELECT (player_id) ON game.crowd_pool TO admin_board_reader;
GRANT SELECT (id, game_id, round_id, gate, asked_by, asked_at, status, amount, origin) ON game.jackpot_pop TO admin_board_reader;
GRANT SELECT (pop_id, player_id, wallet, won) ON game.jackpot_share TO admin_board_reader;
ALTER FUNCTION game.taixiu_admin_gates(bigint)                OWNER TO admin_board_reader;
ALTER FUNCTION game.taixiu_admin_round(smallint, bigint)      OWNER TO admin_board_reader;
ALTER FUNCTION game.taixiu_admin_board(smallint)              OWNER TO admin_board_reader;
ALTER FUNCTION game.taixiu_admin_day(smallint, timestamptz)   OWNER TO admin_board_reader;
