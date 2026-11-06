-- V282: the cc30 slot family on the mini slots' admin page (docs/THIET-KE-SLOT-CC30.md §9, Q6 approved 2026-11-06): a game's
-- auto-lose, an order for a player's next paid spin, and one board a game for its panel - who plays now, what the house kept by
-- business day and by where outcomes came from, the players of a span, the 28 pools, the orders, the last sessions. Every function
-- belongs to a NOLOGIN role of its own (V104's result_setter writes, V140's admin_board_reader reads), and only backoffice_app may
-- call them. Whether an order's kind and tier are a version's to lay is C#'s to say (ICc30Slot.Fits, Cc30SlotAdmin) before it calls
-- here. No function here reads a session's state: what is still to come (a pick's winner and reveals) stays the game's (V281).
-- Days and instants are C#'s (BusinessCalendar, CLAUDE.md rule 14): SQL never converts a time zone.
-- Live-safe: functions and grants; no table is rewritten.

-- ---------------------------------------------------------------------------------------------------
-- A game's auto-lose: parts of ten thousand of its paid spins drawn again until they open nothing (Cc30SlotSessionStore).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_cc30_slot_auto_lose(p_game_id smallint, p_bp integer, p_by text) RETURNS void
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.cc30_slot_lever (game_id, auto_lose_bp, changed_at, changed_by)
    VALUES (p_game_id, p_bp, clock_timestamp(), p_by)
    ON CONFLICT (game_id) DO UPDATE SET auto_lose_bp = EXCLUDED.auto_lose_bp, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by;
$$;

REVOKE ALL ON FUNCTION game.admin_set_cc30_slot_auto_lose(smallint, integer, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_cc30_slot_auto_lose(smallint, integer, text) TO backoffice_app;
GRANT SELECT, INSERT, UPDATE ON game.cc30_slot_lever TO result_setter;
ALTER FUNCTION game.admin_set_cc30_slot_auto_lose(smallint, integer, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- An order for a player's next paid spin: a kind of the version, a tier for a kind that names one. One waits at a time: a new one
-- replaces it. Never a bot's (Q5; as V175's for the mini slots): its name finds no player.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_order_cc30_slot_spin(p_game_id smallint, p_username text, p_kind smallint, p_tier smallint, p_by text) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    player bigint;
    placed bigint;
BEGIN
    SELECT p.id INTO player FROM identity.player AS p WHERE p.username = p_username AND p.kind <> 2;
    IF NOT FOUND THEN
        RETURN NULL;
    END IF;

    -- A spin that holds the waiting order (FOR UPDATE) is let finish: it applies it, and this one then waits for the next one.
    UPDATE game.cc30_slot_force AS f SET status = 3 WHERE f.game_id = p_game_id AND f.player_id = player AND f.status = 1;
    -- Two orders at once: the later waits for the earlier at the index, and takes its place.
    INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by)
    VALUES (p_game_id, player, p_kind, p_tier, p_by)
    ON CONFLICT (game_id, player_id) WHERE status = 1
    DO UPDATE SET kind = EXCLUDED.kind, tier = EXCLUDED.tier, created_by = EXCLUDED.created_by, created_at = clock_timestamp()
    RETURNING id INTO placed;
    RETURN placed;
END
$$;

