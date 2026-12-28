-- V1057 (stamp 20261229062000): the cc30 slot panel keeps a version's GAMBLE out of its machine's return (chat 46 of batch 4, the
-- lead 2026-12-27). V1055 gave the family a gamble round: a round is a game.cc30_slot_session of its own, staked at what the player
-- put up and paid twice that or nothing, and its one step carries command 6 (Games.Slots.Cc30.PlayCommand.GambleSpin). Those rounds
-- pay back every coin they take -- half the hands win and a win keeps twice the stake -- so counting them with the spins pulls the
-- panel's "Trả lại (RTP)" towards 100 % and hides what the machine itself gives back.
--
-- So game.admin_cc30_slot_board (V282) now reads the period TWICE: the spins alone feed bySource, days and players, which is what the
-- return is read off, and the rounds feed one new block of their own.
--
--   * gamble: {rounds, bet, won} over the period -- nothing for a version with no gamble, where no step ever carries command 6.
--   * recent: every session of the period still, each line now saying whether it is a round (gamble), so the page can name it.
--
-- A version without a gamble reads exactly as before: the gambles CTE is empty, so spins is sessions and the block is three zeroes.
-- No money moves here, no new table, no new column: one function replaced, its owner, its grants and its search_path put back as
-- V282 set them.

