-- V474 (stamp 20261122004000): the admin's Slot section, part four — the jackpots, the operations and what an open cc30 session drew ahead
-- (docs/THIET-KE-ADMIN-SLOT.md §5, §7, step E; owner 2026-11-21, S3). Read-only, P8.
--
--   * game.slot_admin_jackpots(p_from, p_to): every pool of the seventeen games as it stands (real money: ledger.account kinds 28, 67) with its
--     seed, share and last pop; the pops of [p_from, p_to) — 🔴 the business calendar's instants (CLAUDE.md rule 14) — newest first (200 at
--     the most); what each game fed its pools and what the house added to bring them to their seeds; the games' virtual boards (V350).
--   * game.slot_admin_operations(p_waiting_since, p_old_order): what needs an operator — the cc30 sessions waiting since p_waiting_since, the
--     gambles playing, the free spins the players hold, the orders waiting (those placed before p_old_order apart), the games' switches.
--   * game.slot_admin_ahead(p_ids): 🔴 the one function that reads game.cc30_slot_session.state (§7, S3: the admin sees what the server
--     drew ahead, as the card games' admin sees the cards face down, V211, and Cờ Úp's its arrangement, V335): the state of each session of
--     p_ids (null: every one) that is OPEN — a finished session's state is never read. The page reads in it, version by version, what is
--     still to come (§7.1); the player never receives it.
-- A person is a player whose kind is not a bot's (2).
--
-- Every function: SECURITY DEFINER owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone. admin_board_reader now
-- reads game.cc30_slot_session.state (V281 and V282 kept it from the role; S3 changes that, for this function alone to use);
-- backoffice_app still reads no column of the family's tables directly. Live-safe: functions and grants.

CREATE FUNCTION game.slot_admin_jackpots(p_from timestamptz, p_to timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH spin_pops AS (
        SELECT 'spin' AS family, s.id, s.game_id, s.pool_id, s.stake AS level, NULL::smallint AS tier, s.jackpot_won AS amount, 0::bigint AS boost,
               s.player_id, s.outcome_from AS source, s.created_at AS at
          FROM game.slot_spin AS s
         WHERE s.jackpot_won > 0 AND s.created_at >= p_from AND s.created_at < p_to
    ),
    session_pops AS (
        SELECT 'cc30' AS family, s.id, s.game_id, p.id AS pool_id, s.bet_level::bigint AS level, t.jackpot_tier AS tier, t.jackpot_won AS amount,
               t.boost, s.player_id, s.outcome_from AS source, t.created_at AS at
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
          LEFT JOIN game.cc30_slot_pool AS p ON p.game_id = s.game_id AND p.bet_level = s.bet_level AND p.tier = t.jackpot_tier
         WHERE t.jackpot_tier IS NOT NULL AND t.created_at >= p_from AND t.created_at < p_to
    ),
    pops AS (
        SELECT * FROM spin_pops UNION ALL SELECT * FROM session_pops
    ),
    -- The last pop of each pool, whenever it was (the raw rows: the compaction's 30 days).
    last_spin_pop AS (
        SELECT DISTINCT ON (s.pool_id) s.pool_id, s.jackpot_won AS amount, s.created_at AS at
          FROM game.slot_spin AS s WHERE s.jackpot_won > 0 ORDER BY s.pool_id, s.id DESC
    ),
    last_session_pop AS (
        SELECT DISTINCT ON (p.id) p.id AS pool_id, t.jackpot_won + t.boost AS amount, t.created_at AS at
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
          JOIN game.cc30_slot_pool AS p ON p.game_id = s.game_id AND p.bet_level = s.bet_level AND p.tier = t.jackpot_tier
         WHERE t.jackpot_tier IS NOT NULL
         ORDER BY p.id, t.created_at DESC
    )
    SELECT jsonb_build_object(
        'pools', (SELECT coalesce(jsonb_agg(x.line ORDER BY x.game_id, x.level, x.tier), '[]'::jsonb) FROM (
            SELECT p.game_id, p.stake AS level, 0 AS tier, jsonb_build_object(
                       'family', 'spin', 'gameId', p.game_id, 'level', p.stake, 'tier', NULL, 'seed', p.seed, 'contributionBp', p.contribution_bp,
                       'balance', a.balance, 'amount', greatest(coalesce(a.balance, 0), p.seed), 'lastPopAt', l.at, 'lastPopAmount', l.amount) AS line
              FROM game.slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
              LEFT JOIN last_spin_pop AS l ON l.pool_id = p.id
            UNION ALL
            SELECT p.game_id, p.bet_level, p.tier, jsonb_build_object(
                       'family', 'cc30', 'gameId', p.game_id, 'level', p.bet_level, 'tier', p.tier, 'seed', p.seed, 'contributionBp', p.contribution_bp,
                       'balance', a.balance, 'amount', greatest(coalesce(a.balance, 0), p.seed), 'lastPopAt', l.at, 'lastPopAmount', l.amount)
              FROM game.cc30_slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
              LEFT JOIN last_session_pop AS l ON l.pool_id = p.id) AS x),
        'pops', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'family', x.family, 'id', x.id, 'gameId', x.game_id, 'level', x.level, 'tier', x.tier, 'amount', x.amount, 'boost', x.boost,
                       'playerId', x.player_id, 'username', p.username, 'displayName', p.display_name, 'bot', p.kind = 2,
                       'test', p.is_test_account OR coalesce(p.label = 6, false), 'source', x.source, 'at', x.at) ORDER BY x.at DESC)
              FROM (SELECT * FROM pops ORDER BY at DESC LIMIT 200) AS x
              JOIN identity.player AS p ON p.id = x.player_id), '[]'::jsonb),
        'feeds', (SELECT coalesce(jsonb_agg(jsonb_build_object('gameId', f.game_id, 'contribution', f.contribution, 'topUp', f.top_up,
                                                             'pops', f.pops, 'popped', f.popped) ORDER BY f.game_id), '[]'::jsonb)
                    FROM (SELECT x.game_id, sum(x.contribution) AS contribution, sum(x.top_up) AS top_up, sum(x.pops) AS pops, sum(x.popped) AS popped
                            FROM (SELECT s.game_id, s.contribution, s.top_up, (s.jackpot_won > 0)::integer AS pops, s.jackpot_won AS popped
                                    FROM game.slot_spin AS s WHERE s.created_at >= p_from AND s.created_at < p_to
                                  UNION ALL
                                  SELECT s.game_id, t.contribution, t.top_up, (t.jackpot_tier IS NOT NULL)::integer, t.jackpot_won + t.boost
                                    FROM game.cc30_slot_step AS t
                                    JOIN game.cc30_slot_session AS s ON s.id = t.session_id
                                   WHERE t.created_at >= p_from AND t.created_at < p_to) AS x
                           GROUP BY x.game_id) AS f),
        'virtual', (SELECT coalesce(jsonb_object_agg(v.game_id, v.enabled), '{}'::jsonb) FROM game.slot_virtual_board AS v));
