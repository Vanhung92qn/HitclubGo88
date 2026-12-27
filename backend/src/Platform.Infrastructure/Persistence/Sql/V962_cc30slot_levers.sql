-- ---------------------------------------------------------------------------------------------------
-- V962 - the cc30 slot family's levers in ONE read (chat 35, package 2).
--
-- The family's admin page and the Auto thua page both need the same little thing for every version the server runs: whether the
-- game is open, and what its auto-lose stands at. game.admin_cc30_slot_board tells it too, but it builds a whole board for ONE game
-- (pools, days, players, orders, the last sessions) - too much to ask once a game for a list of thirteen.
--
-- backoffice_app may not read game.cc30_slot_lever or game.game_switch itself (V282: it only EXECUTEs the family's four functions),
-- so this is one more SECURITY DEFINER function owned by admin_board_reader, reading the columns V282 granted it. It is a read: it
-- writes nothing, and it names no player.
--
-- The gids come from the caller (Games.Slots.Cc30.Cc30Slots.All): the family's versions live in C#, never in a table here.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_cc30_slot_levers(p_game_ids smallint[]) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'gameId', g.game_id,
               'open', coalesce(sw.open, false),
               'autoLoseBp', coalesce(l.auto_lose_bp, 0),
               'waitingOrders', coalesce(o.waiting, 0),
               'pool', coalesce(p.held, 0)) ORDER BY g.game_id), '[]'::jsonb)
      FROM unnest(p_game_ids) AS g(game_id)
      LEFT JOIN game.game_switch AS sw ON sw.game_id = g.game_id
      LEFT JOIN game.cc30_slot_lever AS l ON l.game_id = g.game_id
      LEFT JOIN LATERAL (SELECT count(*)::integer AS waiting
                           FROM game.cc30_slot_force AS f
                          WHERE f.game_id = g.game_id AND f.status = 1) AS o ON true
      LEFT JOIN LATERAL (SELECT sum(greatest(coalesce(a.balance, 0), q.seed))::bigint AS held
                           FROM game.cc30_slot_pool AS q
                           LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = q.id
                          WHERE q.game_id = g.game_id) AS p ON true;
$$;

REVOKE ALL ON FUNCTION game.admin_cc30_slot_levers(smallint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_cc30_slot_levers(smallint[]) TO backoffice_app;
ALTER FUNCTION game.admin_cc30_slot_levers(smallint[]) OWNER TO admin_board_reader;
