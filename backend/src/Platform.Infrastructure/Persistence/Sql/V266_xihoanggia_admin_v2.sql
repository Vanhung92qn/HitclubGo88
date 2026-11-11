-- Xi Hoang Gia (gid 422): the admin page, version 2 (docs/THIET-KE-XI-HOANG-GIA.md section 18.7), P8, read-only. The owner, 2026-11-11:
-- the steering page is "lon xon, don so"; redo it modern, with motion, full of information and easy to use, in the game's own look (as Sun
-- Rong's and Ky Lan's version 2). Who sits and bets at each table, the round as it stands, the round that ended last, the business day and
-- one round opened from the history; nothing here writes. Modelled on Ky Lan's V294, with Xi Dach's board: a round's money is per player
-- (positions) and per hand and gate (bets); its result is each hand's against the dealer's cards at its check, which XiDachResultAdmin works
-- out by the game's own rules (one copy of them), as it does the hands' counts and kinds.
--
--   * game.xidach_admin_round_body(p_round_id): one round as every view below shows it - its limits and times, the dealer's cards, every
--     hand (a guest's with its shown bet), every bet's total, every position, the lever that steered it and the set result applied to it.
--     Invoker rights, owned by admin_board_reader: it runs inside the definer functions below, as their owner, and lends nobody a right.
--   * game.xidach_admin_players(p_round_id): a round's people (a position is a wallet's: guests have none), as the other boards show them -
--     username, display name, kind, effective label, balance (main + safe), lifetime net (report.player_lifetime), the latest login's IP,
--     the stake, what came back, the double loss asked and paid. Invoker rights, owned by admin_board_reader.
--   * game.xidach_admin_table (replaced, same signature): each table's limits, who sits (people and guests, in the order they came), its
--     newest round through the body, and 'last': the round that ended last before it (settled or refunded) with its people. The history is
--     the newest 60 settled rounds that took real money (a round of guests alone moves none), read from the positions' key backwards; each
--     with its level and its count of guest hands. 'bettors' and 'orders' as V264.
--   * game.xidach_admin_day(p_game_id, p_since): the rounds that ended since p_since - 🔴 the start of the business day, which the admin
--     process computes with the business calendar (CLAUDE.md rule 14), never SQL - with real money in them: totals, each gate's stake, the
--     levers (set results applied and reached, auto-lose), each player's, and the newest 1,000 of those rounds (the dealer's cards, the
--     money) for the house's curve and the dealer's outcomes. A refunded round is money back: counted apart, in neither the stakes nor the
--     returns.
--   * game.xidach_admin_round(p_game_id, p_gn): one round by its number - the body, its table, its people, its moves (who drew or stood
--     when); null when the game has no such round (or P7b compacted it).
--
-- Every function: owned by admin_board_reader (NOLOGIN, V140); the three definers EXECUTE to backoffice_app alone. New column grants to
-- admin_board_reader: a table's limits and always-on flag, a seat's and a guest's arrival (and a guest's shown wallet, an idle seat's count),
-- and the moves' kind, hand and time - never a command id. Live-safe: functions and grants only.

