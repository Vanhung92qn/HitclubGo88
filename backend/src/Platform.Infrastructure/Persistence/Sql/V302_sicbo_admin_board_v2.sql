-- Sicbo (gid 407): the admin page, version 2 (docs/THIET-KE-SICBO-ADMIN.md section 10), P8, read-only. The owner, 2026-11-11: the
-- steering page redesigned with Sicbo's own look, modern, full of information and of motion; the auto-lose % lives on the auto-lose
-- page alone (the owner, 2026-11-08). Who bet, what each one won or lost, round by round and over the business day; nothing here
-- writes. Modelled on Ky Lan's V294 and Sun Rong's V234 (same shape), over Sicbo's board of V301: a round's result is three dice and
-- maybe a Thiem Thu bonus, its bets are on gates 1..52, its close may have been steered (V300: a set result applied, or auto-lose).
--
--   * game.sicbo_admin_players(p_game_id, p_round_id): a round's people (kind <> 2, as V301's period counts them; the virtual table
--     writes no row), as the other boards show them - username, display name, kind, effective label (coalesce(label, kind)),
--     balance (main + safe), lifetime net (report.player_lifetime), the latest login's IP; its stake on each gate and in all, its bet
--     rows, what it returned once settled (stake included), when it first bet. Invoker rights, owned by admin_board_reader: it runs
--     inside the three definer functions below, as their owner, and lends nobody else a right. p_game_id is not read (the round id
--     says it all); it keeps the signature of the other boards' helpers.
--   * game.sicbo_admin_table (replaced, same signature): 'bettors' of the newest round from the helper (now with their bets and
--     first bet); 'last', the round that ended last (settled or refunded) with its result, its lever and its people; 'log', the 30
--     newest set results whatever came of them. 'autoLosePercent' leaves the board: the % is set and shown on the auto-lose page.
--     Everything else is V301's, unchanged: a round's dice and bonus only once its bets are closed, its settle and end times only
--     then, and never its result_key.
--   * game.sicbo_admin_day(p_game_id, p_since): the rounds that ended since p_since - 🔴 the start of the business day, which the
--     admin process computes with the business calendar (CLAUDE.md rule 14), never SQL - their totals, what the dice showed (each
--     face, each total 3..18, Tai / Xiu / Bao, the bonuses), each person's (stake, returned, refunds) and the rounds people bet in,
--     for the house's curve. A refunded round is money back: counted apart, in neither the stakes nor the returns.
--   * game.sicbo_admin_round(p_game_id, p_gn): one round as the page opens it - its schedule, its result (V301's rule: only once
--     closed), what was drawn when it was steered, its gates' real money, its people, its set results; null when the game has no
--     such round.
--
-- Every function: owned by admin_board_reader (NOLOGIN, V140); the three definers EXECUTE to backoffice_app alone. Every table it
-- reads is already granted to admin_board_reader (V140's game.sicbo_round, game.sicbo_round_player, identity and ledger; V301's
-- game.sicbo_round_gate, game.sicbo_result_override and game.sicbo_bet's round_id, player_id, gate, amount). Live-safe:
-- functions and grants only, nothing a running round holds a lock on.

CREATE FUNCTION game.sicbo_admin_players(p_game_id smallint, p_round_id bigint)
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
                   SELECT jsonb_agg(jsonb_build_object('gate', s.gate, 'stake', s.stake) ORDER BY s.gate)
                     FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                             FROM game.sicbo_bet AS b
                            WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                            GROUP BY b.gate) AS s
               ), '[]'::jsonb),
               'bets', (SELECT count(b.amount) FROM game.sicbo_bet AS b WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id),
               'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                     WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
               'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
               'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                       WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                       ORDER BY lg.last_used_at DESC
                       LIMIT 1),
               'firstBetAt', rp.first_bet_at)
           ORDER BY rp.stake DESC, rp.player_id), '[]'::jsonb)
      FROM game.sicbo_round_player AS rp
      JOIN identity.player AS p ON p.id = rp.player_id
     WHERE rp.round_id = p_round_id AND p.kind <> 2;
$$;

