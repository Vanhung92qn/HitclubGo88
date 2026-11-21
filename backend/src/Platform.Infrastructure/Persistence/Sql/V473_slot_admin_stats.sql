-- V473 (stamp 20261122003000): the admin's Slot section, part three — statistics over any span and the players (docs/THIET-KE-ADMIN-SLOT.md
-- §5, step D). Read-only, P8.
--
--   * game.slot_admin_stats(p_days, p_since, p_until, p_games): business days, each given by the admin process as its date and its instants
--     [since, until) (CLAUDE.md rule 14), of the games p_games (null: every one). A day is read from its summary once built (report.slot_day,
--     V472); from its raw rows while it has no build and the compaction has not reached it (today, or a day the worker has not built yet);
--     and, reached by the compaction with no build, from report.player_day — its net alone, as the Mini Slot page reads such a day (V174).
--     Out: each day (people and bots apart), each game (features, X2), each game by where its outcomes came from (the drawn ones are the
--     game's own return), each game by level.
--   * game.slot_admin_players(p_from, p_to, p_search, p_offset, p_limit): the people who played any of the games in [p_from, p_to) — raw rows
--     only, the compaction's 30 days at most — most put in first, a page and how many there are; with what they hold now: free spins,
--     gambles playing, sessions waiting.
--   * game.slot_admin_player(p_player, p_from, p_to): one person, game by game, over the same span; their free spins by game and stake, their
--     gambles playing and sessions waiting.
-- A person is a player whose kind is not a bot's (2); money as V470 counts it.
--
-- Every function: SECURITY DEFINER owned by admin_board_reader (NOLOGIN, V140), EXECUTE to backoffice_app alone. Live-safe: functions only.

CREATE FUNCTION game.slot_admin_stats(p_days date[], p_since timestamptz[], p_until timestamptz[], p_games smallint[]) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH horizon AS (
        SELECT coalesce(max(r.compacted_until), '-infinity'::timestamptz) AS compacted FROM ledger.compaction_run AS r
    ),
    slot_games AS (
        SELECT DISTINCT p.game_id FROM game.slot_pool AS p
        UNION
        SELECT DISTINCT p.game_id FROM game.cc30_slot_pool AS p
    ),
    days AS (
        SELECT u.day, u.since, u.until,
               CASE WHEN b.business_day IS NOT NULL THEN 'built' WHEN u.since >= h.compacted THEN 'raw' ELSE 'net' END AS kind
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

REVOKE ALL ON FUNCTION game.slot_admin_stats(date[], timestamptz[], timestamptz[], smallint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_stats(date[], timestamptz[], timestamptz[], smallint[]) TO backoffice_app;
ALTER FUNCTION game.slot_admin_stats(date[], timestamptz[], timestamptz[], smallint[]) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- The people of a span.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_players(p_from timestamptz, p_to timestamptz, p_search text, p_offset integer, p_limit integer) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH plays AS (
        SELECT s.player_id, s.game_id, CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS bet, s.won + s.bonus_won + s.jackpot_won AS paid,
               s.jackpot_won AS popped, s.created_at AS at
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         WHERE s.created_at >= p_from AND s.created_at < p_to
        UNION ALL
        SELECT s.player_id, s.game_id, s.total_bet, s.won, coalesce(t.popped, 0), s.stepped_at
          FROM game.cc30_slot_session AS s
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
          LEFT JOIN LATERAL (SELECT sum(st.jackpot_won + st.boost) AS popped
                               FROM game.cc30_slot_step AS st
                              WHERE st.session_id = s.id AND st.jackpot_tier IS NOT NULL) AS t ON true
         WHERE s.opened_at >= p_from AND s.opened_at < p_to
    ),
    people AS (
        SELECT x.player_id, count(*) AS plays, sum(x.bet) AS bet, sum(x.paid) AS paid, max(x.paid) AS best,
               count(*) FILTER (WHERE x.popped > 0) AS pops, sum(x.popped) AS popped, max(x.at) AS last_at,
               array_agg(DISTINCT x.game_id ORDER BY x.game_id) AS games
          FROM plays AS x
         GROUP BY x.player_id
    ),
    matched AS (
        SELECT x.*, p.username, p.display_name, p.is_test_account OR coalesce(p.label = 6, false) AS test
          FROM people AS x
          JOIN identity.player AS p ON p.id = x.player_id
         WHERE p_search IS NULL OR p.username ILIKE '%' || p_search || '%' OR p.display_name ILIKE '%' || p_search || '%' OR p.id::text = p_search
    )
    SELECT jsonb_build_object(
        'total', (SELECT count(*) FROM matched),
        'lines', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', m.player_id, 'username', m.username, 'displayName', m.display_name, 'test', m.test,
                       'plays', m.plays, 'bet', m.bet, 'paid', m.paid, 'best', m.best, 'pops', m.pops, 'popped', m.popped,
                       'lastAt', m.last_at, 'games', to_jsonb(m.games),
                       'freeSpinsHeld', (SELECT coalesce(sum(f.remaining), 0) FROM game.slot_free_spin AS f WHERE f.player_id = m.player_id),
                       'gamblesPlaying', (SELECT count(*) FROM game.slot_gamble AS g WHERE g.player_id = m.player_id AND g.status = 2),
                       'sessionsOpen', (SELECT count(*) FROM game.cc30_slot_session AS s WHERE s.player_id = m.player_id AND s.status = 1))
                       ORDER BY m.bet DESC, m.player_id)
              FROM (SELECT * FROM matched ORDER BY bet DESC, player_id OFFSET greatest(p_offset, 0) LIMIT least(greatest(p_limit, 1), 200)) AS m),
            '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.slot_admin_players(timestamptz, timestamptz, text, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_players(timestamptz, timestamptz, text, integer, integer) TO backoffice_app;
ALTER FUNCTION game.slot_admin_players(timestamptz, timestamptz, text, integer, integer) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- One person, game by game.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.slot_admin_player(p_player bigint, p_from timestamptz, p_to timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH plays AS (
        SELECT s.game_id, CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END AS bet, s.won + s.bonus_won + s.jackpot_won AS paid,
               s.jackpot_won AS popped, s.created_at AS at, s.free_spin AS free, s.bonus_multiplier IS NOT NULL AS bonus
          FROM game.slot_spin AS s
         WHERE s.player_id = p_player AND s.created_at >= p_from AND s.created_at < p_to
        UNION ALL
        SELECT s.game_id, s.total_bet, s.won, coalesce(t.popped, 0), s.stepped_at, false, false
          FROM game.cc30_slot_session AS s
          LEFT JOIN LATERAL (SELECT sum(st.jackpot_won + st.boost) AS popped
                               FROM game.cc30_slot_step AS st
                              WHERE st.session_id = s.id AND st.jackpot_tier IS NOT NULL) AS t ON true
         WHERE s.player_id = p_player AND s.opened_at >= p_from AND s.opened_at < p_to
    )
    SELECT jsonb_build_object(
        'player', (SELECT jsonb_build_object('id', p.id, 'username', p.username, 'displayName', p.display_name,
                                             'test', p.is_test_account OR coalesce(p.label = 6, false), 'bot', p.kind = 2)
                     FROM identity.player AS p WHERE p.id = p_player),
        'games', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gameId', x.game_id, 'plays', x.plays, 'bet', x.bet, 'paid', x.paid, 'best', x.best, 'pops', x.pops, 'popped', x.popped,
                       'free', x.free, 'bonus', x.bonus, 'lastAt', x.last_at) ORDER BY x.bet DESC, x.game_id)
              FROM (SELECT y.game_id, count(*) AS plays, sum(y.bet) AS bet, sum(y.paid) AS paid, max(y.paid) AS best,
                           count(*) FILTER (WHERE y.popped > 0) AS pops, sum(y.popped) AS popped, count(*) FILTER (WHERE y.free) AS free,
                           count(*) FILTER (WHERE y.bonus) AS bonus, max(y.at) AS last_at
                      FROM plays AS y GROUP BY y.game_id) AS x), '[]'::jsonb),
        'freeSpins', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gameId', f.game_id, 'stake', f.stake, 'remaining', f.remaining) ORDER BY f.game_id, f.stake)
              FROM game.slot_free_spin AS f WHERE f.player_id = p_player AND f.remaining > 0), '[]'::jsonb),
        'gambles', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', g.id, 'gameId', g.game_id, 'spinId', g.spin_id, 'base', g.base, 'credit', g.credit,
                                                'step', g.step, 'lastStepAt', g.last_step_at) ORDER BY g.id)
              FROM game.slot_gamble AS g WHERE g.player_id = p_player AND g.status = 2), '[]'::jsonb),
        'sessions', coalesce((
            SELECT jsonb_agg(jsonb_build_object('id', s.id, 'gameId', s.game_id, 'betLevel', s.bet_level, 'bet', s.total_bet, 'won', s.won,
                                                'version', s.version, 'nextCommand', s.next_command, 'steppedAt', s.stepped_at) ORDER BY s.id)
              FROM game.cc30_slot_session AS s WHERE s.player_id = p_player AND s.status = 1), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.slot_admin_player(bigint, timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.slot_admin_player(bigint, timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.slot_admin_player(bigint, timestamptz, timestamptz) OWNER TO admin_board_reader;
