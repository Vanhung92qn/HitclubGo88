-- Cờ Úp's admin page, version 2 (gid 402, docs/THIET-KE-CO-UP.md section 11.5; the owner, 2026-11-11: "thiết kế lại mang chất riêng của
-- Cờ Úp, hiện đại, animation, đầy đủ thông tin, dễ nhìn dễ sử dụng"), in Sun Rồng's version 2 style (V234, V294, V324): reads only, nothing
-- that moves money changes.
--
--   game.coup_admin_players(gid, ids): the players of a table as the page shows them - name, account, kind and label, wallet and safe,
--     lifetime net over every game (report.player_lifetime), their Cờ Úp rounds, wins and net, the last login's IP. The caller's rights,
--     owned by admin_board_reader: it runs only inside the definer function below.
--   game.coup_admin_round_body(round): as V335's, with each side's account and kind (the page tells a bot from a person).
--   game.coup_admin_table(gid, since): as V335's, same signature, and: each open table's seated `players` (the function above), its `last`
--     round when it ended within two minutes (the stage shows its result as the client does), the history's accounts, kinds and start.
--   game.coup_admin_day(gid, since): the business day from p_since (the admin's calendar, rule 14): totals with each end reason, the money
--     (the rake, the table, capture and check money moved, the people's and the bots' net), every ended round (<= 500, the order the curve
--     draws them, with each lever and the side it was for), every player (<= 200).
--
-- Live: functions replaced and added, no table touched; the indexes they read exist (ix_coup_round_ended, ix_coup_round_red / _black).

CREATE FUNCTION game.coup_admin_players(p_game_id smallint, p_ids bigint[])
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', p.id,
               'name', coalesce(p.display_name, p.username),
               'username', p.username,
               'kind', p.kind,
               'label', coalesce(p.label, p.kind),
               'wallet', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind = 1), 0)::bigint,
               'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind IN (1, 2)), 0)::bigint,
               'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(p.id) AS pl), 0)::bigint,
               'coupRounds', c.rounds,
               'coupWins', c.wins,
               'coupNet', c.net::bigint,
               'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                       WHERE lg.player_id = p.id AND lg.ip IS NOT NULL
                       ORDER BY lg.last_used_at DESC
                       LIMIT 1))
           ORDER BY x.n), '[]'::jsonb)
      FROM unnest(p_ids) WITH ORDINALITY AS x(id, n)
      JOIN identity.player AS p ON p.id = x.id
     CROSS JOIN LATERAL (
         -- Every settled round the player played, on either side: its net is the gainer's amount less the rake, the other side's minus it.
         SELECT count(*) AS rounds,
                count(*) FILTER (WHERE m.winner = m.side) AS wins,
                coalesce(sum(CASE WHEN m.gainer = m.side THEN m.amount - m.rake WHEN m.gainer IS NOT NULL THEN -m.amount ELSE 0 END), 0) AS net
           FROM (SELECT r.winner, r.gainer, r.amount, r.rake, 1::smallint AS side
                   FROM game.coup_round AS r WHERE r.red_player = p.id AND r.game_id = p_game_id AND r.status = 3
                 UNION ALL
                 SELECT r.winner, r.gainer, r.amount, r.rake, 2::smallint
                   FROM game.coup_round AS r WHERE r.black_player = p.id AND r.game_id = p_game_id AND r.status = 3) AS m) AS c
$$;