CREATE OR REPLACE FUNCTION game.admin_cc30_slot_board(
    p_game_id smallint, p_from timestamptz, p_until timestamptz, p_active_since timestamptz,
    p_days date[], p_since timestamptz[], p_until_days timestamptz[]) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH sessions AS (
        SELECT s.id, s.player_id, s.bet_level, s.extra_level, s.total_bet, s.status, s.won, s.outcome_from, s.opened_at, s.stepped_at
          FROM game.cc30_slot_session AS s
         WHERE s.game_id = p_game_id AND s.opened_at >= p_from AND s.opened_at < p_until
    ), gambles AS (
        SELECT t.session_id
          FROM game.cc30_slot_step AS t
          JOIN sessions AS s ON s.id = t.session_id
         WHERE t.command = 6
         GROUP BY t.session_id
    ), spins AS (
        SELECT s.*
          FROM sessions AS s
         WHERE NOT EXISTS (SELECT 1 FROM gambles AS g WHERE g.session_id = s.id)
    ), pops AS (
        SELECT t.session_id, count(*) AS pops, sum(t.jackpot_won + t.boost) AS jackpot_won
          FROM game.cc30_slot_step AS t
          JOIN sessions AS s ON s.id = t.session_id
         WHERE t.jackpot_tier IS NOT NULL
         GROUP BY t.session_id
    )
    SELECT jsonb_build_object(
        'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = p_game_id), false),
        'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.cc30_slot_lever AS l WHERE l.game_id = p_game_id), 0),
        'pools', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'betLevel', p.bet_level,
                       'tier', p.tier,
                       'seed', p.seed,
                       'contributionBp', p.contribution_bp,
                       'amount', greatest(coalesce(a.balance, 0), p.seed)) ORDER BY p.bet_level, p.tier)
              FROM game.cc30_slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
             WHERE p.game_id = p_game_id), '[]'::jsonb),
        'gamble', (
            SELECT jsonb_build_object(
                       'rounds', count(*),
                       'bet', coalesce(sum(s.total_bet), 0),
                       'won', coalesce(sum(s.won), 0))
              FROM sessions AS s
              JOIN gambles AS g ON g.session_id = s.id),
        'bySource', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'source', x.outcome_from,
                       'sessions', x.sessions,
                       'bet', x.bet,
                       'won', x.won,
                       'pops', x.pops,
                       'jackpotWon', x.jackpot_won) ORDER BY x.outcome_from)
              FROM (SELECT s.outcome_from, count(*) AS sessions, sum(s.total_bet) AS bet, sum(s.won) AS won,
                           coalesce(sum(p.pops), 0) AS pops, coalesce(sum(p.jackpot_won), 0) AS jackpot_won
                      FROM spins AS s
                      LEFT JOIN pops AS p ON p.session_id = s.id
                     GROUP BY s.outcome_from) AS x), '[]'::jsonb),
        'days', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'day', d.day,
                       'sessions', coalesce(x.sessions, 0),
                       'players', coalesce(x.players, 0),
                       'bet', coalesce(x.bet, 0),
                       'won', coalesce(x.won, 0)) ORDER BY d.day), '[]'::jsonb)
              FROM unnest(p_days, p_since, p_until_days) AS d(day, since, until)
              LEFT JOIN LATERAL (SELECT count(*) AS sessions, count(DISTINCT s.player_id) AS players, sum(s.total_bet) AS bet, sum(s.won) AS won
                                   FROM spins AS s
                                  WHERE s.opened_at >= d.since AND s.opened_at < d.until) AS x ON true),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'username', p.username,
                       'sessions', x.sessions,
                       'bet', x.bet,
                       'won', x.won,
                       'lastAt', x.last_at) ORDER BY x.sessions DESC, p.username)
              FROM (SELECT s.player_id, count(*) AS sessions, sum(s.total_bet) AS bet, sum(s.won) AS won, max(s.stepped_at) AS last_at
                      FROM spins AS s
                     GROUP BY s.player_id
                     ORDER BY count(*) DESC, s.player_id
                     LIMIT 200) AS x
              JOIN identity.player AS p ON p.id = x.player_id), '[]'::jsonb),
        'live', coalesce((
            SELECT jsonb_agg(jsonb_build_object('username', p.username, 'lastAt', x.last_at, 'waiting', x.waiting) ORDER BY x.last_at DESC)
              FROM (SELECT s.player_id, max(s.stepped_at) AS last_at, bool_or(s.status = 1) AS waiting
                      FROM game.cc30_slot_session AS s
                     WHERE s.game_id = p_game_id AND s.stepped_at >= p_active_since
                     GROUP BY s.player_id) AS x
              JOIN identity.player AS p ON p.id = x.player_id), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(o.line ORDER BY o.id DESC)
              FROM (SELECT f.id, jsonb_build_object(
                               'id', f.id,
                               'username', p.username,
                               'kind', f.kind,
                               'tier', f.tier,
                               'status', f.status,
                               'createdBy', f.created_by,
                               'createdAt', f.created_at,
                               'appliedAt', f.applied_at,
                               'appliedSessionId', f.applied_session_id) AS line
                      FROM game.cc30_slot_force AS f
                      JOIN identity.player AS p ON p.id = f.player_id
                     WHERE f.game_id = p_game_id
                     ORDER BY f.id DESC
                     LIMIT 30) AS o), '[]'::jsonb),
        'recent', coalesce((
            SELECT jsonb_agg(r.line ORDER BY r.id DESC)
              FROM (SELECT s.id, jsonb_build_object(
                               'id', s.id,
                               'username', p.username,
                               'betLevel', s.bet_level,
                               'extraLevel', s.extra_level,
                               'bet', s.total_bet,
                               'won', s.won,
                               'source', s.outcome_from,
                               'finished', s.status = 2,
                               'pops', coalesce(x.pops, 0),
                               'gamble', g.session_id IS NOT NULL,
                               'at', s.opened_at) AS line
                      FROM sessions AS s
                      JOIN identity.player AS p ON p.id = s.player_id
                      LEFT JOIN pops AS x ON x.session_id = s.id
                      LEFT JOIN gambles AS g ON g.session_id = s.id
                     ORDER BY s.id DESC
                     LIMIT 30) AS r), '[]'::jsonb));
$$;

-- ---------------------------------------------------------------------------------------------------
-- Owner and grants, as V282 set them: CREATE OR REPLACE keeps both, and naming them again makes this file say so.
-- ---------------------------------------------------------------------------------------------------

ALTER FUNCTION game.admin_cc30_slot_board(smallint, timestamptz, timestamptz, timestamptz, date[], timestamptz[], timestamptz[]) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.admin_cc30_slot_board(smallint, timestamptz, timestamptz, timestamptz, date[], timestamptz[], timestamptz[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_cc30_slot_board(smallint, timestamptz, timestamptz, timestamptz, date[], timestamptz[], timestamptz[]) TO backoffice_app;
