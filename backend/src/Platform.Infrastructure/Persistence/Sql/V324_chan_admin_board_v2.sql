-- Chắn's admin page, version 2 (gid 408, docs/THIET-KE-CHAN.md section 15.9; the owner, 2026-11-11: "thiết kế lại ... hiện đại, animation,
-- đầy đủ thông tin"), in Sun Rồng's version 2 style (V234, V294): reads only, nothing that moves money changes.
--
--   game.chan_admin_players(gid, ids): the players of a table or a round as the page shows them — name, account, kind and label, wallet and
--     safe, lifetime net over every game (report.player_lifetime), their Chắn rounds and net, the last login's IP. The caller's rights,
--     owned by admin_board_reader: it runs only inside the two definer functions below.
--   game.chan_admin_round_body(round): as V323's, with each seat's account and kind (the page tells a bot from a person).
--   game.chan_admin_table(gid, since): as V323's, same signature, and: each open table's seated `players` (the function above), its `last`
--     round when it ended within two minutes (the stage shows its result while the client does), the history's labels, kinds and the
--     winner's call (`call:` move); the auto-lose % goes (set on the "Auto thua" page alone, the owner 2026-11-08).
--   game.chan_admin_day(gid, since): the business day from p_since (the admin's calendar, rule 14): totals, the house's rake, the people's
--     and the bots' net, every ended round (≤ 500, the order the curve draws them), every player (≤ 200).
--
-- Live: functions replaced and added, no table touched; the indexes they read exist (ix_chan_round_ended, ix_chan_round_seat_player).

CREATE FUNCTION game.chan_admin_players(p_game_id smallint, p_ids bigint[])
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', p.id,
               'name', p.display_name,
               'username', p.username,
               'kind', p.kind,
               'label', coalesce(p.label, p.kind),
               'wallet', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind = 1), 0)::bigint,
               'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind IN (1, 2)), 0)::bigint,
               'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(p.id) AS pl), 0)::bigint,
               'chanNet', coalesce((SELECT sum(s.net) FROM game.chan_round_seat AS s JOIN game.chan_round AS r ON r.id = s.round_id
                                     WHERE s.player_id = p.id AND r.game_id = p_game_id AND s.net IS NOT NULL), 0)::bigint,
               'chanRounds', (SELECT count(*) FROM game.chan_round_seat AS s JOIN game.chan_round AS r ON r.id = s.round_id
                               WHERE s.player_id = p.id AND r.game_id = p_game_id AND s.net IS NOT NULL),
               'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                       WHERE lg.player_id = p.id AND lg.ip IS NOT NULL
                       ORDER BY lg.last_used_at DESC
                       LIMIT 1))
           ORDER BY x.n), '[]'::jsonb)
      FROM unnest(p_ids) WITH ORDINALITY AS x(id, n)
      JOIN identity.player AS p ON p.id = x.id
$$;