GRANT SELECT (entry, main_most, side_least, side_most, always_on) ON game.xidach_table TO admin_board_reader;
GRANT SELECT (joined_at, idle_rounds) ON game.xidach_seat TO admin_board_reader;
GRANT SELECT (joined_at, wallet_shown) ON game.xidach_guest TO admin_board_reader;
GRANT SELECT (round_id, player_id, kind, hand_no, made_at) ON game.xidach_move TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------------------------
-- One round, as every view shows it
-- ---------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.xidach_admin_round_body(p_round_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'id', r.id,
               'gn', r.gn,
               'tableId', r.table_id,
               'status', r.status,
               'solo', r.solo,
               'stake', r.stake,
               'mainMost', r.main_most,
               'sideLeast', r.side_least,
               'sideMost', r.side_most,
               'opensAt', r.opens_at,
               'bettingAt', r.betting_at,
               'closesAt', r.closes_at,
               'dealtAt', r.dealt_at,
               'drawAt', r.draw_at,
               'autoDrawAt', r.auto_draw_at,
               'hostAt', r.host_at,
               'resultAt', r.result_at,
               'finishAt', r.finish_at,
               'endAt', r.end_at,
               'endsAt', r.ends_at,
               'settledAt', r.settled_at,
               'voidedAt', r.voided_at,
               'turnHand', r.turn_hand,
               'turnEndsAt', r.turn_ends_at,
               'dealer', to_jsonb(r.dealer_cards),
               'steered', r.steered,
               'lever', CASE WHEN o.id IS NOT NULL THEN 'set' WHEN r.steered THEN 'auto' END,
               'order', CASE WHEN o.id IS NOT NULL THEN jsonb_build_object(
                                 'id', o.id, 'kind', o.kind, 'points', o.points, 'pair', o.pair, 'reached', o.reached, 'reason', o.reason,
                                 'createdBy', o.created_by, 'createdAt', o.created_at, 'appliedAt', o.applied_at, 'note', o.note) END,
               'hands', coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                              'playerId', h.player_id,
                              'name', p.display_name,
                              'handNo', h.hand_no,
                              'cards', to_jsonb(h.cards),
                              'stood', h.stood,
                              'autoDrawn', h.auto_drawn,
                              'dealerCount', h.dealer_count,
                              'guestBet', (SELECT gb.amount FROM game.xidach_guest_bet AS gb
                                            WHERE gb.round_id = h.round_id AND gb.player_id = h.player_id))
                          ORDER BY h.player_id, h.hand_no)
                     FROM game.xidach_hand AS h
                     JOIN identity.player AS p ON p.id = h.player_id
                    WHERE h.round_id = r.id), '[]'::jsonb),
               'bets', coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                              'playerId', b.player_id, 'handNo', b.hand_no, 'gate', b.gate, 'targetId', b.target_id, 'total', b.total)
                          ORDER BY b.player_id, b.hand_no, b.gate, b.target_id)
                     FROM (SELECT x.player_id, x.hand_no, x.gate, x.target_id, max(x.total) AS total
                             FROM game.xidach_bet AS x
                            WHERE x.round_id = r.id
                            GROUP BY x.player_id, x.hand_no, x.gate, x.target_id) AS b), '[]'::jsonb),
               'positions', coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                              'playerId', rp.player_id, 'name', p.display_name, 'kind', p.kind, 'stake', rp.stake,
                              'returned', rp.returned, 'extraDue', rp.extra_due, 'extraPaid', rp.extra_paid)
                          ORDER BY rp.player_id)
                     FROM game.xidach_round_player AS rp
                     JOIN identity.player AS p ON p.id = rp.player_id
                    WHERE rp.round_id = r.id), '[]'::jsonb))
      FROM game.xidach_round AS r
      LEFT JOIN LATERAL (
          SELECT x.* FROM game.xidach_result_override AS x WHERE x.round_id = r.id AND x.status = 2 ORDER BY x.id DESC LIMIT 1
      ) AS o ON true
     WHERE r.id = p_round_id;
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- A round's people
-- ---------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.xidach_admin_players(p_round_id bigint)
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
               'extraDue', rp.extra_due,
               'extraPaid', rp.extra_paid,
               'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                     WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
               'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
               'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                       WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                       ORDER BY lg.last_used_at DESC
                       LIMIT 1),
               'firstBetAt', rp.first_bet_at)
           ORDER BY rp.stake DESC, rp.player_id), '[]'::jsonb)
      FROM game.xidach_round_player AS rp
      JOIN identity.player AS p ON p.id = rp.player_id
     WHERE rp.round_id = p_round_id;
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- The board (V264's, replaced): each table with who sits, its newest round and the round that ended last
-- ---------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.xidach_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH shown AS (
        SELECT t.id, t.kind, t.owner_id, t.stake, t.entry, t.main_most, t.side_least, t.side_most, t.capacity, t.always_on
          FROM game.xidach_table AS t
         WHERE t.game_id = p_game_id
           AND (t.kind = 1
                OR EXISTS (SELECT 1 FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)
                OR EXISTS (SELECT 1 FROM game.xidach_round AS r WHERE r.table_id = t.id AND r.status IN (1, 2, 3))
                OR EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.table_id = t.id AND o.status = 1))
    ),
    newest AS (
        SELECT DISTINCT ON (r.table_id) r.id, r.table_id
          FROM game.xidach_round AS r
          JOIN shown AS t ON t.id = r.table_id
         ORDER BY r.table_id, r.id DESC
    ),
    settled AS (
        -- The newest rounds real money was in, from the positions' key backwards (round ids grow; ix on (round_id, player_id)), so a table's
        -- rounds of guests alone never push them out; the few still live or refunded among them drop at the status.
        SELECT r.id, r.gn, r.table_id, r.solo, r.stake, r.dealer_cards, r.steered, r.settled_at
          FROM (SELECT DISTINCT k.round_id FROM game.xidach_round_player AS k ORDER BY k.round_id DESC LIMIT 400) AS m
          JOIN game.xidach_round AS r ON r.id = m.round_id
         WHERE r.game_id = p_game_id AND r.status = 4
         ORDER BY r.id DESC
         LIMIT 60
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'tables', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.id,
                       'kind', t.kind,
                       'stake', t.stake,
                       'entry', t.entry,
                       'mainMost', t.main_most,
                       'sideLeast', t.side_least,
                       'sideMost', t.side_most,
                       'capacity', t.capacity,
                       'alwaysOn', t.always_on,
                       'owner', (SELECT jsonb_build_object('id', p.id, 'name', p.display_name, 'username', p.username, 'effLabel', coalesce(p.label, p.kind))
                                   FROM identity.player AS p WHERE p.id = t.owner_id),
                       'seated', (SELECT count(*) FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL),
                       'guests', (SELECT count(*) FROM game.xidach_guest AS g WHERE g.table_id = t.id AND g.left_at IS NULL),
                       'seats', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'playerId', s.player_id, 'name', p.display_name, 'username', p.username, 'kind', p.kind,
                                      'effLabel', coalesce(p.label, p.kind), 'joinedAt', s.joined_at, 'idleRounds', s.idle_rounds)
                                  ORDER BY s.joined_at, s.player_id)
                             FROM game.xidach_seat AS s
                             JOIN identity.player AS p ON p.id = s.player_id
                            WHERE s.table_id = t.id AND s.left_at IS NULL), '[]'::jsonb),
                       'guestSeats', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'playerId', g.player_id, 'name', p.display_name, 'joinedAt', g.joined_at, 'wallet', g.wallet_shown)
                                  ORDER BY g.joined_at, g.player_id)
                             FROM game.xidach_guest AS g
                             JOIN identity.player AS p ON p.id = g.player_id
                            WHERE g.table_id = t.id AND g.left_at IS NULL), '[]'::jsonb),
                       'round', (SELECT game.xidach_admin_round_body(n.id) FROM newest AS n WHERE n.table_id = t.id),
                       'last', (
                           SELECT game.xidach_admin_round_body(l.id) || jsonb_build_object('players', game.xidach_admin_players(l.id))
                             FROM game.xidach_round AS l
                            WHERE l.table_id = t.id AND l.status IN (4, 6)
                              AND l.id < coalesce((SELECT n.id FROM newest AS n WHERE n.table_id = t.id), 0)
                            ORDER BY l.id DESC
                            LIMIT 1),
                       'pending', (
                           SELECT jsonb_build_object(
                                      'id', o.id, 'kind', o.kind, 'points', o.points, 'pair', o.pair,
                                      'createdBy', o.created_by, 'createdAt', o.created_at, 'note', o.note)
                             FROM game.xidach_result_override AS o
                            WHERE o.table_id = t.id AND o.status = 1))
                   ORDER BY t.kind, t.stake, t.id)
              FROM shown AS t
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'tableId', r.table_id,
                       'gn', r.gn,
                       'stake', rp.stake,
                       'returned', rp.returned,
                       'extraPaid', rp.extra_paid,
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM newest AS n
              JOIN game.xidach_round AS r ON r.id = n.id
              JOIN game.xidach_round_player AS rp ON rp.round_id = r.id
              JOIN identity.player AS p ON p.id = rp.player_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(to_jsonb(x) ORDER BY x.id DESC)
              FROM (SELECT o.id,
                           o.table_id   AS "tableId",
                           o.kind,
                           o.points,
                           o.pair,
                           o.status,
                           o.created_by AS "createdBy",
                           o.created_at AS "createdAt",
                           o.note,
                           (SELECT r.gn FROM game.xidach_round AS r WHERE r.id = o.round_id) AS gn,
                           o.applied_at AS "appliedAt",
                           o.reached,
                           o.reason
                      FROM game.xidach_result_override AS o
                      JOIN game.xidach_table AS t ON t.id = o.table_id
                     WHERE t.game_id = p_game_id
                     ORDER BY o.id DESC
                     LIMIT 20) AS x
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn,
                       'tableId', h.table_id,
                       'solo', h.solo,
                       'stake', h.stake,
                       'dealer', to_jsonb(h.dealer_cards),
                       'settledAt', h.settled_at,
                       'players', (SELECT count(*) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id),
                       'guests', (SELECT count(*) FROM game.xidach_guest_bet AS gb WHERE gb.round_id = h.id),
                       'staked', (SELECT coalesce(sum(rp.stake), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'returned', (SELECT coalesce(sum(rp.returned), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'extraPaid', (SELECT coalesce(sum(rp.extra_paid), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'steered', h.steered,
                       'lever', CASE WHEN EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.round_id = h.id AND o.status = 2) THEN 'set'
                                     WHEN h.steered THEN 'auto' END,
                       'order', (SELECT jsonb_build_object('kind', o.kind, 'points', o.points, 'pair', o.pair, 'reached', o.reached)
                                   FROM game.xidach_result_override AS o WHERE o.round_id = h.id AND o.status = 2
                                  ORDER BY o.id DESC LIMIT 1))
                   ORDER BY h.gn DESC)
              FROM settled AS h
        ), '[]'::jsonb)
    );
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- The business day so far: {"since", "totals", "gates", "players", "rounds"}. 'rounds' is the newest 1,000 rounds real money was in, for the
-- house's curve and the dealer's outcomes (XiDachResultAdmin names each dealer's hand by the rules).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.xidach_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        -- ix_xidach_round_ended (V261) is on this very expression and predicate.
        SELECT r.id, r.gn, r.table_id, r.solo, r.stake AS level, r.status, r.dealer_cards, r.steered,
               coalesce(r.settled_at, r.voided_at, r.ends_at) AS ended_at
          FROM game.xidach_round AS r
         WHERE r.status IN (4, 5, 6) AND coalesce(r.settled_at, r.voided_at, r.ends_at) >= p_since AND r.game_id = p_game_id
    ),
    played AS (
        SELECT e.*
          FROM ended AS e
         WHERE e.status IN (4, 6) AND EXISTS (SELECT 1 FROM game.xidach_round_player AS rp WHERE rp.round_id = e.id)
    ),
    positions AS (
        SELECT e.id AS round_id, e.ended_at, rp.player_id,
               CASE WHEN e.status = 4 THEN rp.stake ELSE 0 END AS stake,
               CASE WHEN e.status = 4 THEN coalesce(rp.returned, 0) ELSE 0 END AS returned,
               CASE WHEN e.status = 4 THEN coalesce(rp.extra_paid, 0) ELSE 0 END AS extra_paid,
               CASE WHEN e.status = 6 THEN rp.stake ELSE 0 END AS refunded
          FROM played AS e
          JOIN game.xidach_round_player AS rp ON rp.round_id = e.id
    ),
    applied AS (
        SELECT o.round_id, o.reached
          FROM game.xidach_result_override AS o
          JOIN played AS e ON e.id = o.round_id
         WHERE o.status = 2 AND e.status = 4
    ),
    totals AS (
        -- A bet row holds the total asked on its gate so far: a gate's stake is its greatest total.
        SELECT x.round_id, x.player_id, x.hand_no, x.gate, x.target_id, max(x.total) AS total
          FROM game.xidach_bet AS x
          JOIN played AS e ON e.id = x.round_id AND e.status = 4
         GROUP BY x.round_id, x.player_id, x.hand_no, x.gate, x.target_id
    ),
    by_player AS (
        SELECT x.player_id,
               count(*) FILTER (WHERE x.stake > 0) AS rounds,
               count(*) FILTER (WHERE x.stake > 0 AND x.returned - x.extra_paid > x.stake) AS wins,
               count(*) FILTER (WHERE x.stake > 0 AND x.returned - x.extra_paid < x.stake) AS losses,
               sum(x.stake)::bigint AS stake, sum(x.returned)::bigint AS returned, sum(x.extra_paid)::bigint AS extra_paid,
               sum(x.refunded)::bigint AS refunded, max(x.ended_at) AS last_at
          FROM positions AS x
         GROUP BY x.player_id
    ),
    by_round AS (
        SELECT e.id, e.gn, e.table_id, e.solo, e.level, e.status, e.dealer_cards, e.steered, e.ended_at,
               sum(x.stake)::bigint AS stake, sum(x.returned)::bigint AS returned, sum(x.extra_paid)::bigint AS extra_paid,
               sum(x.refunded)::bigint AS refunded, count(*) AS players
          FROM played AS e
          JOIN positions AS x ON x.round_id = e.id
         GROUP BY e.id, e.gn, e.table_id, e.solo, e.level, e.status, e.dealer_cards, e.steered, e.ended_at
    )
    SELECT jsonb_build_object(
        'since', p_since,
        'totals', jsonb_build_object(
            'rounds', (SELECT count(*) FROM played WHERE status = 4),
            'voided', (SELECT count(*) FROM played WHERE status = 6),
            'guestRounds', (SELECT count(*) FROM ended AS e
                             WHERE e.status = 4 AND NOT EXISTS (SELECT 1 FROM game.xidach_round_player AS rp WHERE rp.round_id = e.id)),
            'emptyRounds', (SELECT count(*) FROM ended WHERE status = 5),
            'players', (SELECT count(DISTINCT player_id) FROM positions),
            'stake', (SELECT coalesce(sum(stake), 0) FROM positions)::bigint,
            'returned', (SELECT coalesce(sum(returned), 0) FROM positions)::bigint,
            'extraPaid', (SELECT coalesce(sum(extra_paid), 0) FROM positions)::bigint,
            'refunded', (SELECT coalesce(sum(refunded), 0) FROM positions)::bigint,
            'set', (SELECT count(*) FROM applied),
            'reached', (SELECT count(*) FROM applied WHERE reached),
            'auto', (SELECT count(*) FROM played AS e
                      WHERE e.status = 4 AND e.steered AND NOT EXISTS (SELECT 1 FROM applied AS a WHERE a.round_id = e.id))
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake, 'bets', g.bets, 'bettors', g.bettors) ORDER BY g.gate)
              FROM (SELECT t.gate, sum(t.total)::bigint AS stake, count(*) AS bets, count(DISTINCT t.player_id) AS bettors
                      FROM totals AS t
                     GROUP BY t.gate) AS g
        ), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', x.player_id, 'name', p.display_name, 'username', p.username, 'effLabel', coalesce(p.label, p.kind),
                       'rounds', x.rounds, 'wins', x.wins, 'losses', x.losses,
                       'stake', x.stake, 'returned', x.returned, 'extraPaid', x.extra_paid, 'refunded', x.refunded, 'lastAt', x.last_at)
                   ORDER BY x.stake DESC, x.player_id)
              FROM (SELECT * FROM by_player ORDER BY stake DESC, player_id LIMIT 200) AS x
              JOIN identity.player AS p ON p.id = x.player_id
        ), '[]'::jsonb),
        'rounds', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', y.gn, 'tableId', y.table_id, 'solo', y.solo, 'level', y.level, 'endedAt', y.ended_at, 'voided', y.status = 6,
                       'dealer', to_jsonb(y.dealer_cards), 'steered', y.steered,
                       'lever', CASE WHEN EXISTS (SELECT 1 FROM applied AS a WHERE a.round_id = y.id) THEN 'set' WHEN y.steered THEN 'auto' END,
                       'reached', (SELECT a.reached FROM applied AS a WHERE a.round_id = y.id LIMIT 1),
                       'stake', y.stake, 'returned', y.returned, 'extraPaid', y.extra_paid, 'refunded', y.refunded, 'players', y.players)
                   ORDER BY y.gn)
              FROM (SELECT * FROM by_round ORDER BY gn DESC LIMIT 1000) AS y
        ), '[]'::jsonb)
    );
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- One round by its number: the body, its table, its people, its moves; null when the game has no such round.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.xidach_admin_round(p_game_id smallint, p_gn bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT game.xidach_admin_round_body(r.id)
           || jsonb_build_object(
                  'table', jsonb_build_object(
                      'id', t.id, 'kind', t.kind, 'capacity', t.capacity,
                      'owner', (SELECT jsonb_build_object('id', p.id, 'name', p.display_name, 'username', p.username)
                                  FROM identity.player AS p WHERE p.id = t.owner_id)),
                  'players', game.xidach_admin_players(r.id),
                  'moves', coalesce((
                      SELECT jsonb_agg(jsonb_build_object(
                                 'playerId', m.player_id, 'name', p.display_name, 'kind', m.kind, 'handNo', m.hand_no, 'madeAt', m.made_at)
                             ORDER BY m.made_at, m.player_id, m.hand_no)
                        FROM game.xidach_move AS m
                        JOIN identity.player AS p ON p.id = m.player_id
                       WHERE m.round_id = r.id), '[]'::jsonb))
      FROM game.xidach_round AS r
      JOIN game.xidach_table AS t ON t.id = r.table_id
     WHERE r.game_id = p_game_id AND r.gn = p_gn;
$$;

REVOKE ALL ON FUNCTION game.xidach_admin_round_body(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.xidach_admin_players(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.xidach_admin_day(smallint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.xidach_admin_round(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.xidach_admin_day(smallint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.xidach_admin_round(smallint, bigint) TO backoffice_app;

ALTER FUNCTION game.xidach_admin_round_body(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.xidach_admin_players(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.xidach_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.xidach_admin_round(smallint, bigint) OWNER TO admin_board_reader;
