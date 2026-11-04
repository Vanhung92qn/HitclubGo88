-- The mini slots' admin page (docs/THIET-KE-MINI-SLOT.md §8; approved 2026-11-01, Q8): statistics that keep the operator's
-- levers apart, a game's auto-lose, and an order for a player's next spin. Every function belongs to a NOLOGIN role of its
-- own (V104's result_setter writes, V140's admin_board_reader reads), and only backoffice_app may call them. Whether the
-- symbols of an order are symbols of the game is C#'s to say (Games.Slots, ISlotMachine.Accepts), before it calls here.
-- Live-safe: functions and grants; no table is rewritten.

-- ---------------------------------------------------------------------------------------------------
-- A game's auto-lose.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_slot_auto_lose(p_game_id smallint, p_bp integer, p_by text) RETURNS void
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.slot_lever (game_id, auto_lose_bp, changed_at, changed_by)
    VALUES (p_game_id, p_bp, clock_timestamp(), p_by)
    ON CONFLICT (game_id) DO UPDATE SET auto_lose_bp = EXCLUDED.auto_lose_bp, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by;
$$;

REVOKE ALL ON FUNCTION game.admin_set_slot_auto_lose(smallint, integer, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_slot_auto_lose(smallint, integer, text) TO backoffice_app;
GRANT SELECT, INSERT, UPDATE ON game.slot_lever TO result_setter;
ALTER FUNCTION game.admin_set_slot_auto_lose(smallint, integer, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- An order for a player's next spin: symbols to lay, or NULL to pop. One waits at a time: a new one replaces it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_order_slot_spin(p_game_id smallint, p_username text, p_symbols smallint[], p_by text) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    player bigint;
    placed bigint;
BEGIN
    SELECT p.id INTO player FROM identity.player AS p WHERE p.username = p_username;
    IF NOT FOUND THEN
        RETURN NULL;
    END IF;

    -- A spin that holds the waiting order is let finish: it applies it, and this one then waits for the next spin.
    UPDATE game.slot_force AS f SET status = 3 WHERE f.game_id = p_game_id AND f.player_id = player AND f.status = 1;
    -- Two orders at once: the later waits for the earlier at the index, and takes its place.
    INSERT INTO game.slot_force (game_id, player_id, symbols, created_by)
    VALUES (p_game_id, player, p_symbols, p_by)
    ON CONFLICT (game_id, player_id) WHERE status = 1
    DO UPDATE SET symbols = EXCLUDED.symbols, created_by = EXCLUDED.created_by, created_at = clock_timestamp()
    RETURNING id INTO placed;
    RETURN placed;
END
$$;

REVOKE ALL ON FUNCTION game.admin_order_slot_spin(smallint, text, smallint[], text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_slot_spin(smallint, text, smallint[], text) TO backoffice_app;
GRANT USAGE ON SCHEMA identity TO result_setter;
GRANT SELECT (id, username) ON identity.player TO result_setter;
GRANT SELECT (id, game_id, player_id, status, symbols, created_by, created_at) ON game.slot_force TO result_setter;
GRANT INSERT (game_id, player_id, symbols, created_by) ON game.slot_force TO result_setter;
GRANT UPDATE (status, symbols, created_by, created_at) ON game.slot_force TO result_setter;
ALTER FUNCTION game.admin_order_slot_spin(smallint, text, smallint[], text) OWNER TO result_setter;

CREATE FUNCTION game.admin_cancel_slot_orders(p_game_id smallint, p_username text) RETURNS integer
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH cancelled AS (
        UPDATE game.slot_force AS f SET status = 3
          FROM identity.player AS p
         WHERE p.username = p_username AND f.player_id = p.id AND f.game_id = p_game_id AND f.status = 1
        RETURNING f.id
    )
    SELECT count(*)::integer FROM cancelled;
$$;

REVOKE ALL ON FUNCTION game.admin_cancel_slot_orders(smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_cancel_slot_orders(smallint, text) TO backoffice_app;
ALTER FUNCTION game.admin_cancel_slot_orders(smallint, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- The board: a game over a span, its spins told apart by where their symbols came from: the drawn ones are the game's own RTP.
-- A span by its instants: business days are C#'s to compute (BusinessCalendar, CLAUDE.md rule 14).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_slot_board(p_game_id smallint, p_from timestamptz, p_until timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH spins AS (
        SELECT s.* FROM game.slot_spin AS s
         WHERE s.game_id = p_game_id AND s.created_at >= p_from AND s.created_at < p_until
    )
    SELECT jsonb_build_object(
        'open', coalesce((SELECT sw.open FROM game.game_switch AS sw WHERE sw.game_id = p_game_id), false),
        'autoLoseBp', coalesce((SELECT l.auto_lose_bp FROM game.slot_lever AS l WHERE l.game_id = p_game_id), 0),
        'pools', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'stake', p.stake,
                       'seed', p.seed,
                       'contributionBp', p.contribution_bp,
                       'amount', greatest(coalesce(a.balance, 0), p.seed)) ORDER BY p.stake)
              FROM game.slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
             WHERE p.game_id = p_game_id), '[]'::jsonb),
        'bySource', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'source', x.outcome_from,
                       'spins', x.spins,
                       'bet', x.bet,
                       'won', x.won,
                       'jackpotWon', x.jackpot_won,
                       'pops', x.pops,
                       'contributed', x.contributed,
                       'toppedUp', x.topped_up) ORDER BY x.outcome_from)
              FROM (SELECT s.outcome_from, count(*) AS spins, sum(s.total_bet) AS bet, sum(s.won) AS won, sum(s.jackpot_won) AS jackpot_won,
                           count(*) FILTER (WHERE s.jackpot_won > 0) AS pops, sum(s.contribution) AS contributed, sum(s.top_up) AS topped_up
                      FROM spins AS s GROUP BY s.outcome_from) AS x), '[]'::jsonb),
        'recent', coalesce((
            SELECT jsonb_agg(r.line ORDER BY r.id DESC)
              FROM (SELECT s.id,
                           jsonb_build_object('id', s.id, 'username', p.username, 'stake', s.stake, 'bet', s.total_bet, 'symbols', s.symbols,
                                              'won', s.won, 'jackpotWon', s.jackpot_won, 'source', s.outcome_from, 'at', s.created_at) AS line
                      FROM spins AS s
                      JOIN identity.player AS p ON p.id = s.player_id
                     ORDER BY s.id DESC
                     LIMIT 30) AS r), '[]'::jsonb),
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

REVOKE ALL ON FUNCTION game.admin_slot_board(smallint, timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_slot_board(smallint, timestamptz, timestamptz) TO backoffice_app;
GRANT SELECT ON game.slot_pool, game.slot_lever, game.slot_force TO admin_board_reader;
GRANT SELECT (kind, owner_id, balance) ON ledger.account TO admin_board_reader;
GRANT SELECT (id, username) ON identity.player TO admin_board_reader;
GRANT SELECT (game_id, open) ON game.game_switch TO admin_board_reader;
ALTER FUNCTION game.admin_slot_board(smallint, timestamptz, timestamptz) OWNER TO admin_board_reader;