CREATE OR REPLACE FUNCTION game.chan_admin_round_body(p_round_id bigint)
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
               'usernames', (SELECT jsonb_agg(p.username ORDER BY x.n)
                               FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
               'labels', (SELECT jsonb_agg(coalesce(p.label, p.kind) ORDER BY x.n)
                            FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
               'kinds', (SELECT jsonb_agg(p.kind ORDER BY x.n)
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

CREATE OR REPLACE FUNCTION game.chan_admin_table(p_game_id smallint, p_since timestamptz)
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
        'settings', (SELECT jsonb_build_object('biasPercent', s.bias_percent, 'rankTest', s.rank_test, 'rankBot', s.rank_bot, 'rankVip', s.rank_vip,
                                               'rankOther', s.rank_other, 'bots', s.bots, 'updatedBy', s.updated_by, 'updatedAt', s.updated_at)
                       FROM game.chan_settings AS s WHERE s.game_id = p_game_id),
        'tables', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.id, 'kind', t.kind, 'code', t.code, 'hallType', t.hall_type, 'rule', t.rule, 'denLang', t.den_lang, 'stake', t.stake,
                       'capacity', t.capacity, 'createdAt', t.created_at,
                       'seats', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'seatNo', s.seat_no, 'playerId', s.player_id, 'name', coalesce(p.display_name, p.username),
                                      'label', coalesce(p.label, p.kind), 'kind', p.kind, 'ready', s.ready, 'joinedAt', s.joined_at,
                                      'wallet', coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = s.player_id), 0))
                                  ORDER BY s.seat_no)
                             FROM game.chan_seat AS s JOIN identity.player AS p ON p.id = s.player_id
                            WHERE s.table_id = t.id AND s.left_at IS NULL), '[]'::jsonb),
                       'players', game.chan_admin_players(p_game_id, ARRAY(
                           SELECT s.player_id FROM game.chan_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL ORDER BY s.seat_no)),
                       'round', (SELECT game.chan_admin_round_body(r.id) FROM game.chan_round AS r
                                  WHERE r.table_id = t.id AND r.status = 1 ORDER BY r.id DESC LIMIT 1),
                       'last', (SELECT game.chan_admin_round_body(r.id) FROM game.chan_round AS r
                                 WHERE r.table_id = t.id AND r.status IN (2, 3)
                                   AND coalesce(r.ended_at, r.voided_at) >= clock_timestamp() - interval '2 minutes'
                                 ORDER BY r.id DESC LIMIT 1))
                   ORDER BY t.stake, t.id)
              FROM game.chan_table AS t
             WHERE t.game_id = p_game_id AND t.closed_at IS NULL), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(o.body ORDER BY o.id DESC) FROM (
                SELECT ho.id, jsonb_build_object(
                           'id', ho.id, 'playerId', ho.player_id, 'name', coalesce(p.display_name, p.username), 'username', p.username,
                           'label', coalesce(p.label, p.kind), 'kind', ho.kind, 'status', ho.status,
                           'createdBy', ho.created_by, 'note', ho.note, 'createdAt', ho.created_at, 'roundId', ho.round_id, 'gn', r.gn,
                           'appliedAt', ho.applied_at, 'reason', ho.reason, 'roundStatus', r.status,
                           'won', CASE WHEN r.status = 2 THEN coalesce(r.player_ids[r.winner + 1] = ho.player_id, false) END) AS body
                  FROM game.chan_hand_order AS ho
                  JOIN identity.player AS p ON p.id = ho.player_id
                  LEFT JOIN game.chan_round AS r ON r.id = ho.round_id
                 WHERE ho.game_id = p_game_id
                 ORDER BY ho.id DESC LIMIT 30) AS o), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', r.id, 'gn', r.gn, 'tableId', r.table_id, 'status', r.status, 'rule', r.rule, 'stake', r.stake, 'winner', r.winner,
                       'playerIds', r.player_ids, 'nets', r.nets, 'rakes', r.rakes, 'holds', r.holds,
                       'startedAt', r.started_at, 'endedAt', coalesce(r.settled_at, r.voided_at),
                       'names', (SELECT jsonb_agg(coalesce(p.display_name, p.username) ORDER BY x.n)
                                   FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
                       'labels', (SELECT jsonb_agg(coalesce(p.label, p.kind) ORDER BY x.n)
                                    FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
                       'kinds', (SELECT jsonb_agg(p.kind ORDER BY x.n)
                                   FROM unnest(r.player_ids) WITH ORDINALITY AS x(id, n) JOIN identity.player AS p ON p.id = x.id),
                       'call', (SELECT m.move FROM game.chan_move AS m WHERE m.round_id = r.id AND m.move LIKE 'call:%' ORDER BY m.seq DESC LIMIT 1),
                       'moves', r.moves,
                       'lever', (SELECT s.lever FROM game.chan_steer AS s WHERE s.round_id = r.id))
                   ORDER BY r.id DESC)
              FROM game.chan_round AS r WHERE r.id IN (SELECT e.id FROM ended AS e)), '[]'::jsonb),
        'day', (SELECT jsonb_build_object('rounds', d.rounds, 'wins', d.wins, 'draws', d.draws, 'voided', d.voided, 'rake', d.rake,
                                          'peopleNet', d.people_net, 'botsNet', d.bots_net, 'steered', d.steered)
                  FROM day AS d))
$$;

