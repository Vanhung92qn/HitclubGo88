-- Chắn's admin page (gid 408, docs/THIET-KE-CHAN.md section 15.5, step 11.3; owner approved 2026-11-07, Q22): two reads, SECURITY DEFINER,
-- owned by admin_board_reader (V140: NOLOGIN, a member of nothing), executed by backoffice_app only. The admin's role reads no round
-- directly: every card is in what these return - a round's setup (the deck drawn, the steer's deck and stock policy) and its moves - and
-- the admin host replays it with the pure rules (ChanAdmin), as the game host does.
--
--   game.chan_admin_table(gid, since): the switch and the levers (the bias, the bots, the auto-lose percent), every open table with its
--     seats (name, label, wallet) and its live round, the last orders (with whether their round went as asked), the last sixty rounds
--     ended, and the business day from p_since (rounds, wins, draws, rake, the people's and the bots' net, the rounds steered).
--   game.chan_admin_round(gid, round): one round, ended or live, to replay in full (the page's round detail).
--
-- Live: two functions and grants; no lock a running round holds.

CREATE FUNCTION game.chan_admin_round_body(p_round_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'id', r.id, 'gn', r.gn, 'tableId', r.table_id, 'status', r.status, 'rule', r.rule, 'denLang', r.den_lang, 'stake', r.stake,
               'mostPoints', r.most_points, 'cap', r.cap, 'playerIds', r.player_ids, 'holds', r.holds, 'drawer', r.drawer, 'streaks', r.streaks,
               'deck', r.deck, 'startedAt', r.started_at, 'startedMs', r.started_ms, 'endedAt', r.ended_at, 'winner', r.winner, 'nets', r.nets,
               'rakes', r.rakes, 'settledAt', r.settled_at, 'voidedAt', r.voided_at,
               'names', (SELECT jsonb_agg(coalesce(p.display_name, p.username) ORDER BY x.n)
                           FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
               'labels', (SELECT jsonb_agg(coalesce(p.label, p.kind) ORDER BY x.n)
                            FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
               'steer', (SELECT jsonb_build_object('lever', s.lever, 'orderId', s.order_id, 'targetPlayer', s.target_player, 'deck', s.deck,
                                                   'fed', s.fed, 'starved', s.starved)
                           FROM game.chan_steer AS s WHERE s.round_id = r.id),
               'moves', coalesce((SELECT jsonb_agg(jsonb_build_object('seq', m.seq, 'kind', m.kind, 'place', m.place, 'playerId', m.player_id,
                                                                      'move', m.move, 'atMs', m.at_ms) ORDER BY m.seq)
                                    FROM game.chan_move AS m WHERE m.round_id = r.id), '[]'::jsonb))
      FROM game.chan_round AS r
     WHERE r.id = p_round_id
$$;

CREATE FUNCTION game.chan_admin_table(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        SELECT r.id FROM game.chan_round AS r WHERE r.game_id = p_game_id AND r.status IN (2, 3) ORDER BY r.id DESC LIMIT 60
    ), day AS (
        SELECT count(DISTINCT r.id) AS rounds,
               count(DISTINCT r.id) FILTER (WHERE r.status = 2 AND r.winner IS NOT NULL) AS wins,
               count(DISTINCT r.id) FILTER (WHERE r.status = 2 AND r.winner IS NULL) AS draws,
               count(DISTINCT r.id) FILTER (WHERE r.status = 3) AS voided,
               coalesce(sum(rs.rake), 0) AS rake,
               coalesce(sum(rs.net) FILTER (WHERE p.kind <> 2), 0) AS people_net,
               coalesce(sum(rs.net) FILTER (WHERE p.kind = 2), 0) AS bots_net,
               count(DISTINCT r.id) FILTER (WHERE EXISTS (SELECT 1 FROM game.chan_steer AS s WHERE s.round_id = r.id)) AS steered
          FROM game.chan_round AS r
          JOIN game.chan_round_seat AS rs ON rs.round_id = r.id
          JOIN identity.player AS p ON p.id = rs.player_id
         WHERE r.game_id = p_game_id AND r.status IN (2, 3) AND coalesce(r.settled_at, r.voided_at) >= p_since
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'nowMs', floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint,
        'since', p_since,
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'settings', (SELECT jsonb_build_object('biasPercent', s.bias_percent, 'rankTest', s.rank_test, 'rankBot', s.rank_bot, 'rankVip', s.rank_vip,
                                               'rankOther', s.rank_other, 'bots', s.bots, 'updatedBy', s.updated_by, 'updatedAt', s.updated_at)
                       FROM game.chan_settings AS s WHERE s.game_id = p_game_id),
        'tables', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.id, 'kind', t.kind, 'code', t.code, 'hallType', t.hall_type, 'rule', t.rule, 'denLang', t.den_lang, 'stake', t.stake,
                       'capacity', t.capacity,
                       'seats', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'seatNo', s.seat_no, 'playerId', s.player_id, 'name', coalesce(p.display_name, p.username),
                                      'label', coalesce(p.label, p.kind), 'kind', p.kind, 'ready', s.ready, 'joinedAt', s.joined_at,
                                      'wallet', coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = s.player_id), 0))
                                  ORDER BY s.seat_no)
                             FROM game.chan_seat AS s JOIN identity.player AS p ON p.id = s.player_id
                            WHERE s.table_id = t.id AND s.left_at IS NULL), '[]'::jsonb),
                       'round', (SELECT game.chan_admin_round_body(r.id) FROM game.chan_round AS r
                                  WHERE r.table_id = t.id AND r.status = 1 ORDER BY r.id DESC LIMIT 1))
                   ORDER BY t.stake, t.id)
              FROM game.chan_table AS t
             WHERE t.game_id = p_game_id AND t.closed_at IS NULL), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(o.body ORDER BY o.id DESC) FROM (
                SELECT ho.id, jsonb_build_object(
                           'id', ho.id, 'playerId', ho.player_id, 'name', coalesce(p.display_name, p.username), 'kind', ho.kind, 'status', ho.status,
                           'createdBy', ho.created_by, 'note', ho.note, 'createdAt', ho.created_at, 'roundId', ho.round_id, 'gn', r.gn,
                           'appliedAt', ho.applied_at, 'reason', ho.reason, 'roundStatus', r.status,
                           'won', CASE WHEN r.status = 2 THEN coalesce(r.player_ids[r.winner + 1] = ho.player_id, false) END) AS body
                  FROM game.chan_hand_order AS ho
                  JOIN identity.player AS p ON p.id = ho.player_id
                  LEFT JOIN game.chan_round AS r ON r.id = ho.round_id
                 WHERE ho.game_id = p_game_id
                 ORDER BY ho.id DESC LIMIT 20) AS o), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', r.id, 'gn', r.gn, 'tableId', r.table_id, 'status', r.status, 'rule', r.rule, 'stake', r.stake, 'winner', r.winner,
                       'playerIds', r.player_ids, 'nets', r.nets, 'rakes', r.rakes, 'endedAt', coalesce(r.settled_at, r.voided_at),
                       'names', (SELECT jsonb_agg(coalesce(p.display_name, p.username) ORDER BY x.n)
                                   FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
                       'lever', (SELECT s.lever FROM game.chan_steer AS s WHERE s.round_id = r.id))
                   ORDER BY r.id DESC)
              FROM game.chan_round AS r WHERE r.id IN (SELECT e.id FROM ended AS e)), '[]'::jsonb),
        'day', (SELECT jsonb_build_object('rounds', d.rounds, 'wins', d.wins, 'draws', d.draws, 'voided', d.voided, 'rake', d.rake,
                                          'peopleNet', d.people_net, 'botsNet', d.bots_net, 'steered', d.steered)
                  FROM day AS d))
$$;

CREATE FUNCTION game.chan_admin_round(p_game_id smallint, p_round_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT game.chan_admin_round_body(r.id) FROM game.chan_round AS r WHERE r.id = p_round_id AND r.game_id = p_game_id
$$;

GRANT SELECT ON game.chan_table, game.chan_seat, game.chan_round, game.chan_round_seat, game.chan_move, game.chan_settings, game.chan_hand_order,
                game.chan_steer TO admin_board_reader;
GRANT SELECT (game_id, open) ON game.game_switch TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;
GRANT SELECT (id, username, display_name, kind, label) ON identity.player TO admin_board_reader;
GRANT SELECT (kind, owner_id, balance) ON ledger.account TO admin_board_reader;

ALTER FUNCTION game.chan_admin_round_body(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.chan_admin_table(smallint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.chan_admin_round(smallint, bigint) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.chan_admin_round_body(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.chan_admin_table(smallint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.chan_admin_round(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.chan_admin_table(smallint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.chan_admin_round(smallint, bigint) TO backoffice_app;
