-- The cc30 slot family's own list of its versions, because a version need not keep a jackpot pool.
-- V1071: chat 49's own number (V1070-V1074); EF 20261229091000.
--
-- Why: three SECURITY DEFINER functions of the admin panel's Slot section found the family's games the only way the database
-- could until now - by the pools they keep, SELECT DISTINCT game_id FROM game.cc30_slot_pool. Khủng Long 633 (V1070) is the
-- family's first version with NO POOL AT ALL, so it fell out of all three at once:
--   * game.slot_admin_overview  -- no tile in the Slot section: no money of the day, nobody playing, no lever, no order waiting
--   * game.slot_admin_operations -- no line in that section's switch list, so an operator could not open or close 633 there
--   * game.slot_admin_stats     -- the "net" path: once its rows are compacted, every day of 633 would read zero for ever
-- Nothing on the money path reads such a list (the ledger's compaction goes by reference kind), so this is what the operator
-- sees, not what the books say. The lead chose this fix over living with the hole on 2026-12-28.
--
-- The list is a table and not a guess: a version with no pool, no session and no lever is still a version, and an admin page
-- must show it before anybody has played it. Each version's own migration adds its line here, as it already adds one to
-- game.session_game (docs/cong/go88/THEM-SLOT-KTEK.md §4).
--
-- What must hold whatever the code does:
--   * every version of Games.Slots.Cc30.Cc30Slots.All has exactly one row here, and no row names anything else  (Cc30SlotVersionTests)
--   * a row names a game served by each player's own session                                                    (FK to game.session_game)
--   * a game_id is here at most once                                                                            (PRIMARY KEY)
--
-- Live: one small table created and filled from the pools that exist, then three functions replaced where they stand. Owner,
-- SECURITY DEFINER, search_path and EXECUTE grants are kept by CREATE OR REPLACE; the bodies are the ones running now
-- (pg_get_functiondef on a database migrated through V1080, so V557's newer slot_admin_stats is the one taken), with nothing
-- changed in them but where the list of gids comes from. No lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- The table, and the versions that exist today: the twenty that keep pools, and 633 which keeps none.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.cc30_slot_version (
    game_id smallint PRIMARY KEY REFERENCES game.session_game (game_id)
);

COMMENT ON TABLE game.cc30_slot_version IS
    'The versions of the cc30 slot family (Games.Slots.Cc30.Cc30Slots.All), one row each. Here because a version need not keep a pool: the admin panel reads this, never game.cc30_slot_pool, for the list of the family''s games.';

INSERT INTO game.cc30_slot_version (game_id)
SELECT DISTINCT p.game_id FROM game.cc30_slot_pool AS p;

INSERT INTO game.cc30_slot_version (game_id) VALUES (633);

-- The owner of the three functions below, which is all that reads this table: no runtime role and no C# does.
GRANT SELECT ON game.cc30_slot_version TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- game.slot_admin_overview (V470): its tiles are of the family's versions, not of the pools they keep.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.slot_admin_overview(p_from timestamp with time zone, p_to timestamp with time zone, p_active_since timestamp with time zone, p_waiting_before timestamp with time zone, p_gamble_before timestamp with time zone)
 RETURNS jsonb
 LANGUAGE sql
 STABLE SECURITY DEFINER
 SET search_path TO 'pg_catalog', 'pg_temp'
AS $$
    WITH spins AS (
        SELECT s.game_id, s.player_id, p.kind = 2 AS bot,
               CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS bet,
               s.won + s.bonus_won + s.jackpot_won AS paid,
               s.jackpot_won, s.free_spin, s.bonus_multiplier IS NOT NULL AS bonus, s.created_at
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.created_at >= p_from AND s.created_at < p_to
    ),
    sessions AS (
        SELECT s.id, s.game_id, s.player_id, s.total_bet, s.won
          FROM game.cc30_slot_session AS s
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         WHERE s.opened_at >= p_from AND s.opened_at < p_to
    ),
    tiles AS (
        SELECT g.game_id, jsonb_build_object(
                   'gameId', g.game_id,
                   'family', 'spin',
                   'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = g.game_id), false),
                   'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.slot_lever AS l WHERE l.game_id = g.game_id), 0),
                   'gambleLoseBp', coalesce((SELECT l.gamble_lose_bp FROM game.slot_lever AS l WHERE l.game_id = g.game_id), 0),
                   'botsOn', coalesce((SELECT b.enabled FROM game.slot_bots AS b WHERE b.game_id = g.game_id), false),
                   'ordersWaiting', (SELECT count(*) FROM game.slot_force AS f WHERE f.game_id = g.game_id AND f.status = 1),
                   'people', (SELECT jsonb_build_object(
                                         'plays', count(*), 'players', count(DISTINCT s.player_id),
                                         'bet', coalesce(sum(s.bet), 0), 'paid', coalesce(sum(s.paid), 0),
                                         'pops', count(*) FILTER (WHERE s.jackpot_won > 0), 'popped', coalesce(sum(s.jackpot_won), 0),
                                         'free', count(*) FILTER (WHERE s.free_spin), 'bonus', count(*) FILTER (WHERE s.bonus))
                                FROM spins AS s WHERE s.game_id = g.game_id AND NOT s.bot),
                   'bots', (SELECT jsonb_build_object(
                                       'plays', count(*), 'players', count(DISTINCT s.player_id),
                                       'bet', coalesce(sum(s.bet), 0), 'paid', coalesce(sum(s.paid), 0))
                              FROM spins AS s WHERE s.game_id = g.game_id AND s.bot),
                   'playing', (SELECT count(DISTINCT s.player_id) FROM spins AS s
                                WHERE s.game_id = g.game_id AND NOT s.bot AND s.created_at >= p_active_since),
                   'gambles', (SELECT jsonb_build_object(
                                          'ended', count(*) FILTER (WHERE x.status <> 2),
                                          'staked', coalesce(sum(x.base) FILTER (WHERE x.status <> 2), 0),
                                          'paid', coalesce(sum(x.credit) FILTER (WHERE x.status = 3), 0),
                                          'playing', count(*) FILTER (WHERE x.status = 2),
                                          'held', coalesce(sum(x.credit) FILTER (WHERE x.status = 2), 0),
                                          'stale', count(*) FILTER (WHERE x.status = 2 AND x.last_step_at < p_gamble_before))
                                 FROM game.slot_gamble AS x
                                 JOIN identity.player AS p ON p.id = x.player_id AND p.kind <> 2
                                WHERE x.game_id = g.game_id
                                  AND (x.status = 2 OR (x.ended_at >= p_from AND x.ended_at < p_to))),
                   'freeSpinsHeld', (SELECT coalesce(sum(f.remaining), 0) FROM game.slot_free_spin AS f WHERE f.game_id = g.game_id),
                   'pools', (SELECT jsonb_build_object(
                                        'count', count(*),
                                        'top', max(greatest(coalesce(a.balance, 0), p.seed)),
                                        'underSeed', count(*) FILTER (WHERE a.balance < p.seed))
                               FROM game.slot_pool AS p
                               LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
                              WHERE p.game_id = g.game_id)) AS tile
          FROM (SELECT DISTINCT p.game_id FROM game.slot_pool AS p) AS g
        UNION ALL
        SELECT g.game_id, jsonb_build_object(
                   'gameId', g.game_id,
                   'family', 'cc30',
                   'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = g.game_id), false),
                   'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.cc30_slot_lever AS l WHERE l.game_id = g.game_id), 0),
                   'ordersWaiting', (SELECT count(*) FROM game.cc30_slot_force AS f WHERE f.game_id = g.game_id AND f.status = 1),
                   'people', (SELECT jsonb_build_object(
                                         'plays', count(*), 'players', count(DISTINCT s.player_id),
                                         'bet', coalesce(sum(s.total_bet), 0), 'paid', coalesce(sum(s.won), 0),
                                         'pops', coalesce(sum(t.pops), 0), 'popped', coalesce(sum(t.popped), 0))
                                FROM sessions AS s
                                LEFT JOIN LATERAL (SELECT count(*) AS pops, sum(st.jackpot_won + st.boost) AS popped
                                                     FROM game.cc30_slot_step AS st
                                                    WHERE st.session_id = s.id AND st.jackpot_tier IS NOT NULL) AS t ON true
                               WHERE s.game_id = g.game_id),
                   'playing', (SELECT count(DISTINCT s.player_id)
                                 FROM game.cc30_slot_session AS s
                                 JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
                                WHERE s.game_id = g.game_id AND s.stepped_at >= p_active_since),
                   'waiting', (SELECT jsonb_build_object(
                                          'count', count(*),
                                          'bet', coalesce(sum(s.total_bet), 0),
                                          'stale', count(*) FILTER (WHERE s.stepped_at < p_waiting_before))
                                 FROM game.cc30_slot_session AS s
                                WHERE s.game_id = g.game_id AND s.status = 1),
                   'pools', (SELECT jsonb_build_object(
                                        'count', count(*),
                                        'top', max(greatest(coalesce(a.balance, 0), p.seed)),
                                        'underSeed', count(*) FILTER (WHERE a.balance < p.seed))
                               FROM game.cc30_slot_pool AS p
                               LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
                              WHERE p.game_id = g.game_id)) AS tile
          FROM game.cc30_slot_version AS g
    )
    SELECT coalesce(jsonb_agg(t.tile ORDER BY t.game_id), '[]'::jsonb) FROM tiles AS t;
$$;

-- ---------------------------------------------------------------------------------------------------
-- game.slot_admin_stats (V473, last replaced by V557): same, for the "net" half of its game list.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.slot_admin_stats(p_days date[], p_since timestamp with time zone[], p_until timestamp with time zone[], p_games smallint[])
 RETURNS jsonb
 LANGUAGE sql
 STABLE SECURITY DEFINER
 SET search_path TO 'pg_catalog', 'pg_temp'
AS $$
    WITH horizon AS (
        SELECT coalesce(max(r.compacted_until), '-infinity'::timestamptz) AS compacted,
               coalesce((SELECT max(x.ended_until) FROM ledger.compaction_batch AS x WHERE x.reference_kind IN (15, 19, 25)),
                        '-infinity'::timestamptz) AS reached
          FROM ledger.compaction_run AS r
    ),
    slot_games AS (
        SELECT DISTINCT p.game_id FROM game.slot_pool AS p
        UNION
        SELECT v.game_id FROM game.cc30_slot_version AS v
    ),
    days AS (
        SELECT u.day, u.since, u.until,
               CASE WHEN b.business_day IS NOT NULL THEN 'built' WHEN u.since >= h.compacted AND u.since > h.reached THEN 'raw' ELSE 'net' END AS kind
          FROM unnest(p_days, p_since, p_until) AS u(day, since, until)
         CROSS JOIN horizon AS h
          LEFT JOIN report.slot_day_build AS b ON b.business_day = u.day
    ),
    rows AS (
        SELECT d.business_day AS day, d.game_id, d.level, d.extra_level, d.bot, d.source, d.plays, d.players, d.bet, d.paid, d.contribution,
               d.top_up, d.pops, d.popped, d.free_played, d.free_won, d.bonus_rounds, d.bonus_won, d.option_steps, d.free_steps, d.pick_steps,
               d.respin_steps, d.with_option, d.with_free, d.with_pick, d.with_respin, d.open_plays
          FROM days AS k
          JOIN report.slot_day AS d ON d.business_day = k.day
         WHERE k.kind = 'built'
        UNION ALL
        SELECT k.day, r.*
          FROM days AS k
         CROSS JOIN LATERAL report.slot_day_rows(k.day, k.since, k.until) AS r
         WHERE k.kind = 'raw'
    ),
    kept AS (
        SELECT r.* FROM rows AS r WHERE p_games IS NULL OR r.game_id = ANY (p_games)
    ),
    game_rows AS (
        SELECT g.business_day AS day, g.game_id, g.bot, g.plays, g.players, g.gambles, g.gamble_staked, g.gamble_paid, g.gambles_lost
          FROM days AS k
          JOIN report.slot_day_game AS g ON g.business_day = k.day
         WHERE k.kind = 'built' AND (p_games IS NULL OR g.game_id = ANY (p_games))
        UNION ALL
        SELECT k.day, r.*
          FROM days AS k
         CROSS JOIN LATERAL report.slot_day_game_rows(k.day, k.since, k.until) AS r
         WHERE k.kind = 'raw' AND (p_games IS NULL OR r.game_id = ANY (p_games))
    ),
    nets AS (
        SELECT d.business_day AS day, d.game_id, p.kind = 2 AS bot, sum(d.rounds)::bigint AS plays, count(DISTINCT d.player_id) AS players,
               sum(d.lost - d.won)::bigint AS house_net
          FROM days AS k
          JOIN report.player_day AS d ON d.business_day = k.day
          JOIN slot_games AS s ON s.game_id = d.game_id
          JOIN identity.player AS p ON p.id = d.player_id
         WHERE k.kind = 'net' AND (p_games IS NULL OR d.game_id = ANY (p_games))
         GROUP BY d.business_day, d.game_id, p.kind = 2
    )
    SELECT jsonb_build_object(
        'compactedUntil', (SELECT CASE WHEN h.compacted = '-infinity' THEN NULL ELSE h.compacted END FROM horizon AS h),
        'days', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                             'day', k.day,
                             'kind', k.kind,
                             'people', jsonb_build_object(
                                 'plays', coalesce(x.plays, n.plays, 0),
                                 'players', coalesce(gp.players, n.players, 0),
                                 'bet', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(x.bet, 0) END,
                                 'paid', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(x.paid, 0) END,
                                 'houseNet', CASE WHEN k.kind = 'net' THEN coalesce(n.house_net, 0) ELSE coalesce(x.bet, 0) - coalesce(x.paid, 0) END,
                                 'pops', coalesce(x.pops, 0),
                                 'popped', coalesce(x.popped, 0)),
                             'bots', jsonb_build_object(
                                 'plays', coalesce(xb.plays, nb.plays, 0),
                                 'bet', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(xb.bet, 0) END,
                                 'paid', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(xb.paid, 0) END,
                                 'houseNet', CASE WHEN k.kind = 'net' THEN coalesce(nb.house_net, 0) ELSE coalesce(xb.bet, 0) - coalesce(xb.paid, 0) END)) ORDER BY k.day), '[]'::jsonb)
                   FROM days AS k
                   LEFT JOIN (SELECT r.day, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid, sum(r.pops) AS pops, sum(r.popped) AS popped
                                FROM kept AS r WHERE NOT r.bot GROUP BY r.day) AS x ON x.day = k.day
                   LEFT JOIN (SELECT r.day, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid
                                FROM kept AS r WHERE r.bot GROUP BY r.day) AS xb ON xb.day = k.day
                   LEFT JOIN (SELECT g.day, sum(g.players) AS players FROM game_rows AS g WHERE NOT g.bot GROUP BY g.day) AS gp ON gp.day = k.day
                   LEFT JOIN (SELECT n.day, sum(n.plays) AS plays, sum(n.players) AS players, sum(n.house_net) AS house_net
                                FROM nets AS n WHERE NOT n.bot GROUP BY n.day) AS n ON n.day = k.day
                   LEFT JOIN (SELECT n.day, sum(n.plays) AS plays, sum(n.house_net) AS house_net
                                FROM nets AS n WHERE n.bot GROUP BY n.day) AS nb ON nb.day = k.day),
        'games', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                              'gameId', x.game_id, 'bot', x.bot, 'plays', x.plays, 'playerDays', coalesce(gp.player_days, 0),
                              'bet', x.bet, 'paid', x.paid, 'contribution', x.contribution, 'topUp', x.top_up, 'pops', x.pops, 'popped', x.popped,
                              'freePlayed', x.free_played, 'freeWon', x.free_won, 'bonusRounds', x.bonus_rounds, 'bonusWon', x.bonus_won,
                              'optionSteps', x.option_steps, 'freeSteps', x.free_steps, 'pickSteps', x.pick_steps, 'respinSteps', x.respin_steps,
                              'withOption', x.with_option, 'withFree', x.with_free, 'withPick', x.with_pick, 'withRespin', x.with_respin,
                              'openPlays', x.open_plays,
                              'gambles', coalesce(gp.gambles, 0), 'gambleStaked', coalesce(gp.gamble_staked, 0), 'gamblePaid', coalesce(gp.gamble_paid, 0),
                              'gamblesLost', coalesce(gp.gambles_lost, 0),
                              'netOnly', coalesce(n.house_net, 0), 'netOnlyPlays', coalesce(n.plays, 0)) ORDER BY x.game_id, x.bot), '[]'::jsonb)
                    FROM (SELECT r.game_id, r.bot, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid, sum(r.contribution) AS contribution,
                                 sum(r.top_up) AS top_up, sum(r.pops) AS pops, sum(r.popped) AS popped, sum(r.free_played) AS free_played,
                                 sum(r.free_won) AS free_won, sum(r.bonus_rounds) AS bonus_rounds, sum(r.bonus_won) AS bonus_won,
                                 sum(r.option_steps) AS option_steps, sum(r.free_steps) AS free_steps, sum(r.pick_steps) AS pick_steps,
                                 sum(r.respin_steps) AS respin_steps, sum(r.with_option) AS with_option, sum(r.with_free) AS with_free,
                                 sum(r.with_pick) AS with_pick, sum(r.with_respin) AS with_respin, sum(r.open_plays) AS open_plays
                            FROM kept AS r GROUP BY r.game_id, r.bot
                          UNION
                          -- A game with net-only days alone still gets its line.
                          SELECT n.game_id, n.bot, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
                            FROM nets AS n
                           WHERE NOT EXISTS (SELECT 1 FROM kept AS r WHERE r.game_id = n.game_id AND r.bot = n.bot)
                           GROUP BY n.game_id, n.bot) AS x
                    LEFT JOIN (SELECT g.game_id, g.bot, sum(g.players) AS player_days, sum(g.gambles) AS gambles, sum(g.gamble_staked) AS gamble_staked,
                                      sum(g.gamble_paid) AS gamble_paid, sum(g.gambles_lost) AS gambles_lost
                                 FROM game_rows AS g GROUP BY g.game_id, g.bot) AS gp ON gp.game_id = x.game_id AND gp.bot = x.bot
                    LEFT JOIN (SELECT n.game_id, n.bot, sum(n.plays) AS plays, sum(n.house_net) AS house_net
                                 FROM nets AS n GROUP BY n.game_id, n.bot) AS n ON n.game_id = x.game_id AND n.bot = x.bot),
        'sources', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                'gameId', x.game_id, 'source', x.source, 'plays', x.plays, 'bet', x.bet, 'paid', x.paid, 'pops', x.pops) ORDER BY x.game_id, x.source), '[]'::jsonb)
                      FROM (SELECT r.game_id, r.source, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid, sum(r.pops) AS pops
                              FROM kept AS r WHERE NOT r.bot GROUP BY r.game_id, r.source) AS x),
        'levels', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                               'gameId', x.game_id, 'level', x.level, 'extraLevel', x.extra_level, 'plays', x.plays, 'bet', x.bet, 'paid', x.paid,
                               'pops', x.pops, 'popped', x.popped) ORDER BY x.game_id, x.level, x.extra_level), '[]'::jsonb)
                     FROM (SELECT r.game_id, r.level, r.extra_level, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid,
                                  sum(r.pops) AS pops, sum(r.popped) AS popped
                             FROM kept AS r WHERE NOT r.bot GROUP BY r.game_id, r.level, r.extra_level) AS x));
$$;

-- ---------------------------------------------------------------------------------------------------
-- game.slot_admin_operations (V474): same, for the switch list of the Slot section.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.slot_admin_operations(p_waiting_since timestamp with time zone, p_old_order timestamp with time zone)
 RETURNS jsonb
 LANGUAGE sql
 STABLE SECURITY DEFINER
 SET search_path TO 'pg_catalog', 'pg_temp'
AS $$
    WITH games AS (
        SELECT DISTINCT p.game_id FROM game.slot_pool AS p
        UNION
        SELECT v.game_id FROM game.cc30_slot_version AS v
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