CREATE OR REPLACE FUNCTION game.coup_admin_round_body(p_round_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'id', r.id, 'gn', r.gn, 'tableId', r.table_id, 'status', r.status, 'stake', r.stake, 'bankMs', r.bank_ms, 'turnMs', r.turn_ms,
               'speedRate', r.speed_rate, 'redPlayer', r.red_player, 'blackPlayer', r.black_player,
               'redName', coalesce(rp.display_name, rp.username), 'blackName', coalesce(bp.display_name, bp.username),
               'redUsername', rp.username, 'blackUsername', bp.username,
               'redLabel', coalesce(rp.label, rp.kind), 'blackLabel', coalesce(bp.label, bp.kind),
               'redKind', rp.kind, 'blackKind', bp.kind,
               'arrangement', r.arrangement, 'startedAt', r.started_at, 'turnAt', r.turn_at, 'ply', r.ply, 'redBankMs', r.red_bank_ms,
               'blackBankMs', r.black_bank_ms, 'offerBy', r.offer_by, 'offerAt', r.offer_at, 'endedAt', r.ended_at, 'winner', r.winner,
               'reason', r.reason, 'gainer', r.gainer, 'amount', r.amount, 'rake', r.rake, 'tableMoney', r.table_money,
               'captureMoney', r.capture_money, 'checkMoney', r.check_money, 'redCaptureNet', r.red_capture_net, 'protected', r.protected,
               'checkDetail', r.check_detail, 'settledAt', r.settled_at, 'voidedAt', r.voided_at,
               'rigging', coalesce((SELECT jsonb_agg(jsonb_build_object('lever', g.lever, 'orderId', g.order_id, 'playerId', g.player_id,
                                                                        'edge', g.edge) ORDER BY g.lever)
                                      FROM game.coup_rigging AS g WHERE g.round_id = r.id), '[]'::jsonb),
               'moves', coalesce((SELECT jsonb_agg(jsonb_build_object('ply', m.ply, 'playerId', m.player_id, 'from', m.from_sq, 'to', m.to_sq,
                                                                      'kind', m.kind, 'flipped', m.flipped, 'captured', m.captured,
                                                                      'capturedHidden', m.captured_hidden, 'status', m.status,
                                                                      'playedAt', m.played_at, 'spentMs', m.spent_ms, 'bankAfterMs', m.bank_after_ms)
                                                   ORDER BY m.ply)
                                    FROM game.coup_move AS m WHERE m.round_id = r.id), '[]'::jsonb))
      FROM game.coup_round AS r
      JOIN identity.player AS rp ON rp.id = r.red_player
      JOIN identity.player AS bp ON bp.id = r.black_player
     WHERE r.id = p_round_id
$$;