REVOKE ALL ON FUNCTION game.admin_order_cc30_slot_spin(smallint, text, smallint, smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_cc30_slot_spin(smallint, text, smallint, smallint, text) TO backoffice_app;
GRANT USAGE ON SCHEMA identity TO result_setter;
GRANT SELECT (id, username, kind) ON identity.player TO result_setter;
GRANT SELECT (id, game_id, player_id, kind, tier, status, created_by, created_at) ON game.cc30_slot_force TO result_setter;
GRANT INSERT (game_id, player_id, kind, tier, created_by) ON game.cc30_slot_force TO result_setter;
GRANT UPDATE (status, kind, tier, created_by, created_at) ON game.cc30_slot_force TO result_setter;
ALTER FUNCTION game.admin_order_cc30_slot_spin(smallint, text, smallint, smallint, text) OWNER TO result_setter;

CREATE FUNCTION game.admin_cancel_cc30_slot_orders(p_game_id smallint, p_username text) RETURNS integer
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH cancelled AS (
        UPDATE game.cc30_slot_force AS f SET status = 3
          FROM identity.player AS p
         WHERE p.username = p_username AND f.player_id = p.id AND f.game_id = p_game_id AND f.status = 1
        RETURNING f.id
    )
    SELECT count(*)::integer FROM cancelled;
$$;

REVOKE ALL ON FUNCTION game.admin_cancel_cc30_slot_orders(smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_cancel_cc30_slot_orders(smallint, text) TO backoffice_app;
ALTER FUNCTION game.admin_cancel_cc30_slot_orders(smallint, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- A game's board over the span [p_from, p_until) of the sessions it opened: the page's four boxes (Q6) in one snapshot.
--   * open, autoLoseBp, pools: the switch, the lever, the 28 pools as the players see them.
--   * bySource: the sessions by where their paid spin came from (1 drawn, 2 an order, 3 the auto-lose): the drawn ones are the
--     game's own RTP.
--   * days: each business day of p_days, its instants [p_since[i], p_until_days[i]): sessions, players, bet, paid.
--   * players: who played the span, most sessions first (200 at the most).
--   * live: who stepped since p_active_since ("Đang chơi"), whether a session of theirs waits.
--   * orders: the last 30, those waiting with them; recent: the last 30 sessions of the span.
-- What a session paid (won) is everything it paid: its wins, the pools it popped, the boosts on them; the house kept bet - won.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_cc30_slot_board(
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
                      FROM sessions AS s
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
                                   FROM sessions AS s
                                  WHERE s.opened_at >= d.since AND s.opened_at < d.until) AS x ON true),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'username', p.username,
                       'sessions', x.sessions,
                       'bet', x.bet,
                       'won', x.won,
                       'lastAt', x.last_at) ORDER BY x.sessions DESC, p.username)
              FROM (SELECT s.player_id, count(*) AS sessions, sum(s.total_bet) AS bet, sum(s.won) AS won, max(s.stepped_at) AS last_at
                      FROM sessions AS s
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
                               'at', s.opened_at) AS line
                      FROM sessions AS s
                      JOIN identity.player AS p ON p.id = s.player_id
                      LEFT JOIN pops AS x ON x.session_id = s.id
                     ORDER BY s.id DESC
                     LIMIT 30) AS r), '[]'::jsonb));
$$;

REVOKE ALL ON FUNCTION game.admin_cc30_slot_board(smallint, timestamptz, timestamptz, timestamptz, date[], timestamptz[], timestamptz[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_cc30_slot_board(smallint, timestamptz, timestamptz, timestamptz, date[], timestamptz[], timestamptz[]) TO backoffice_app;
-- What the board reads of the family, column by column; V281 granted the session's money and the steps' pops already. Never state.
GRANT SELECT (bet_level, extra_level, outcome_from, opened_at, stepped_at) ON game.cc30_slot_session TO admin_board_reader;
GRANT SELECT (jackpot_tier) ON game.cc30_slot_step TO admin_board_reader;
GRANT SELECT (id, game_id, bet_level, tier, seed, contribution_bp) ON game.cc30_slot_pool TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_bp) ON game.cc30_slot_lever TO admin_board_reader;
GRANT SELECT (id, game_id, player_id, kind, tier, status, created_by, created_at, applied_at, applied_session_id) ON game.cc30_slot_force TO admin_board_reader;
ALTER FUNCTION game.admin_cc30_slot_board(smallint, timestamptz, timestamptz, timestamptz, date[], timestamptz[], timestamptz[]) OWNER TO admin_board_reader;
