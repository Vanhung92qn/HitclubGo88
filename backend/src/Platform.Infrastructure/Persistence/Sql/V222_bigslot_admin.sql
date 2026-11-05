-- V222: the big slots on the mini slots' admin page (docs/THIET-KE-SLOT-LON.md §9, Q13 approved 2026-11-05), built on the board
-- of V173 and the watch of V174:
--   * game.admin_set_slot_gamble_lose: a game's X2 lose lever (game.slot_lever.gamble_lose_bp, V220), result_setter's as the
--     auto-lose's is (V172).
--   * game.admin_slot_games, game.admin_slot_board, game.admin_slot_live, game.admin_slot_period, replaced (their owner,
--     admin_board_reader, stays): a free spin took nothing from the wallet, and what a spin paid includes its bonus round; an
--     X2 gamble is a round of its game - what it gambled out of the wallet, what it paid back - so what the house kept is what the
--     people lost over both. The board tells free spins, bonus rounds and X2 apart, with the X2 lever; a tile tells the free
--     spins its players hold and the gambles that play. A mini slot's numbers do not change: no spin of it is free, opens a bonus
--     round or is gambled.
-- A day rolled up (report.player_day) counts a spin and an X2 gamble each as one round: the days not rolled up count them alike, so
-- a span reads the same across the horizon.
-- Days and instants are C#'s (BusinessCalendar, CLAUDE.md rule 14): SQL never converts a time zone.
-- Live-safe: functions and grants only; nothing a spin or a gamble reads or writes is altered or locked.

-- ---------------------------------------------------------------------------------------------------
-- A game's X2 lose lever: parts of ten thousand of the picks that would have won, lost instead (and marked steered).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_slot_gamble_lose(p_game_id smallint, p_bp integer, p_by text) RETURNS void
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.slot_lever (game_id, gamble_lose_bp, changed_at, changed_by)
    VALUES (p_game_id, p_bp, clock_timestamp(), p_by)
    ON CONFLICT (game_id) DO UPDATE SET gamble_lose_bp = EXCLUDED.gamble_lose_bp, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by;
$$;

REVOKE ALL ON FUNCTION game.admin_set_slot_gamble_lose(smallint, integer, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_slot_gamble_lose(smallint, integer, text) TO backoffice_app;
ALTER FUNCTION game.admin_set_slot_gamble_lose(smallint, integer, text) OWNER TO result_setter;

-- What the readers below read of the big slots, column by column where a table holds more than they show.
GRANT SELECT (player_id, game_id, stake, remaining) ON game.slot_free_spin TO admin_board_reader;
GRANT SELECT (gamble_id, step, won, steered) ON game.slot_gamble_step TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- Each slot as its tile shows it - V174's, and a big slot's X2 lever, the free spins its players hold, the gambles that play.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_slot_games() RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'gameId', g.game_id,
               'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = g.game_id), false),
               'botsOn', coalesce((SELECT b.enabled FROM game.slot_bots AS b WHERE b.game_id = g.game_id), false),
               'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.slot_lever AS l WHERE l.game_id = g.game_id), 0),
               'gambleLoseBp', coalesce((SELECT l.gamble_lose_bp FROM game.slot_lever AS l WHERE l.game_id = g.game_id), 0),
               'freeSpinsHeld', coalesce((SELECT sum(f.remaining) FROM game.slot_free_spin AS f WHERE f.game_id = g.game_id), 0),
               'gamblesPlaying', (SELECT count(*) FROM game.slot_gamble AS x WHERE x.game_id = g.game_id AND x.status = 2),
               'gambleHeld', coalesce((SELECT sum(x.credit) FROM game.slot_gamble AS x WHERE x.game_id = g.game_id AND x.status = 2), 0),
               'jackpots', (SELECT jsonb_agg(jsonb_build_object('stake', p.stake, 'seed', p.seed, 'amount', greatest(coalesce(a.balance, 0), p.seed))
                                             ORDER BY p.stake)
                              FROM game.slot_pool AS p
                              LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
                             WHERE p.game_id = g.game_id)) ORDER BY g.game_id), '[]'::jsonb)
      FROM (SELECT DISTINCT p.game_id FROM game.slot_pool AS p) AS g