CREATE OR REPLACE FUNCTION game.coup_admin_table(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        SELECT r.id FROM game.coup_round AS r WHERE r.game_id = p_game_id AND r.status IN (3, 4) ORDER BY r.id DESC LIMIT 60
    ), parts AS (
        -- Each player's part of each round settled or voided since p_since: its net (the gainer the amount less the rake), the rake it paid.
        SELECT r.id AS round_id, s.player_id, s.side, r.status, r.winner,
               CASE WHEN r.status = 3 AND r.gainer = s.side THEN r.amount - r.rake
                    WHEN r.status = 3 AND r.gainer IS NOT NULL THEN -r.amount
                    ELSE 0 END AS net,
               CASE WHEN r.status = 3 AND r.gainer = s.side THEN r.rake ELSE 0 END AS rake
          FROM game.coup_round AS r
         CROSS JOIN LATERAL (VALUES (r.red_player, 1::smallint), (r.black_player, 2::smallint)) AS s(player_id, side)
         WHERE r.game_id = p_game_id AND r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= p_since
    ), day AS (
        SELECT count(DISTINCT x.round_id) AS rounds,
               count(DISTINCT x.round_id) FILTER (WHERE x.status = 3 AND x.winner IS NOT NULL) AS wins,
               count(DISTINCT x.round_id) FILTER (WHERE x.status = 3 AND x.winner IS NULL) AS draws,
               count(DISTINCT x.round_id) FILTER (WHERE x.status = 4) AS voided,
               coalesce(sum(x.rake), 0) AS rake,
               coalesce(sum(x.net) FILTER (WHERE p.kind <> 2), 0) AS people_net,
               coalesce(sum(x.net) FILTER (WHERE p.kind = 2), 0) AS bots_net,
               count(DISTINCT x.round_id) FILTER (WHERE EXISTS (SELECT 1 FROM game.coup_rigging AS g WHERE g.round_id = x.round_id AND g.lever <= 4)) AS steered,
               count(DISTINCT x.round_id) FILTER (WHERE EXISTS (SELECT 1 FROM game.coup_rigging AS g WHERE g.round_id = x.round_id AND g.lever = 5)) AS given
          FROM parts AS x
          JOIN identity.player AS p ON p.id = x.player_id
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'nowMs', floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint,
        'since', p_since,
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'bias', (SELECT jsonb_build_object('biasPercent', b.bias_percent, 'rankTest', b.rank_test, 'rankBot', b.rank_bot, 'rankVip', b.rank_vip,
                                           'rankOther', b.rank_other, 'updatedBy', b.updated_by, 'updatedAt', b.updated_at)
                   FROM game.coup_bias AS b WHERE b.game_id = p_game_id),
        'bots', (SELECT jsonb_build_object('enabled', s.enabled, 'skill', s.skill, 'joinMinMs', s.join_min_ms, 'joinMaxMs', s.join_max_ms,
                                           'roundsMin', s.rounds_min, 'roundsMax', s.rounds_max, 'rematchPercent', s.rematch_percent,
                                           'stakeMax', s.stake_max, 'givePercent', s.give_percent, 'changedAt', s.changed_at)
                   FROM game.coup_bot_settings AS s WHERE s.game_id = p_game_id),
        'tables', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.id, 'kind', t.kind, 'code', t.code, 'stake', t.stake, 'minutes', t.minutes, 'phase', t.phase,
                       'phaseAt', t.phase_at, 'phaseUntil', t.phase_until, 'nextRed', t.next_red,
                       'seats', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'playerId', s.player_id, 'name', coalesce(p.display_name, p.username), 'label', coalesce(p.label, p.kind),
                                      'kind', p.kind, 'host', s.host, 'ready', s.ready, 'confirmed', s.confirmed, 'rematch', s.rematch,
                                      'joinedAt', s.joined_at,
                                      'wallet', coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = s.player_id), 0))
                                  ORDER BY s.id)
                             FROM game.coup_seat AS s JOIN identity.player AS p ON p.id = s.player_id
                            WHERE s.table_id = t.id AND s.left_at IS NULL), '[]'::jsonb),
                       'players', game.coup_admin_players(p_game_id, ARRAY(
                           SELECT s.player_id FROM game.coup_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL ORDER BY s.id)),
                       'round', (SELECT game.coup_admin_round_body(r.id) FROM game.coup_round AS r
                                  WHERE r.table_id = t.id AND r.status IN (1, 2) ORDER BY r.id DESC LIMIT 1),
                       'last', (SELECT game.coup_admin_round_body(r.id) FROM game.coup_round AS r
                                 WHERE r.table_id = t.id AND r.status IN (3, 4)
                                   AND coalesce(r.settled_at, r.voided_at) >= clock_timestamp() - interval '2 minutes'
                                 ORDER BY r.id DESC LIMIT 1))
                   ORDER BY t.stake, t.id)
              FROM game.coup_table AS t
             WHERE t.game_id = p_game_id AND t.closed_at IS NULL), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(o.body ORDER BY o.id DESC) FROM (
                SELECT ao.id, jsonb_build_object(
                           'id', ao.id, 'kind', ao.kind, 'playerId', ao.player_id, 'name', coalesce(p.display_name, p.username),
                           'username', p.username, 'label', coalesce(p.label, p.kind),
                           'tableId', ao.table_id, 'arrangement', ao.arrangement, 'status', ao.status, 'createdBy', ao.created_by, 'note', ao.note,
                           'createdAt', ao.created_at, 'roundId', ao.round_id, 'gn', r.gn, 'appliedAt', ao.applied_at, 'reason', ao.reason,
                           'roundStatus', r.status, 'winner', r.winner,
                           'side', CASE WHEN ao.player_id IS NULL OR r.id IS NULL THEN NULL WHEN r.red_player = ao.player_id THEN 1 ELSE 2 END) AS body
                  FROM game.coup_arrangement_order AS ao
                  LEFT JOIN identity.player AS p ON p.id = ao.player_id
                  LEFT JOIN game.coup_round AS r ON r.id = ao.round_id
                 WHERE ao.game_id = p_game_id
                 ORDER BY ao.status = 1 DESC, ao.id DESC LIMIT 30) AS o), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', r.id, 'gn', r.gn, 'tableId', r.table_id, 'status', r.status, 'stake', r.stake, 'minutes', r.bank_ms / 60000,
                       'redPlayer', r.red_player, 'blackPlayer', r.black_player,
                       'redName', coalesce(rp.display_name, rp.username), 'blackName', coalesce(bp.display_name, bp.username),
                       'redUsername', rp.username, 'blackUsername', bp.username,
                       'redLabel', coalesce(rp.label, rp.kind), 'blackLabel', coalesce(bp.label, bp.kind),
                       'redKind', rp.kind, 'blackKind', bp.kind,
                       'winner', r.winner, 'reason', r.reason, 'gainer', r.gainer, 'amount', r.amount, 'rake', r.rake, 'ply', r.ply,
                       'tableMoney', r.table_money, 'captureMoney', r.capture_money, 'checkMoney', r.check_money,
                       'redCaptureNet', r.red_capture_net, 'protected', r.protected,
                       'startedAt', r.started_at, 'endedAt', coalesce(r.settled_at, r.voided_at),
                       'levers', coalesce((SELECT jsonb_agg(g.lever ORDER BY g.lever) FROM game.coup_rigging AS g WHERE g.round_id = r.id), '[]'::jsonb))
                   ORDER BY r.id DESC)
              FROM game.coup_round AS r
              JOIN identity.player AS rp ON rp.id = r.red_player
              JOIN identity.player AS bp ON bp.id = r.black_player
             WHERE r.id IN (SELECT e.id FROM ended AS e)), '[]'::jsonb),
        'day', (SELECT jsonb_build_object('rounds', d.rounds, 'wins', d.wins, 'draws', d.draws, 'voided', d.voided, 'rake', d.rake,
                                          'peopleNet', d.people_net, 'botsNet', d.bots_net, 'steered', d.steered, 'given', d.given)
                  FROM day AS d),
        'players', coalesce((
            SELECT jsonb_agg(q.body ORDER BY q.net) FROM (
                SELECT sum(x.net) AS net, jsonb_build_object(
                           'playerId', x.player_id, 'name', coalesce(p.display_name, p.username), 'label', coalesce(p.label, p.kind), 'kind', p.kind,
                           'rounds', count(*), 'won', count(*) FILTER (WHERE x.status = 3 AND x.winner = x.side),
                           'lost', count(*) FILTER (WHERE x.status = 3 AND x.winner IS NOT NULL AND x.winner <> x.side),
                           'drawn', count(*) FILTER (WHERE x.status = 3 AND x.winner IS NULL),
                           'net', sum(x.net), 'rake', sum(x.rake)) AS body
                  FROM parts AS x
                  JOIN identity.player AS p ON p.id = x.player_id
                 GROUP BY x.player_id, p.display_name, p.username, p.label, p.kind
                 ORDER BY sum(x.net) LIMIT 100) AS q), '[]'::jsonb))
