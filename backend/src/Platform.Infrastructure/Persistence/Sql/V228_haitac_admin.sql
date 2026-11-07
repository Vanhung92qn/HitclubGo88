-- V228 (stamp 20261107163000): Hai Tac's chains on the slots' admin board (docs/THIET-KE-SLOT-LON.md §18, HT14, approved 2026-11-07).
-- game.admin_slot_board is rebuilt from its newest definition on main, V222_bigslot_admin.sql (its owner, admin_board_reader, stays),
-- with what a chain of free spins adds, per bot or player and source: the chains whose first free spin was spun in the span - the one
-- whose link (free_spins_from) is a paid spin still there - those of them at x2, and what every free spin's lines paid; a recent spin
-- says its multiplier. Every other number reads as before: a version without a chain starts chains at x1 alone, Than Tai's, Thuy
-- Cung's and Avenger's included (each counts its chains of free spins), and a mini slot has none.
-- Live-safe: a function replaced; nothing a spin reads or writes is altered or locked.

CREATE OR REPLACE FUNCTION game.admin_slot_board(p_game_id smallint, p_from timestamptz, p_until timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH spins AS (
        SELECT s.*, (p.kind = 2) AS bot, p.username, p.display_name, CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS charged,
               -- The first free spin of a chain: the spin it found its free spins from was a paid one (and is still there).
               (s.free_spin AND l.free_spin IS false) AS chain_start
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
          LEFT JOIN game.slot_spin AS l ON l.id = s.free_spins_from
         WHERE s.game_id = p_game_id AND s.created_at >= p_from AND s.created_at < p_until
    ),
    gambles AS (
        SELECT x.* FROM game.slot_gamble AS x
         WHERE x.game_id = p_game_id AND x.created_at >= p_from AND x.created_at < p_until
    )
    SELECT jsonb_build_object(
        'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = p_game_id), false),
        'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.slot_lever AS l WHERE l.game_id = p_game_id), 0),
        'gambleLoseBp', coalesce((SELECT l.gamble_lose_bp FROM game.slot_lever AS l WHERE l.game_id = p_game_id), 0),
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
                       'toppedUp', x.topped_up,
                       'freeSpins', x.free_spins,
                       'freeSpinsWon', x.free_spins_won,
                       'bonusRounds', x.bonus_rounds,
                       'bonusWon', x.bonus_won,
                       'chainsStarted', x.chains_started,
                       'chainsDoubled', x.chains_doubled,
                       'freeWon', x.free_won) ORDER BY x.bot, x.outcome_from)
              FROM (SELECT s.bot, s.outcome_from, count(*) AS spins, sum(s.charged) AS bet, sum(s.won) AS won, sum(s.jackpot_won) AS jackpot_won,
                           count(*) FILTER (WHERE s.jackpot_won > 0) AS pops, sum(s.contribution) AS contributed, sum(s.top_up) AS topped_up,
                           count(*) FILTER (WHERE s.free_spin) AS free_spins, sum(s.free_spins_won) AS free_spins_won,
                           count(*) FILTER (WHERE s.bonus_multiplier IS NOT NULL) AS bonus_rounds, sum(s.bonus_won) AS bonus_won,
                           count(*) FILTER (WHERE s.chain_start) AS chains_started,
                           count(*) FILTER (WHERE s.chain_start AND s.multiplier = 2) AS chains_doubled,
                           coalesce(sum(s.won) FILTER (WHERE s.free_spin), 0) AS free_won
                      FROM spins AS s GROUP BY s.bot, s.outcome_from) AS x), '[]'::jsonb),
        'gambles', (SELECT jsonb_build_object(
                               'started', count(*),
                               'playing', count(*) FILTER (WHERE x.status = 2),
                               'collected', count(*) FILTER (WHERE x.status = 3),
                               'lost', count(*) FILTER (WHERE x.status = 4),
                               'gambled', coalesce(sum(x.base) FILTER (WHERE x.status <> 2), 0),
                               'paidBack', coalesce(sum(x.credit) FILTER (WHERE x.status = 3), 0),
                               'steered', (SELECT count(*) FROM game.slot_gamble_step AS t JOIN gambles AS y ON y.id = t.gamble_id WHERE t.steered))
                      FROM gambles AS x),
        -- The players' recent spins and the bots' apart: some 6,700 bot spins a day would hide a player's among them.
        'recent', coalesce((
            SELECT jsonb_agg(r.line ORDER BY r.id DESC)
              FROM (SELECT s.id,
                           jsonb_build_object('id', s.id, 'username', s.username, 'displayName', s.display_name, 'bot', s.bot,
                                              'stake', s.stake, 'bet', s.charged, 'symbols', s.symbols, 'won', s.won,
                                              'jackpotWon', s.jackpot_won, 'contributed', s.contribution, 'source', s.outcome_from,
                                              'free', s.free_spin, 'freeSpinsWon', s.free_spins_won, 'bonusWon', s.bonus_won,
                                              'multiplier', s.multiplier,
                                              'gamble', (SELECT jsonb_build_object('status', x.status, 'picks', x.step, 'base', x.base, 'credit', x.credit)
                                                           FROM game.slot_gamble AS x WHERE x.spin_id = s.id),
                                              'at', s.created_at) AS line
                      FROM spins AS s
                     WHERE NOT s.bot
                     ORDER BY s.id DESC
                     LIMIT 30) AS r), '[]'::jsonb),
        'recentBots', coalesce((
            SELECT jsonb_agg(r.line ORDER BY r.id DESC)
              FROM (SELECT s.id,
                           jsonb_build_object('id', s.id, 'username', s.username, 'displayName', s.display_name, 'bot', s.bot,
                                              'stake', s.stake, 'bet', s.charged, 'symbols', s.symbols, 'won', s.won,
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