CREATE OR REPLACE FUNCTION game.sicbo_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.ends_at,
               r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.steered,
               r.drawn_die1, r.drawn_die2, r.drawn_die3, r.drawn_bonus_gate, r.drawn_bonus_multiplier
          FROM game.sicbo_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    ),
    ended AS (
        -- The round that ended last: the newest itself between its settlement and the next opening.
        SELECT r.id, r.gn, r.status, r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.steered,
               r.drawn_die1, r.drawn_die2, r.drawn_die3, r.drawn_bonus_gate, r.drawn_bonus_multiplier,
               coalesce(r.settled_at, r.voided_at) AS ended_at
          FROM game.sicbo_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4)
         ORDER BY r.gn DESC
         LIMIT 1
    ),
    played AS (
        SELECT r.id, r.gn, r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.steered,
               r.drawn_die1, r.drawn_die2, r.drawn_die3, r.drawn_bonus_gate, r.drawn_bonus_multiplier, r.settled_at
          FROM game.sicbo_round AS r
         WHERE r.game_id = p_game_id AND r.status = 3
         ORDER BY r.gn DESC
         LIMIT 60
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       -- Before the close they say whether the drawn result has a bonus (22 s against 10): not shown.
                       CASE WHEN l.status <> 1 THEN l.settles_at END AS "settlesAt",
                       CASE WHEN l.status <> 1 THEN l.ends_at END    AS "endsAt",
                       CASE WHEN l.status IN (2, 3) THEN jsonb_build_array(l.die1, l.die2, l.die3) END AS dice,
                       CASE WHEN l.status IN (2, 3) AND l.bonus_gate IS NOT NULL
                            THEN jsonb_build_object('gate', l.bonus_gate, 'multiple', l.bonus_multiplier) END AS bonus,
                       l.steered,
                       CASE WHEN EXISTS (SELECT 1 FROM game.sicbo_result_override AS o WHERE o.round_id = l.id AND o.status = 2) THEN 'set'
                            WHEN l.steered THEN 'auto' END AS lever,
                       CASE WHEN l.steered
                            THEN jsonb_build_object(
                                     'dice', jsonb_build_array(l.drawn_die1, l.drawn_die2, l.drawn_die3),
                                     'bonus', CASE WHEN l.drawn_bonus_gate IS NOT NULL
                                                   THEN jsonb_build_object('gate', l.drawn_bonus_gate, 'multiple', l.drawn_bonus_multiplier) END)
                       END AS drawn,
                       (SELECT count(*) FROM game.sicbo_round_player AS p WHERE p.round_id = l.id) AS players,
                       (SELECT coalesce(sum(p.stake), 0) FROM game.sicbo_round_player AS p WHERE p.round_id = l.id)::bigint AS staked,
                       (SELECT sum(p.returned) FROM game.sicbo_round_player AS p WHERE p.round_id = l.id AND l.status = 3)::bigint AS returned
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.sicbo_bet AS b WHERE b.round_id = g.round_id AND b.gate = g.gate))
                   ORDER BY g.gate)
              FROM game.sicbo_round_gate AS g JOIN live AS l ON l.id = g.round_id
             WHERE g.stake > 0
        ), '[]'::jsonb),
        'bettors', coalesce((SELECT game.sicbo_admin_players(p_game_id, l.id) FROM live AS l), '[]'::jsonb),
        'last', (
            SELECT jsonb_build_object(
                       'gn', e.gn,
                       'status', e.status,
                       -- A refunded round was frozen from taking bets (1 -> 5 -> 4): its draw was never shown.
                       'dice', CASE WHEN e.status = 3 THEN jsonb_build_array(e.die1, e.die2, e.die3) END,
                       'bonus', CASE WHEN e.status = 3 AND e.bonus_gate IS NOT NULL
                                     THEN jsonb_build_object('gate', e.bonus_gate, 'multiple', e.bonus_multiplier) END,
                       'steered', e.steered,
                       'lever', CASE WHEN EXISTS (SELECT 1 FROM game.sicbo_result_override AS o WHERE o.round_id = e.id AND o.status = 2) THEN 'set'
                                     WHEN e.steered THEN 'auto' END,
                       'drawn', CASE WHEN e.steered
                                     THEN jsonb_build_object(
                                              'dice', jsonb_build_array(e.drawn_die1, e.drawn_die2, e.drawn_die3),
                                              'bonus', CASE WHEN e.drawn_bonus_gate IS NOT NULL
                                                            THEN jsonb_build_object('gate', e.drawn_bonus_gate, 'multiple', e.drawn_bonus_multiplier) END)
                                END,
                       'endedAt', e.ended_at,
                       'players', game.sicbo_admin_players(p_game_id, e.id))
              FROM ended AS e
        ),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn,
                       'dice', jsonb_build_array(h.die1, h.die2, h.die3),
                       'bonus', CASE WHEN h.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', h.bonus_gate, 'multiple', h.bonus_multiplier) END,
                       'settledAt', h.settled_at,
                       'players', (SELECT count(*) FROM game.sicbo_round_player AS p WHERE p.round_id = h.id),
                       'staked', (SELECT coalesce(sum(p.stake), 0) FROM game.sicbo_round_player AS p WHERE p.round_id = h.id)::bigint,
                       'returned', (SELECT coalesce(sum(p.returned), 0) FROM game.sicbo_round_player AS p WHERE p.round_id = h.id)::bigint,
                       'steered', h.steered,
                       'lever', CASE WHEN EXISTS (SELECT 1 FROM game.sicbo_result_override AS o WHERE o.round_id = h.id AND o.status = 2) THEN 'set'
                                     WHEN h.steered THEN 'auto' END,
                       'drawn', CASE WHEN h.steered
                                     THEN jsonb_build_object(
                                              'dice', jsonb_build_array(h.drawn_die1, h.drawn_die2, h.drawn_die3),
                                              'bonus', CASE WHEN h.drawn_bonus_gate IS NOT NULL
                                                            THEN jsonb_build_object('gate', h.drawn_bonus_gate, 'multiple', h.drawn_bonus_multiplier) END)
                                END)
                   ORDER BY h.gn DESC)
              FROM played AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT (SELECT r.gn FROM game.sicbo_round AS r WHERE r.id = o.round_id) AS gn,
                       jsonb_build_array(o.die1, o.die2, o.die3) AS dice,
                       CASE WHEN o.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', o.bonus_gate, 'multiple', o.bonus_multiplier) END AS bonus,
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.sicbo_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'lastOrder', (
            SELECT to_jsonb(z) FROM (
                SELECT (SELECT r.gn FROM game.sicbo_round AS r WHERE r.id = o.round_id) AS gn,
                       o.status,
                       jsonb_build_array(o.die1, o.die2, o.die3) AS dice,
                       CASE WHEN o.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', o.bonus_gate, 'multiple', o.bonus_multiplier) END AS bonus,
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.applied_at AS "appliedAt", o.reason
                  FROM game.sicbo_result_override AS o
                 WHERE o.game_id = p_game_id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS z
        ),
        'log', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', o.id,
                       'gn', (SELECT r.gn FROM game.sicbo_round AS r WHERE r.id = o.round_id),
                       'status', o.status,
                       'dice', jsonb_build_array(o.die1, o.die2, o.die3),
                       'bonus', CASE WHEN o.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', o.bonus_gate, 'multiple', o.bonus_multiplier) END,
                       'createdBy', o.created_by, 'createdAt', o.created_at, 'appliedAt', o.applied_at, 'reason', o.reason, 'note', o.note)
                   ORDER BY o.id DESC)
              FROM (SELECT * FROM game.sicbo_result_override AS s WHERE s.game_id = p_game_id ORDER BY s.id DESC LIMIT 30) AS o
        ), '[]'::jsonb)
    );