$$;

-- ---------------------------------------------------------------------------------------------------
-- The board of a game over a span - V173's, with what a big slot adds: per bot or player and source, the spins that were free,
-- the bonus rounds and what they paid, the free spins won; "bet" what left the wallets (a free spin's nothing). The span's X2
-- gambles: how many, how they ended, what they gambled and paid back, the picks a lever lost. Recent spins with their gamble.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_slot_board(p_game_id smallint, p_from timestamptz, p_until timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH spins AS (
        SELECT s.*, (p.kind = 2) AS bot, p.username, p.display_name, CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS charged
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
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
                       'bonusWon', x.bonus_won) ORDER BY x.bot, x.outcome_from)
              FROM (SELECT s.bot, s.outcome_from, count(*) AS spins, sum(s.charged) AS bet, sum(s.won) AS won, sum(s.jackpot_won) AS jackpot_won,
                           count(*) FILTER (WHERE s.jackpot_won > 0) AS pops, sum(s.contribution) AS contributed, sum(s.top_up) AS topped_up,
                           count(*) FILTER (WHERE s.free_spin) AS free_spins, sum(s.free_spins_won) AS free_spins_won,
                           count(*) FILTER (WHERE s.bonus_multiplier IS NOT NULL) AS bonus_rounds, sum(s.bonus_won) AS bonus_won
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

-- ---------------------------------------------------------------------------------------------------
-- Who is spinning now - V174's, each person's day counting what a big slot adds: "bet" what left the wallet (a free spin's nothing,
-- an X2's win gambled), "paid" what came back (a bonus round, an X2 stopped); the X2 gambles of the day; recent spins with theirs.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_slot_live(p_game_id smallint, p_day_from timestamptz, p_active_since timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH today AS (
        SELECT s.id, s.game_id, s.player_id, s.stake, CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS charged, s.symbols, s.won,
               s.jackpot_won, s.bonus_won, s.free_spin, s.free_spins_won, s.outcome_from, s.created_at,
               (p.kind = 2) AS bot
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.created_at >= p_day_from
           AND (p_game_id IS NULL OR s.game_id = p_game_id)
    ),
    gambled AS (
        SELECT x.player_id, x.game_id, count(*) AS gambles, sum(x.base) AS bet, sum(x.credit) FILTER (WHERE x.status = 3) AS paid
          FROM game.slot_gamble AS x
         WHERE x.created_at >= p_day_from
           AND (p_game_id IS NULL OR x.game_id = p_game_id)
         GROUP BY x.player_id, x.game_id
    ),
    active AS (
        SELECT t.player_id, t.game_id, max(t.created_at) AS last_at
          FROM today AS t
         WHERE NOT t.bot AND t.created_at >= p_active_since
         GROUP BY t.player_id, t.game_id
         ORDER BY last_at DESC, t.player_id
         LIMIT 100
    )
    SELECT jsonb_build_object(
        'botsActive', (SELECT count(DISTINCT t.player_id) FROM today AS t WHERE t.bot AND t.created_at >= p_active_since),
        'botsByGame', coalesce((SELECT jsonb_object_agg(x.game_id, x.bots)
                                  FROM (SELECT t.game_id, count(DISTINCT t.player_id) AS bots FROM today AS t
                                         WHERE t.bot AND t.created_at >= p_active_since GROUP BY t.game_id) AS x), '{}'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', a.player_id,
                       'username', p.username,
                       'displayName', p.display_name,
                       'test', p.is_test_account OR coalesce(p.label = 6, false),
                       'gameId', a.game_id,
                       'spins', d.spins,
                       'gambles', coalesce(g.gambles, 0),
                       'bet', d.bet + coalesce(g.bet, 0),
                       'paid', d.paid + coalesce(g.paid, 0),
                       'net', d.paid + coalesce(g.paid, 0) - d.bet - coalesce(g.bet, 0),
                       'lastAt', a.last_at,
                       'recent', r.spins) ORDER BY a.last_at DESC, a.player_id)
              FROM active AS a
              JOIN identity.player AS p ON p.id = a.player_id
              LEFT JOIN gambled AS g ON g.player_id = a.player_id AND g.game_id = a.game_id
             CROSS JOIN LATERAL (SELECT count(*) AS spins, sum(t.charged) AS bet, sum(t.won + t.bonus_won + t.jackpot_won) AS paid
                                   FROM today AS t
                                  WHERE t.player_id = a.player_id AND t.game_id = a.game_id) AS d
             CROSS JOIN LATERAL (SELECT jsonb_agg(jsonb_build_object('id', x.id, 'stake', x.stake, 'bet', x.charged, 'symbols', x.symbols,
                                                                     'won', x.won, 'jackpotWon', x.jackpot_won, 'source', x.outcome_from,
                                                                     'free', x.free_spin, 'freeSpinsWon', x.free_spins_won, 'bonusWon', x.bonus_won,
                                                                     'gamble', (SELECT jsonb_build_object('status', y.status, 'picks', y.step, 'base', y.base, 'credit', y.credit)
                                                                                  FROM game.slot_gamble AS y WHERE y.spin_id = x.id),
                                                                     'at', x.created_at) ORDER BY x.id DESC) AS spins
                                   FROM (SELECT t.* FROM today AS t
                                          WHERE t.player_id = a.player_id AND t.game_id = a.game_id
                                          ORDER BY t.id DESC
                                          LIMIT 20) AS x) AS r), '[]'::jsonb))