$$;

REVOKE ALL ON FUNCTION game.slot_admin_jackpots(timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_jackpots(timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.slot_admin_jackpots(timestamptz, timestamptz) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- What needs an operator.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_operations(p_waiting_since timestamptz, p_old_order timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH games AS (
        SELECT DISTINCT p.game_id FROM game.slot_pool AS p
        UNION
        SELECT DISTINCT p.game_id FROM game.cc30_slot_pool AS p
    )
    SELECT jsonb_build_object(
        'sessions', jsonb_build_object(
            'open', (SELECT count(*) FROM game.cc30_slot_session AS s WHERE s.status = 1),
            'waiting', (SELECT count(*) FROM game.cc30_slot_session AS s WHERE s.status = 1 AND s.stepped_at < p_waiting_since),
            'lines', coalesce((
                SELECT jsonb_agg(jsonb_build_object(
                           'id', s.id, 'gameId', s.game_id, 'playerId', s.player_id, 'username', p.username, 'displayName', p.display_name,
                           'test', p.is_test_account OR coalesce(p.label = 6, false), 'betLevel', s.bet_level, 'bet', s.total_bet, 'won', s.won,
                           'version', s.version, 'nextCommand', s.next_command, 'source', s.outcome_from, 'openedAt', s.opened_at,
                           'steppedAt', s.stepped_at) ORDER BY s.stepped_at)
                  FROM (SELECT s.id, s.game_id, s.player_id, s.bet_level, s.total_bet, s.won, s.version, s.next_command, s.outcome_from, s.opened_at, s.stepped_at
                          FROM game.cc30_slot_session AS s WHERE s.status = 1 ORDER BY s.stepped_at LIMIT 200) AS s
                  JOIN identity.player AS p ON p.id = s.player_id), '[]'::jsonb)),
        'gambles', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', g.id, 'gameId', g.game_id, 'playerId', g.player_id, 'username', p.username, 'spinId', g.spin_id, 'base', g.base,
                       'credit', g.credit, 'step', g.step, 'createdAt', g.created_at, 'lastStepAt', g.last_step_at) ORDER BY g.last_step_at)
              FROM game.slot_gamble AS g
              JOIN identity.player AS p ON p.id = g.player_id
             WHERE g.status = 2), '[]'::jsonb),
        'freeSpins', jsonb_build_object(
            'byGame', coalesce((SELECT jsonb_agg(jsonb_build_object('gameId', f.game_id, 'players', f.players, 'remaining', f.remaining) ORDER BY f.game_id)
                                  FROM (SELECT f.game_id, count(DISTINCT f.player_id) AS players, sum(f.remaining) AS remaining
                                          FROM game.slot_free_spin AS f WHERE f.remaining > 0 GROUP BY f.game_id) AS f), '[]'::jsonb),
            'holders', coalesce((
                SELECT jsonb_agg(jsonb_build_object('playerId', f.player_id, 'username', p.username, 'gameId', f.game_id, 'stake', f.stake,
                                                    'remaining', f.remaining, 'changedAt', f.changed_at) ORDER BY f.remaining DESC, f.changed_at)
                  FROM (SELECT f.player_id, f.game_id, f.stake, f.remaining, f.changed_at
                          FROM game.slot_free_spin AS f WHERE f.remaining > 0 ORDER BY f.remaining DESC LIMIT 100) AS f
                  JOIN identity.player AS p ON p.id = f.player_id), '[]'::jsonb)),
        'orders', coalesce((
            SELECT jsonb_agg(o.line ORDER BY o.created_at)
              FROM (SELECT f.created_at, jsonb_build_object('family', 'spin', 'id', f.id, 'gameId', f.game_id, 'username', p.username,
                                                            'what', CASE WHEN f.symbols IS NULL THEN 'pop' ELSE 'symbols' END, 'kind', NULL, 'tier', NULL,
                                                            'createdBy', f.created_by, 'createdAt', f.created_at, 'old', f.created_at < p_old_order) AS line
                      FROM game.slot_force AS f JOIN identity.player AS p ON p.id = f.player_id WHERE f.status = 1
                    UNION ALL
                    SELECT f.created_at, jsonb_build_object('family', 'cc30', 'id', f.id, 'gameId', f.game_id, 'username', p.username,
                                                            'what', 'kind', 'kind', f.kind, 'tier', f.tier,
                                                            'createdBy', f.created_by, 'createdAt', f.created_at, 'old', f.created_at < p_old_order)
                      FROM game.cc30_slot_force AS f JOIN identity.player AS p ON p.id = f.player_id WHERE f.status = 1) AS o), '[]'::jsonb),
        'switches', (SELECT coalesce(jsonb_agg(jsonb_build_object('gameId', g.game_id, 'open', coalesce(sw.open, false), 'changedAt', sw.changed_at,
                                                                  'changedBy', sw.changed_by, 'note', sw.note) ORDER BY g.game_id), '[]'::jsonb)
                       FROM games AS g LEFT JOIN game.game_switch AS sw ON sw.game_id = g.game_id));