CREATE FUNCTION game.chan_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        SELECT r.id, r.gn, r.table_id, r.status, r.winner, r.stake, r.rule, r.player_ids, coalesce(r.settled_at, r.voided_at) AS at
          FROM game.chan_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (2, 3) AND coalesce(r.settled_at, r.voided_at) >= p_since
    ), seats AS (
        SELECT s.round_id, s.place, s.player_id, s.hold, s.net, s.rake, e.winner, e.status, p.kind, coalesce(p.label, p.kind) AS label,
               p.display_name, p.username
          FROM game.chan_round_seat AS s
          JOIN ended AS e ON e.id = s.round_id
          JOIN identity.player AS p ON p.id = s.player_id
    )
    SELECT jsonb_build_object(
        'since', p_since,
        'totals', (SELECT jsonb_build_object(
                       'rounds', count(*),
                       'wins', count(*) FILTER (WHERE e.status = 2 AND e.winner IS NOT NULL),
                       'draws', count(*) FILTER (WHERE e.status = 2 AND e.winner IS NULL),
                       'voided', count(*) FILTER (WHERE e.status = 3),
                       'steered', count(*) FILTER (WHERE EXISTS (SELECT 1 FROM game.chan_steer AS st WHERE st.round_id = e.id)),
                       'tables', count(DISTINCT e.table_id))
                     FROM ended AS e),
        'money', (SELECT jsonb_build_object(
                      'rake', coalesce(sum(s.rake), 0),
                      'held', coalesce(sum(s.hold), 0),
                      'peopleNet', coalesce(sum(s.net) FILTER (WHERE s.kind <> 2), 0),
                      'botsNet', coalesce(sum(s.net) FILTER (WHERE s.kind = 2), 0),
                      'people', count(DISTINCT s.player_id) FILTER (WHERE s.kind <> 2),
                      'bots', count(DISTINCT s.player_id) FILTER (WHERE s.kind = 2))
                    FROM seats AS s),
        'rounds', coalesce((
            SELECT jsonb_agg(x.body ORDER BY x.at, x.id) FROM (
                SELECT e.at, e.id, jsonb_build_object(
                           'id', e.id, 'gn', e.gn, 'tableId', e.table_id, 'at', e.at, 'status', e.status, 'winner', e.winner, 'stake', e.stake,
                           'rule', e.rule, 'seats', cardinality(e.player_ids),
                           'rake', (SELECT coalesce(sum(s.rake), 0) FROM seats AS s WHERE s.round_id = e.id),
                           'peopleNet', (SELECT coalesce(sum(s.net), 0) FROM seats AS s WHERE s.round_id = e.id AND s.kind <> 2),
                           'botsNet', (SELECT coalesce(sum(s.net), 0) FROM seats AS s WHERE s.round_id = e.id AND s.kind = 2),
                           'people', (SELECT count(*) FROM seats AS s WHERE s.round_id = e.id AND s.kind <> 2),
                           'lever', (SELECT st.lever FROM game.chan_steer AS st WHERE st.round_id = e.id),
                           'call', (SELECT m.move FROM game.chan_move AS m WHERE m.round_id = e.id AND m.move LIKE 'call:%' ORDER BY m.seq DESC LIMIT 1)) AS body
                  FROM ended AS e
                 ORDER BY e.at DESC, e.id DESC
                 LIMIT 500) AS x), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(y.body ORDER BY y.net DESC, y.player_id) FROM (
                SELECT s.player_id, sum(coalesce(s.net, 0)) AS net, jsonb_build_object(
                           'id', s.player_id, 'name', max(s.display_name), 'username', max(s.username), 'kind', max(s.kind), 'label', max(s.label),
                           'rounds', count(*), 'wins', count(*) FILTER (WHERE s.status = 2 AND s.winner = s.place),
                           'net', sum(coalesce(s.net, 0)), 'rake', sum(coalesce(s.rake, 0)), 'held', sum(s.hold)) AS body
                  FROM seats AS s
                 GROUP BY s.player_id
                 ORDER BY abs(sum(coalesce(s.net, 0))) DESC, s.player_id
                 LIMIT 200) AS y), '[]'::jsonb))
$$;

ALTER FUNCTION game.chan_admin_players(smallint, bigint[]) OWNER TO admin_board_reader;
ALTER FUNCTION game.chan_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.chan_admin_players(smallint, bigint[]) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.chan_admin_day(smallint, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.chan_admin_day(smallint, timestamptz) TO backoffice_app;