$$;

-- ---------------------------------------------------------------------------------------------------
-- A span of business days - V174's, a big slot's spins counted as what they took from the wallets and paid back, and its X2 gambles
-- that ended in the span as rounds of their own (as report.round_positions counts them, V221): what they gambled, what they paid
-- back. "spins" counts a game's rounds: a mini slot's are its spins.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_slot_period(p_game_id smallint, p_days date[], p_since timestamptz[], p_until timestamptz[]) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH bounds AS (
        SELECT u.day, u.since, u.until FROM unnest(p_days, p_since, p_until) AS u(day, since, until)
    ),
    -- One read of the horizon for the whole statement: every row below sees the same one.
    horizon AS (
        SELECT h.rolled_up_day, coalesce(h.rolled_up_until, '-infinity'::timestamptz) AS rolled_up_until
          FROM report.horizon() AS h
    ),
    games AS (
        SELECT DISTINCT p.game_id FROM game.slot_pool AS p WHERE p_game_id IS NULL OR p.game_id = p_game_id
    ),
    -- The raw spins of what is not rolled up: told apart by the moment they were spun, never by whether they still exist.
    spun AS (
        SELECT b.day, s.game_id, s.player_id, count(*) AS spins, sum(CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END) AS bet,
               sum(s.won + s.bonus_won + s.jackpot_won) AS paid, max(s.created_at) AS last_at
          FROM bounds AS b
         CROSS JOIN horizon AS h
          JOIN game.slot_spin AS s ON s.created_at >= b.since AND s.created_at < b.until AND s.created_at >= h.rolled_up_until
          JOIN games AS g ON g.game_id = s.game_id
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         GROUP BY b.day, s.game_id, s.player_id
    ),
    -- The raw X2 gambles of what is not rolled up, by when they ended, as report.round_positions tells them.
    gambled AS (
        SELECT b.day, x.game_id, x.player_id, count(*) AS spins, sum(x.base) AS bet,
               sum(CASE WHEN x.status = 3 THEN x.credit ELSE 0 END) AS paid, max(x.ended_at) AS last_at
          FROM bounds AS b
         CROSS JOIN horizon AS h
          JOIN game.slot_gamble AS x ON x.status IN (3, 4) AND x.ended_at >= b.since AND x.ended_at < b.until AND x.ended_at >= h.rolled_up_until
          JOIN games AS g ON g.game_id = x.game_id
          JOIN identity.player AS p ON p.id = x.player_id AND p.kind <> 2
         GROUP BY b.day, x.game_id, x.player_id
    ),
    -- What is rolled up: a slot's position nets its player's account (report.round_positions, V171, V221): its "lost" is what
    -- the house kept, its "won" what it paid over the bet.
    rolled AS (
        SELECT d.business_day AS day, d.game_id, d.player_id, d.rounds::bigint AS spins, d.lost - d.won AS house_net
          FROM report.player_day AS d
          JOIN bounds AS b ON b.day = d.business_day
         CROSS JOIN horizon AS h
          JOIN games AS g ON g.game_id = d.game_id
          JOIN identity.player AS p ON p.id = d.player_id AND p.kind <> 2
         WHERE d.business_day <= h.rolled_up_day
    ),
    tally AS (
        SELECT s.day, s.game_id, s.player_id, s.spins, s.bet, s.paid, s.bet - s.paid AS house_net, s.last_at FROM spun AS s
        UNION ALL
        SELECT x.day, x.game_id, x.player_id, x.spins, x.bet, x.paid, x.bet - x.paid, x.last_at FROM gambled AS x
        UNION ALL
        SELECT r.day, r.game_id, r.player_id, r.spins, NULL::numeric, NULL::numeric, r.house_net, NULL::timestamptz FROM rolled AS r
    ),
    people AS (
        SELECT l.player_id, sum(l.spins) AS spins, sum(l.bet) AS bet, sum(l.paid) AS paid, -sum(l.house_net) AS net,
               max(l.last_at) AS last_at, array_agg(DISTINCT l.game_id ORDER BY l.game_id) AS games
          FROM tally AS l
         GROUP BY l.player_id
         ORDER BY spins DESC, l.player_id
         LIMIT 300
    )
    SELECT jsonb_build_object(
        'rolledUpDay', (SELECT h.rolled_up_day FROM horizon AS h),
        'totals', (SELECT jsonb_build_object(
                              'spins', coalesce(sum(l.spins), 0),
                              'players', count(DISTINCT l.player_id),
                              'bet', coalesce(sum(l.bet), 0),
                              'paid', coalesce(sum(l.paid), 0),
                              'houseNet', coalesce(sum(l.house_net), 0))
                     FROM tally AS l),
        'days', (SELECT jsonb_agg(jsonb_build_object(
                            'day', b.day,
                            'rolled', coalesce(b.day <= h.rolled_up_day, false),
                            'spins', coalesce(x.spins, 0),
                            'players', coalesce(x.players, 0),
                            'bet', CASE WHEN coalesce(b.day <= h.rolled_up_day, false) THEN NULL ELSE coalesce(x.bet, 0) END,
                            'paid', CASE WHEN coalesce(b.day <= h.rolled_up_day, false) THEN NULL ELSE coalesce(x.paid, 0) END,
                            'houseNet', coalesce(x.house_net, 0)) ORDER BY b.day)
                   FROM bounds AS b
                  CROSS JOIN horizon AS h
                   LEFT JOIN (SELECT l.day, sum(l.spins) AS spins, count(DISTINCT l.player_id) AS players, sum(l.bet) AS bet,
                                     sum(l.paid) AS paid, sum(l.house_net) AS house_net
                                FROM tally AS l GROUP BY l.day) AS x ON x.day = b.day),
        'games', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                             'gameId', g.game_id,
                             'spins', coalesce(x.spins, 0),
                             'players', coalesce(x.players, 0),
                             'bet', coalesce(x.bet, 0),
                             'paid', coalesce(x.paid, 0),
                             'houseNet', coalesce(x.house_net, 0)) ORDER BY g.game_id), '[]'::jsonb)
                    FROM games AS g
                    LEFT JOIN (SELECT l.game_id, sum(l.spins) AS spins, count(DISTINCT l.player_id) AS players, sum(l.bet) AS bet,
                                      sum(l.paid) AS paid, sum(l.house_net) AS house_net
                                 FROM tally AS l GROUP BY l.game_id) AS x ON x.game_id = g.game_id),
        'players', coalesce((SELECT jsonb_agg(jsonb_build_object(
                                        'playerId', x.player_id,
                                        'username', p.username,
                                        'displayName', p.display_name,
                                        'test', p.is_test_account OR coalesce(p.label = 6, false),
                                        'games', to_jsonb(x.games),
                                        'spins', x.spins,
                                        'bet', x.bet,
                                        'paid', x.paid,
                                        'net', x.net,
                                        'lastAt', x.last_at) ORDER BY x.net DESC, x.player_id)
                               FROM people AS x
                               JOIN identity.player AS p ON p.id = x.player_id), '[]'::jsonb))
$$;
