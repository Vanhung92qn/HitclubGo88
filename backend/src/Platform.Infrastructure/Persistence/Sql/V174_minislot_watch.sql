-- V174: the mini slots' admin page as the owner asked for it (2026-11-05): "admin đừng rối quá ... theo dõi được người chơi, nên
-- muốn ai đang chơi đang quay ăn thua sao phải hiển thị, rồi tổng trò đó lãi lỗ trong ngày tuần tháng". Three readers, owned by
-- admin_board_reader as the board is (V172), run by backoffice_app:
--   * game.admin_slot_games: each mini slot as its tile shows it — open, bots, auto-lose, its jackpots.
--   * game.admin_slot_live: who is spinning now — the people (never a bot) with a spin since a moment, their business day so far
--     in that game, their last spins.
--   * game.admin_slot_period: a span of business days — the people's spins, bets, what they were paid and what the house kept,
--     day by day and game by game, and who won and who lost the most. A day already rolled up (report.horizon,
--     docs/THIET-KE-P7B.md §6.3) is read from report.player_day, which keeps a spin's net but not its bet; its raw rows, deleted
--     or not yet, are never read.
-- "The house kept" is the bets less what the spins paid, the jackpot's pops included: what the people lost, less what they won.
-- Days and instants are C#'s (BusinessCalendar, rule 14): SQL never converts a time zone.
-- Live-safe: functions and grants only; nothing a spin reads or writes is altered or locked.

-- ---------------------------------------------------------------------------------------------------
-- Each mini slot as its tile shows it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_slot_games() RETURNS jsonb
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
               'jackpots', (SELECT jsonb_agg(jsonb_build_object('stake', p.stake, 'seed', p.seed, 'amount', greatest(coalesce(a.balance, 0), p.seed))
                                             ORDER BY p.stake)
                              FROM game.slot_pool AS p
                              LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
                             WHERE p.game_id = g.game_id)) ORDER BY g.game_id), '[]'::jsonb)
      FROM (SELECT DISTINCT p.game_id FROM game.slot_pool AS p) AS g
$$;

REVOKE ALL ON FUNCTION game.admin_slot_games() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_slot_games() TO backoffice_app;
ALTER FUNCTION game.admin_slot_games() OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- Who is spinning now: each person with a spin of a game since p_active_since, newest first, with what they have bet and been paid
-- in it since p_day_from (the business day's start) and their last twenty spins of the day. NULL for every mini slot. Bots are
-- only counted: some 6,700 of their spins a day would hide the people's.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_slot_live(p_game_id smallint, p_day_from timestamptz, p_active_since timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH today AS (
        SELECT s.id, s.game_id, s.player_id, s.stake, s.total_bet, s.symbols, s.won, s.jackpot_won, s.outcome_from, s.created_at,
               (p.kind = 2) AS bot
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.created_at >= p_day_from
           AND (p_game_id IS NULL OR s.game_id = p_game_id)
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
                       'bet', d.bet,
                       'paid', d.paid,
                       'net', d.paid - d.bet,
                       'lastAt', a.last_at,
                       'recent', r.spins) ORDER BY a.last_at DESC, a.player_id)
              FROM active AS a
              JOIN identity.player AS p ON p.id = a.player_id
             CROSS JOIN LATERAL (SELECT count(*) AS spins, sum(t.total_bet) AS bet, sum(t.won + t.jackpot_won) AS paid
                                   FROM today AS t
                                  WHERE t.player_id = a.player_id AND t.game_id = a.game_id) AS d
             CROSS JOIN LATERAL (SELECT jsonb_agg(jsonb_build_object('id', x.id, 'stake', x.stake, 'bet', x.total_bet, 'symbols', x.symbols,
                                                                     'won', x.won, 'jackpotWon', x.jackpot_won, 'source', x.outcome_from,
                                                                     'at', x.created_at) ORDER BY x.id DESC) AS spins
                                   FROM (SELECT t.* FROM today AS t
                                          WHERE t.player_id = a.player_id AND t.game_id = a.game_id
                                          ORDER BY t.id DESC
                                          LIMIT 20) AS x) AS r), '[]'::jsonb))
$$;

REVOKE ALL ON FUNCTION game.admin_slot_live(smallint, timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_slot_live(smallint, timestamptz, timestamptz) TO backoffice_app;
ALTER FUNCTION game.admin_slot_live(smallint, timestamptz, timestamptz) OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- A span of business days, each given by C# as its date and its instants [since, until): the people's spins (never a bot's)
-- day by day, game by game, in all, and each person (the 300 who spun the most), with the games they played and their last spin.
-- NULL for every mini slot. A day rolled up has its spins and its nets, and no bets ("bet" and "paid" are null for it, "rolled"
-- true; a person's "bet" and "paid" count only the days not rolled up, their "lastAt" only a raw spin).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_slot_period(p_game_id smallint, p_days date[], p_since timestamptz[], p_until timestamptz[]) RETURNS jsonb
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
        SELECT b.day, s.game_id, s.player_id, count(*) AS spins, sum(s.total_bet) AS bet, sum(s.won + s.jackpot_won) AS paid,
               max(s.created_at) AS last_at
          FROM bounds AS b
         CROSS JOIN horizon AS h
          JOIN game.slot_spin AS s ON s.created_at >= b.since AND s.created_at < b.until AND s.created_at >= h.rolled_up_until
          JOIN games AS g ON g.game_id = s.game_id
          JOIN identity.player AS p ON p.id = s.player_id AND p.kind <> 2
         GROUP BY b.day, s.game_id, s.player_id
    ),
    -- What is rolled up: a mini slot's position nets its player's account (report.round_positions, V171): its "lost" is what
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

REVOKE ALL ON FUNCTION game.admin_slot_period(smallint, date[], timestamptz[], timestamptz[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_slot_period(smallint, date[], timestamptz[], timestamptz[]) TO backoffice_app;
ALTER FUNCTION game.admin_slot_period(smallint, date[], timestamptz[], timestamptz[]) OWNER TO admin_board_reader;
