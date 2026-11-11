-- Cờ Úp's admin page (gid 402, docs/THIET-KE-CO-UP.md section 11.2, step D3; owner approved 2026-11-10, Q18-Q22): two reads, SECURITY
-- DEFINER, owned by admin_board_reader (V140: NOLOGIN, a member of nothing), executed by backoffice_app only. The admin's role reads no
-- round directly: a round comes back as its row, its arrangement and its moves, and the admin host replays it with the pure rules
-- (CoUpAdmin), as the game host does - so every piece the page draws is the one played.
--
-- 🔴 Q18: the page shows what the face-down pieces really are, a live round's included - the admin's page only; no frame of the client ever
-- carries it (section 9). So admin_board_reader now reads game.coup_round.arrangement (V331 granted it the money columns only); nothing
-- else of the admin's does: backoffice_app, result_setter, jackpot_asker, card_table_actor, ledger_compactor still cannot.
--
--   game.coup_admin_table(gid, since): the switch, the bias, the bots' settings, every open table with its seats and its live round, the
--     last orders (with how their round went), the last sixty rounds ended, and the business day from p_since (rounds, wins, draws, voids,
--     rake, the people's and the bots' net, the rounds steered and given) with each player's part of it.
--   game.coup_admin_round(gid, round): one round, ended or live, to replay in full.
--
-- Live: three functions and grants; no lock a running round holds.

CREATE FUNCTION game.coup_admin_round_body(p_round_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'id', r.id, 'gn', r.gn, 'tableId', r.table_id, 'status', r.status, 'stake', r.stake, 'bankMs', r.bank_ms, 'turnMs', r.turn_ms,
               'speedRate', r.speed_rate, 'redPlayer', r.red_player, 'blackPlayer', r.black_player,
               'redName', (SELECT coalesce(p.display_name, p.username) FROM identity.player AS p WHERE p.id = r.red_player),
               'blackName', (SELECT coalesce(p.display_name, p.username) FROM identity.player AS p WHERE p.id = r.black_player),
               'redLabel', (SELECT coalesce(p.label, p.kind) FROM identity.player AS p WHERE p.id = r.red_player),
               'blackLabel', (SELECT coalesce(p.label, p.kind) FROM identity.player AS p WHERE p.id = r.black_player),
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
     WHERE r.id = p_round_id
$$;

CREATE FUNCTION game.coup_admin_table(p_game_id smallint, p_since timestamptz)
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
                       'round', (SELECT game.coup_admin_round_body(r.id) FROM game.coup_round AS r
                                  WHERE r.table_id = t.id AND r.status IN (1, 2) ORDER BY r.id DESC LIMIT 1))
                   ORDER BY t.stake, t.id)
              FROM game.coup_table AS t
             WHERE t.game_id = p_game_id AND t.closed_at IS NULL), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(o.body ORDER BY o.id DESC) FROM (
                SELECT ao.id, jsonb_build_object(
                           'id', ao.id, 'kind', ao.kind, 'playerId', ao.player_id, 'name', coalesce(p.display_name, p.username),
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
                       'redName', (SELECT coalesce(p.display_name, p.username) FROM identity.player AS p WHERE p.id = r.red_player),
                       'blackName', (SELECT coalesce(p.display_name, p.username) FROM identity.player AS p WHERE p.id = r.black_player),
                       'redLabel', (SELECT coalesce(p.label, p.kind) FROM identity.player AS p WHERE p.id = r.red_player),
                       'blackLabel', (SELECT coalesce(p.label, p.kind) FROM identity.player AS p WHERE p.id = r.black_player),
                       'winner', r.winner, 'reason', r.reason, 'gainer', r.gainer, 'amount', r.amount, 'rake', r.rake, 'ply', r.ply,
                       'tableMoney', r.table_money, 'captureMoney', r.capture_money, 'checkMoney', r.check_money,
                       'endedAt', coalesce(r.settled_at, r.voided_at),
                       'levers', coalesce((SELECT jsonb_agg(g.lever ORDER BY g.lever) FROM game.coup_rigging AS g WHERE g.round_id = r.id), '[]'::jsonb))
                   ORDER BY r.id DESC)
              FROM game.coup_round AS r WHERE r.id IN (SELECT e.id FROM ended AS e)), '[]'::jsonb),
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

CREATE FUNCTION game.coup_admin_round(p_game_id smallint, p_round_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT game.coup_admin_round_body(r.id) FROM game.coup_round AS r WHERE r.id = p_round_id AND r.game_id = p_game_id
$$;

-- What the three read: every column of Cờ Úp's rows - the arrangement included (Q18, see above).
GRANT SELECT ON game.coup_table, game.coup_seat, game.coup_round, game.coup_move, game.coup_bias, game.coup_arrangement_order,
                game.coup_rigging, game.coup_bot_settings TO admin_board_reader;
GRANT SELECT (game_id, open) ON game.game_switch TO admin_board_reader;
GRANT SELECT (id, username, display_name, kind, label) ON identity.player TO admin_board_reader;
GRANT SELECT (kind, owner_id, balance) ON ledger.account TO admin_board_reader;

ALTER FUNCTION game.coup_admin_round_body(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.coup_admin_table(smallint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.coup_admin_round(smallint, bigint) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.coup_admin_round_body(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.coup_admin_table(smallint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.coup_admin_round(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.coup_admin_table(smallint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.coup_admin_round(smallint, bigint) TO backoffice_app;
