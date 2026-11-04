-- V173: the mini slots' bots (docs/THIET-KE-MINI-SLOT.md §12; owner 2026-11-05: "duyệt theo đề xuất Hũ tăng mỗi ngày 3%"):
--   * game.slot_bots: a game's switch for its bots, which come from the card games' reserve and spin as players do. No row,
--     or not enabled: no bot spins it. Written by the admin host only (result_setter), read by the game host (platform_app).
--   * game.admin_set_slot_bots: the switch's setter, result_setter's, as the auto-lose's is (V172).
--   * game.admin_slot_board, replaced (its owner, admin_board_reader, stays): the bots' switch; each pool's contribution and
--     pops over the span; the spins told apart by bot or player as well as by where their symbols came from; the players'
--     recent spins and the bots' apart, with the name the client shows.
-- A bot's spin is an ordinary spin (SlotSpinStore): what it puts in the jackpot and whether it pops are terms only a bot's spin
-- may carry, checked in C# and again in the spin's transaction, against identity.player.kind.
-- Live-safe: a new table, functions and grants; no table a spin reads is altered, nothing a running spin holds is locked.

CREATE TABLE game.slot_bots (
    game_id         smallint    PRIMARY KEY,
    enabled         boolean     NOT NULL,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text        NOT NULL
);

GRANT SELECT ON game.slot_bots TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- A game's bots, on or off. Null for a game that is no mini slot: nothing is written.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_slot_bots(p_game_id smallint, p_enabled boolean, p_by text) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.slot_bots (game_id, enabled, changed_at, changed_by)
    SELECT p_game_id, p_enabled, clock_timestamp(), p_by
     WHERE EXISTS (SELECT 1 FROM game.slot_pool AS p WHERE p.game_id = p_game_id)
    ON CONFLICT (game_id) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by
    RETURNING true;
$$;

REVOKE ALL ON FUNCTION game.admin_set_slot_bots(smallint, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_slot_bots(smallint, boolean, text) TO backoffice_app;
GRANT SELECT, INSERT, UPDATE ON game.slot_bots TO result_setter;
GRANT SELECT ON game.slot_pool TO result_setter;
ALTER FUNCTION game.admin_set_slot_bots(smallint, boolean, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- The board: a game over a span, its spins told apart by bot or player and by where their symbols came from: the players'
-- drawn spins are the game's own RTP. A span by its instants: business days are C#'s to compute (BusinessCalendar, rule 14).
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_slot_board(p_game_id smallint, p_from timestamptz, p_until timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH spins AS (
        SELECT s.*, (p.kind = 2) AS bot, p.username, p.display_name
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.game_id = p_game_id AND s.created_at >= p_from AND s.created_at < p_until
    )
    SELECT jsonb_build_object(
        'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = p_game_id), false),
        'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.slot_lever AS l WHERE l.game_id = p_game_id), 0),
        'botsOn', coalesce((SELECT b.enabled FROM game.slot_bots AS b WHERE b.game_id = p_game_id), false),
        'pools', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'stake', p.stake,
                       'seed', p.seed,
                       'contributionBp', p.contribution_bp,
                       'amount', greatest(coalesce(a.balance, 0), p.seed),
                       'contributed', coalesce((SELECT sum(s.contribution) FROM spins AS s WHERE s.pool_id = p.id), 0),
                       'pops', (SELECT count(*) FROM spins AS s WHERE s.pool_id = p.id AND s.jackpot_won > 0)) ORDER BY p.stake)
              FROM game.slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
             WHERE p.game_id = p_game_id), '[]'::jsonb),
        'bySource', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'bot', x.bot,
                       'source', x.outcome_from,
                       'spins', x.spins,
                       'bet', x.bet,
                       'won', x.won,
                       'jackpotWon', x.jackpot_won,
                       'pops', x.pops,
                       'contributed', x.contributed,
                       'toppedUp', x.topped_up) ORDER BY x.bot, x.outcome_from)
              FROM (SELECT s.bot, s.outcome_from, count(*) AS spins, sum(s.total_bet) AS bet, sum(s.won) AS won, sum(s.jackpot_won) AS jackpot_won,
                           count(*) FILTER (WHERE s.jackpot_won > 0) AS pops, sum(s.contribution) AS contributed, sum(s.top_up) AS topped_up
                      FROM spins AS s GROUP BY s.bot, s.outcome_from) AS x), '[]'::jsonb),
        -- The players' recent spins and the bots' apart: some 6,700 bot spins a day would hide a player's among them.
        'recent', coalesce((
            SELECT jsonb_agg(r.line ORDER BY r.id DESC)
              FROM (SELECT s.id,
                           jsonb_build_object('id', s.id, 'username', s.username, 'displayName', s.display_name, 'bot', s.bot,
                                              'stake', s.stake, 'bet', s.total_bet, 'symbols', s.symbols, 'won', s.won,
                                              'jackpotWon', s.jackpot_won, 'contributed', s.contribution, 'source', s.outcome_from,
                                              'at', s.created_at) AS line
                      FROM spins AS s
                     WHERE NOT s.bot
                     ORDER BY s.id DESC
                     LIMIT 30) AS r), '[]'::jsonb),
        'recentBots', coalesce((
            SELECT jsonb_agg(r.line ORDER BY r.id DESC)
              FROM (SELECT s.id,
                           jsonb_build_object('id', s.id, 'username', s.username, 'displayName', s.display_name, 'bot', s.bot,
                                              'stake', s.stake, 'bet', s.total_bet, 'symbols', s.symbols, 'won', s.won,
                                              'jackpotWon', s.jackpot_won, 'contributed', s.contribution, 'source', s.outcome_from,
                                              'at', s.created_at) AS line
                      FROM spins AS s
                     WHERE s.bot
                     ORDER BY s.id DESC
                     LIMIT 20) AS r), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(o.line ORDER BY o.id DESC)
              FROM (SELECT f.id,
                           jsonb_build_object('id', f.id, 'username', p.username, 'symbols', f.symbols, 'status', f.status, 'createdBy', f.created_by,
                                              'createdAt', f.created_at, 'appliedSpinId', f.applied_spin_id) AS line
                      FROM game.slot_force AS f
                      JOIN identity.player AS p ON p.id = f.player_id
                     WHERE f.game_id = p_game_id
                     ORDER BY f.status = 1 DESC, f.id DESC
                     LIMIT 20) AS o), '[]'::jsonb));
$$;

GRANT SELECT ON game.slot_bots TO admin_board_reader;
GRANT SELECT (kind, display_name) ON identity.player TO admin_board_reader;