$$;

REVOKE ALL ON FUNCTION game.slot_admin_operations(timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_operations(timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.slot_admin_operations(timestamptz, timestamptz) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- What an open session drew ahead: its state, read for open sessions alone (§7).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_ahead(p_ids bigint[]) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', s.id, 'gameId', s.game_id, 'playerId', s.player_id, 'betLevel', s.bet_level, 'version', s.version,
               'nextCommand', s.next_command, 'state', s.state) ORDER BY s.id), '[]'::jsonb)
      FROM (SELECT s.id, s.game_id, s.player_id, s.bet_level, s.version, s.next_command, s.state
              FROM game.cc30_slot_session AS s
             WHERE s.status = 1 AND (p_ids IS NULL OR s.id = ANY (p_ids))
             ORDER BY s.id
             LIMIT 500) AS s;
$$;

REVOKE ALL ON FUNCTION game.slot_admin_ahead(bigint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_ahead(bigint[]) TO backoffice_app;
ALTER FUNCTION game.slot_admin_ahead(bigint[]) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- What the reader reads beyond V171–V473's grants: a session's state (for game.slot_admin_ahead alone), the switches' stamps.
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT (state) ON game.cc30_slot_session TO admin_board_reader;
GRANT SELECT (changed_at, changed_by, note) ON game.game_switch TO admin_board_reader;
GRANT SELECT (changed_at) ON game.slot_free_spin TO admin_board_reader;