$$;

-- ---------------------------------------------------------------------------------------------------
-- The business day so far: {"since", "totals", "faces", "sums", "types", "bonuses", "players", "rounds"}. 'faces' counts each die
-- face 1..6 over every settled round's three dice; 'sums' each total 3..18; 'types' Tai (11-17), Xiu (4-10) and Bao (a triple),
-- as the client tells them; 'bonuses' the Thiem Thu bonuses by their multiple; 'rounds' the rounds people bet in, for the house's
-- curve.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.sicbo_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        -- ix_sicbo_round_ended (V016) is on this very expression.
        SELECT r.id, r.gn, r.status, r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.steered,
               coalesce(r.settled_at, r.voided_at) AS ended_at,
               EXISTS (SELECT 1 FROM game.sicbo_result_override AS o WHERE o.round_id = r.id AND o.status = 2) AS set_applied
          FROM game.sicbo_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= p_since
    ),
    settled AS (
        SELECT e.*, e.die1 + e.die2 + e.die3 AS total, (e.die1 = e.die2 AND e.die2 = e.die3) AS triple
          FROM ended AS e
         WHERE e.status = 3
    ),
    positions AS (
        SELECT e.id AS round_id, e.ended_at, rp.player_id,
               CASE WHEN e.status = 3 THEN rp.stake ELSE 0 END AS stake,
               CASE WHEN e.status = 3 THEN coalesce(rp.returned, 0) ELSE 0 END AS returned,
               CASE WHEN e.status = 4 THEN rp.stake ELSE 0 END AS refunded
          FROM ended AS e
          JOIN game.sicbo_round_player AS rp ON rp.round_id = e.id
          JOIN identity.player AS pl ON pl.id = rp.player_id AND pl.kind <> 2
    ),
    by_player AS (
        SELECT x.player_id,
               count(*) FILTER (WHERE x.stake > 0) AS rounds,
               count(*) FILTER (WHERE x.stake > 0 AND x.returned > x.stake) AS wins,
               count(*) FILTER (WHERE x.stake > 0 AND x.returned < x.stake) AS losses,
               sum(x.stake)::bigint AS stake, sum(x.returned)::bigint AS returned, sum(x.refunded)::bigint AS refunded,
               max(x.ended_at) AS last_at
          FROM positions AS x
         GROUP BY x.player_id
    ),
    by_round AS (
        SELECT e.id, e.gn, e.status, e.die1, e.die2, e.die3, e.bonus_gate, e.bonus_multiplier, e.steered, e.set_applied, e.ended_at,
               sum(x.stake)::bigint AS stake, sum(x.returned)::bigint AS returned, sum(x.refunded)::bigint AS refunded,
               count(*) AS players
          FROM ended AS e
          JOIN positions AS x ON x.round_id = e.id
         GROUP BY e.id, e.gn, e.status, e.die1, e.die2, e.die3, e.bonus_gate, e.bonus_multiplier, e.steered, e.set_applied, e.ended_at
    )
    SELECT jsonb_build_object(
        'since', p_since,
        'totals', jsonb_build_object(
            'rounds', (SELECT count(*) FROM settled),
            'voided', (SELECT count(*) FROM ended WHERE status = 4),
            'roundsWithBets', (SELECT count(DISTINCT round_id) FROM positions),
            'players', (SELECT count(DISTINCT player_id) FROM positions),
            'stake', (SELECT coalesce(sum(stake), 0) FROM positions)::bigint,
            'returned', (SELECT coalesce(sum(returned), 0) FROM positions)::bigint,
            'refunded', (SELECT coalesce(sum(refunded), 0) FROM positions)::bigint,
            'steered', (SELECT count(*) FROM settled WHERE steered),
            'setResults', (SELECT count(*) FROM settled WHERE set_applied),
            'autoLost', (SELECT count(*) FROM settled WHERE steered AND NOT set_applied),
            'bonuses', (SELECT count(*) FROM settled WHERE bonus_gate IS NOT NULL)
        ),
        'faces', (
            SELECT jsonb_agg(jsonb_build_object(
                       'face', f.face,
                       'count', (SELECT coalesce(sum((s.die1 = f.face)::int + (s.die2 = f.face)::int + (s.die3 = f.face)::int), 0) FROM settled AS s))
                   ORDER BY f.face)
              FROM generate_series(1, 6) AS f(face)
        ),
        'sums', coalesce((
            SELECT jsonb_agg(jsonb_build_object('total', g.total, 'rounds', g.rounds) ORDER BY g.total)
              FROM (SELECT s.total, count(*) AS rounds FROM settled AS s GROUP BY s.total) AS g
        ), '[]'::jsonb),
        'types', jsonb_build_object(
            'tai', (SELECT count(*) FROM settled WHERE NOT triple AND total >= 11),
            'xiu', (SELECT count(*) FROM settled WHERE NOT triple AND total <= 10),
            'bao', (SELECT count(*) FROM settled WHERE triple)
        ),
        'bonuses', coalesce((
            SELECT jsonb_agg(jsonb_build_object('multiple', g.bonus_multiplier, 'rounds', g.rounds) ORDER BY g.bonus_multiplier)
              FROM (SELECT s.bonus_multiplier, count(*) AS rounds FROM settled AS s WHERE s.bonus_gate IS NOT NULL GROUP BY s.bonus_multiplier) AS g
        ), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', x.player_id, 'name', p.display_name, 'username', p.username, 'effLabel', coalesce(p.label, p.kind),
                       'rounds', x.rounds, 'wins', x.wins, 'losses', x.losses,
                       'stake', x.stake, 'returned', x.returned, 'refunded', x.refunded, 'lastAt', x.last_at)
                   ORDER BY x.stake DESC, x.player_id)
              FROM (SELECT * FROM by_player ORDER BY stake DESC, player_id LIMIT 200) AS x
              JOIN identity.player AS p ON p.id = x.player_id
        ), '[]'::jsonb),
        'rounds', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', y.gn,
                       'dice', CASE WHEN y.status = 3 THEN jsonb_build_array(y.die1, y.die2, y.die3) END,
                       'bonus', CASE WHEN y.status = 3 AND y.bonus_gate IS NOT NULL
                                     THEN jsonb_build_object('gate', y.bonus_gate, 'multiple', y.bonus_multiplier) END,
                       'steered', y.steered,
                       'lever', CASE WHEN y.set_applied THEN 'set' WHEN y.steered THEN 'auto' END,
                       'endedAt', y.ended_at, 'voided', y.status = 4,
                       'stake', y.stake, 'returned', y.returned, 'refunded', y.refunded, 'players', y.players)
                   ORDER BY y.gn)
              FROM (SELECT * FROM by_round ORDER BY gn DESC LIMIT 500) AS y
        ), '[]'::jsonb)
    );
