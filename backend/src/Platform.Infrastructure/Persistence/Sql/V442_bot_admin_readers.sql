-- V442 (stamp 20261118100200): what the admin page "Bot & bàn ảo" reads of the bots' stock (docs/THIET-KE-QUAN-LY-BOT.md §8, §9). Every
-- function belongs to the NOLOGIN admin_board_reader (V140), EXECUTE to backoffice_app only; each reads only the columns it grants
-- itself here:
--   * game.admin_bot_crowd_ids(): the crowd's names (kind 3, no test account, no Tài Xỉu pool) — what every game host splits, so the
--     admin page counts "shown / held / racing / free" exactly as the hosts do (CrowdNames, in Platform.Infrastructure).
--   * game.admin_bot_wallets(now, idle_since): the wallet bots (kind 2): how many, with a live login (the application's clock, as
--     LoginStateSql), coins and balance bands, and busy now in each system that takes them — a card seat, a Poker AOF seat, a Chắn
--     seat, a Cờ Úp seat, an open Trên Dưới session, a slot spin in the last five minutes.
--   * game.admin_bot_crowd_pools(): Tài Xỉu's crowd — its settings row and its pools' balances (real coins in the ledger).
-- Live-safe: functions and column grants; nothing is written.

GRANT SELECT (status, created_at) ON identity.player TO admin_board_reader;
GRANT SELECT (revoked_at, expires_at) ON identity.login TO admin_board_reader;
GRANT SELECT (game_id, side, player_id) ON game.crowd_pool TO admin_board_reader;
GRANT SELECT ON game.crowd_settings TO admin_board_reader;
GRANT SELECT (table_id, player_id, left_at) ON game.card_seat TO admin_board_reader;
GRANT SELECT (id, game_id) ON game.card_table TO admin_board_reader;
GRANT SELECT (game_id, player_id, left_at) ON game.poker_seat TO admin_board_reader;
GRANT SELECT (player_id, left_at) ON game.chan_seat TO admin_board_reader;
GRANT SELECT (player_id, left_at) ON game.coup_seat TO admin_board_reader;
GRANT SELECT (player_id, ended_at) ON game.trenduoi_session TO admin_board_reader;
GRANT SELECT (game_id, player_id, created_at) ON game.slot_spin TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- The crowd's names, as every game host reads them (e.g. SicboHistoryStore): kind 3, no test account, no pool, by id.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_bot_crowd_ids() RETURNS TABLE (id bigint)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT p.id
      FROM identity.player AS p
     WHERE p.kind = 3
       AND NOT p.is_test_account
       AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
     ORDER BY p.id;
$$;

REVOKE ALL ON FUNCTION game.admin_bot_crowd_ids() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_bot_crowd_ids() TO backoffice_app;
ALTER FUNCTION game.admin_bot_crowd_ids() OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- The wallet bots' stock at p_now. A login lives while its player is active, it is not revoked, not expired, and used since
-- p_idle_since (LoginStateSql.IsLive; the application's clock, never the database's).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_bot_wallets(p_now timestamptz, p_idle_since timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH bots AS (
        SELECT p.id,
               coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind = 1), 0) AS balance,
               (p.status = 1 AND EXISTS (
                    SELECT 1 FROM identity.login AS l
                     WHERE l.player_id = p.id AND l.revoked_at IS NULL AND l.expires_at > p_now AND l.last_used_at > p_idle_since)) AS live
          FROM identity.player AS p
         WHERE p.kind = 2 AND NOT p.is_test_account
    ),
    busy AS (
        SELECT 'card:' || t.game_id AS what, s.player_id
          FROM game.card_seat AS s JOIN game.card_table AS t ON t.id = s.table_id
         WHERE s.left_at IS NULL
        UNION ALL
        SELECT 'poker:' || s.game_id, s.player_id FROM game.poker_seat AS s WHERE s.left_at IS NULL
        UNION ALL
        SELECT 'chan', s.player_id FROM game.chan_seat AS s WHERE s.left_at IS NULL
        UNION ALL
        SELECT 'coup', s.player_id FROM game.coup_seat AS s WHERE s.left_at IS NULL
        UNION ALL
        SELECT 'trenduoi', s.player_id FROM game.trenduoi_session AS s WHERE s.ended_at IS NULL
        UNION ALL
        SELECT DISTINCT 'slot:' || s.game_id, s.player_id FROM game.slot_spin AS s WHERE s.created_at > p_now - interval '5 minutes'
    ),
    busy_bots AS (
        SELECT b.what, b.player_id FROM busy AS b JOIN bots ON bots.id = b.player_id
    ),
    floors (least_balance, most_balance) AS (
        VALUES (0::bigint, 20000000::bigint), (20000000, 50000000), (50000000, 100000000), (100000000, 200000000),
               (200000000, 500000000), (500000000, NULL)
    )
    SELECT jsonb_build_object(
        'total', (SELECT count(*) FROM bots),
        'live', (SELECT count(*) FROM bots WHERE live),
        'coins', (SELECT coalesce(sum(balance), 0) FROM bots),
        'busyBots', (SELECT count(DISTINCT player_id) FROM busy_bots),
        'idle', (SELECT count(*) FROM bots WHERE live AND NOT EXISTS (SELECT 1 FROM busy_bots AS u WHERE u.player_id = bots.id)),
        'busy', coalesce((SELECT jsonb_object_agg(what, n) FROM (SELECT what, count(DISTINCT player_id) AS n FROM busy_bots GROUP BY what) AS g), '{}'::jsonb),
        'bands', (SELECT jsonb_agg(jsonb_build_object('least', f.least_balance, 'most', f.most_balance,
                                                      'bots', (SELECT count(*) FROM bots WHERE balance >= f.least_balance AND (f.most_balance IS NULL OR balance < f.most_balance)),
                                                      'coins', (SELECT coalesce(sum(balance), 0) FROM bots WHERE balance >= f.least_balance AND (f.most_balance IS NULL OR balance < f.most_balance)))
                                   ORDER BY f.least_balance)
                    FROM floors AS f));
$$;

REVOKE ALL ON FUNCTION game.admin_bot_wallets(timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_bot_wallets(timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.admin_bot_wallets(timestamptz, timestamptz) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- Tài Xỉu's crowd: its settings (gid 100) and each pool's main balance.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_bot_crowd_pools() RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'settings', (SELECT to_jsonb(s) FROM game.crowd_settings AS s WHERE s.game_id = 100),
        'pools', coalesce((SELECT jsonb_agg(jsonb_build_object(
                               'gameId', c.game_id, 'side', c.side, 'playerId', c.player_id, 'name', p.display_name,
                               'balance', coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.owner_id = c.player_id AND a.kind = 1), 0))
                           ORDER BY c.game_id, c.side)
                             FROM game.crowd_pool AS c JOIN identity.player AS p ON p.id = c.player_id), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.admin_bot_crowd_pools() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_bot_crowd_pools() TO backoffice_app;
ALTER FUNCTION game.admin_bot_crowd_pools() OWNER TO admin_board_reader;