$$;

CREATE FUNCTION game.coup_admin_day(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        SELECT r.id, r.gn, r.table_id, r.status, r.winner, r.reason, r.gainer, r.amount, r.rake, r.stake, r.ply, r.bank_ms,
               r.table_money, r.capture_money, r.check_money, r.red_player, r.black_player, r.started_at,
               coalesce(r.settled_at, r.voided_at) AS at
          FROM game.coup_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= p_since
    ), seats AS (
        -- Each side of each round: its net (the gainer the amount less the rake, the other side minus the amount) and the rake it paid.
        SELECT e.id AS round_id, s.side, s.player_id, e.status, e.winner, p.kind, coalesce(p.label, p.kind) AS label, p.display_name, p.username,
               CASE WHEN e.status = 3 AND e.gainer = s.side THEN e.amount - e.rake
                    WHEN e.status = 3 AND e.gainer IS NOT NULL THEN -e.amount
                    ELSE 0 END AS net,
               CASE WHEN e.status = 3 AND e.gainer = s.side THEN e.rake ELSE 0 END AS rake
          FROM ended AS e
         CROSS JOIN LATERAL (VALUES (e.red_player, 1::smallint), (e.black_player, 2::smallint)) AS s(player_id, side)
          JOIN identity.player AS p ON p.id = s.player_id
    ), levers AS (
        -- Each lever of each round and the side its player sat on (the bias's favoured, the order's player, the giving bot); none for an exact order.
        SELECT g.round_id, g.lever,
               CASE WHEN g.player_id = e.red_player THEN 1 WHEN g.player_id = e.black_player THEN 2 END AS side
          FROM game.coup_rigging AS g
          JOIN ended AS e ON e.id = g.round_id
    )
    SELECT jsonb_build_object(
        'since', p_since,
        'totals', (SELECT jsonb_build_object(
                       'rounds', count(*),
                       'redWins', count(*) FILTER (WHERE e.status = 3 AND e.winner = 1),
                       'blackWins', count(*) FILTER (WHERE e.status = 3 AND e.winner = 2),
                       'draws', count(*) FILTER (WHERE e.status = 3 AND e.winner IS NULL),
                       'voided', count(*) FILTER (WHERE e.status = 4),
                       'steered', count(*) FILTER (WHERE EXISTS (SELECT 1 FROM levers AS l WHERE l.round_id = e.id AND l.lever <= 4)),
                       'given', count(*) FILTER (WHERE EXISTS (SELECT 1 FROM levers AS l WHERE l.round_id = e.id AND l.lever = 5)),
                       'tables', count(DISTINCT e.table_id),
                       'plies', coalesce(sum(e.ply) FILTER (WHERE e.status = 3), 0),
                       'playedMs', coalesce(sum(extract(epoch FROM e.at - e.started_at) * 1000) FILTER (WHERE e.status = 3), 0)::bigint)
                     FROM ended AS e),
        'reasons', coalesce((SELECT jsonb_agg(jsonb_build_object('reason', x.reason, 'count', x.n) ORDER BY x.reason)
                               FROM (SELECT e.reason, count(*) AS n FROM ended AS e WHERE e.status = 3 GROUP BY e.reason) AS x), '[]'::jsonb),
        'money', (SELECT jsonb_build_object(
                      'rake', coalesce(sum(e.rake) FILTER (WHERE e.status = 3), 0),
                      'moved', coalesce(sum(e.amount) FILTER (WHERE e.status = 3), 0),
                      'tableMoney', coalesce(sum(e.table_money) FILTER (WHERE e.status = 3), 0),
                      'captureMoney', coalesce(sum(e.capture_money) FILTER (WHERE e.status = 3), 0),
                      'checkMoney', coalesce(sum(e.check_money) FILTER (WHERE e.status = 3), 0),
                      'peopleNet', (SELECT coalesce(sum(s.net), 0) FROM seats AS s WHERE s.kind <> 2),
                      'botsNet', (SELECT coalesce(sum(s.net), 0) FROM seats AS s WHERE s.kind = 2),
                      'people', (SELECT count(DISTINCT s.player_id) FROM seats AS s WHERE s.kind <> 2),
                      'bots', (SELECT count(DISTINCT s.player_id) FROM seats AS s WHERE s.kind = 2))
                    FROM ended AS e),
        'rounds', coalesce((
            SELECT jsonb_agg(x.body ORDER BY x.at, x.id) FROM (
                SELECT e.at, e.id, jsonb_build_object(
                           'id', e.id, 'gn', e.gn, 'tableId', e.table_id, 'at', e.at, 'startedAt', e.started_at, 'status', e.status,
                           'winner', e.winner, 'reason', e.reason, 'stake', e.stake, 'minutes', e.bank_ms / 60000, 'ply', e.ply,
                           'amount', e.amount, 'rake', CASE WHEN e.status = 3 THEN e.rake ELSE 0 END,
                           'peopleNet', (SELECT coalesce(sum(s.net), 0) FROM seats AS s WHERE s.round_id = e.id AND s.kind <> 2),
                           'botsNet', (SELECT coalesce(sum(s.net), 0) FROM seats AS s WHERE s.round_id = e.id AND s.kind = 2),
                           'people', (SELECT count(*) FROM seats AS s WHERE s.round_id = e.id AND s.kind <> 2),
                           'levers', coalesce((SELECT jsonb_agg(jsonb_build_object('lever', l.lever, 'side', l.side) ORDER BY l.lever)
                                                 FROM levers AS l WHERE l.round_id = e.id), '[]'::jsonb)) AS body
                  FROM ended AS e
                 ORDER BY e.at DESC, e.id DESC
                 LIMIT 500) AS x), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(y.body ORDER BY y.net DESC, y.player_id) FROM (
                SELECT s.player_id, sum(s.net) AS net, jsonb_build_object(
                           'id', s.player_id, 'name', coalesce(max(s.display_name), max(s.username)), 'username', max(s.username),
                           'kind', max(s.kind), 'label', max(s.label),
                           'rounds', count(*),
                           'wins', count(*) FILTER (WHERE s.status = 3 AND s.winner = s.side),
                           'losses', count(*) FILTER (WHERE s.status = 3 AND s.winner IS NOT NULL AND s.winner <> s.side),
                           'draws', count(*) FILTER (WHERE s.status = 3 AND s.winner IS NULL),
                           'red', count(*) FILTER (WHERE s.side = 1),
                           'net', sum(s.net), 'rake', sum(s.rake)) AS body
                  FROM seats AS s
                 GROUP BY s.player_id
                 ORDER BY abs(sum(s.net)) DESC, s.player_id
                 LIMIT 200) AS y), '[]'::jsonb))
$$;

ALTER FUNCTION game.coup_admin_players(smallint, bigint[]) OWNER TO admin_board_reader;
ALTER FUNCTION game.coup_admin_day(smallint, timestamptz) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.coup_admin_players(smallint, bigint[]) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.coup_admin_day(smallint, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.coup_admin_day(smallint, timestamptz) TO backoffice_app;