$$;

-- ---------------------------------------------------------------------------------------------------
-- One round by its number: {"round", "gates", "players", "levers"}; null when the game has no such round. Its result only once
-- its bets are closed (V301's rule), and never its result_key.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.sicbo_admin_round(p_game_id smallint, p_gn bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'round', jsonb_build_object(
            'gn', n.gn, 'status', n.status,
            'opensAt', n.opens_at, 'bettingAt', n.betting_at, 'closesAt', n.closes_at, 'revealsAt', n.reveals_at,
            'settlesAt', CASE WHEN n.status <> 1 THEN n.settles_at END,
            'endsAt', CASE WHEN n.status <> 1 THEN n.ends_at END,
            'closedAt', n.closed_at, 'settledAt', n.settled_at, 'voidedAt', n.voided_at,
            'dice', CASE WHEN n.status IN (2, 3) THEN jsonb_build_array(n.die1, n.die2, n.die3) END,
            'bonus', CASE WHEN n.status IN (2, 3) AND n.bonus_gate IS NOT NULL
                          THEN jsonb_build_object('gate', n.bonus_gate, 'multiple', n.bonus_multiplier) END,
            'steered', n.steered,
            'lever', CASE WHEN EXISTS (SELECT 1 FROM game.sicbo_result_override AS o WHERE o.round_id = n.id AND o.status = 2) THEN 'set'
                          WHEN n.steered THEN 'auto' END,
            'drawn', CASE WHEN n.steered
                          THEN jsonb_build_object(
                                   'dice', jsonb_build_array(n.drawn_die1, n.drawn_die2, n.drawn_die3),
                                   'bonus', CASE WHEN n.drawn_bonus_gate IS NOT NULL
                                                 THEN jsonb_build_object('gate', n.drawn_bonus_gate, 'multiple', n.drawn_bonus_multiplier) END)
                     END),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.sicbo_bet AS b WHERE b.round_id = g.round_id AND b.gate = g.gate))
                   ORDER BY g.gate)
              FROM game.sicbo_round_gate AS g
             WHERE g.round_id = n.id AND g.stake > 0
        ), '[]'::jsonb),
        'players', game.sicbo_admin_players(p_game_id, n.id),
        'levers', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', o.id, 'status', o.status,
                       'dice', jsonb_build_array(o.die1, o.die2, o.die3),
                       'bonus', CASE WHEN o.bonus_gate IS NOT NULL THEN jsonb_build_object('gate', o.bonus_gate, 'multiple', o.bonus_multiplier) END,
                       'createdBy', o.created_by, 'createdAt', o.created_at, 'appliedAt', o.applied_at, 'reason', o.reason, 'note', o.note)
                   ORDER BY o.id)
              FROM game.sicbo_result_override AS o
             WHERE o.round_id = n.id
        ), '[]'::jsonb)
    )
      FROM game.sicbo_round AS n
     WHERE n.game_id = p_game_id AND n.gn = p_gn;
$$;

REVOKE ALL ON FUNCTION game.sicbo_admin_players(smallint, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.sicbo_admin_day(smallint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.sicbo_admin_round(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.sicbo_admin_day(smallint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.sicbo_admin_round(smallint, bigint) TO backoffice_app;

ALTER FUNCTION game.sicbo_admin_players(smallint, bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.sicbo_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.sicbo_admin_round(smallint, bigint) OWNER TO admin_board_reader;
