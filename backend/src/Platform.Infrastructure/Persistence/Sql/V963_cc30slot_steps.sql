-- ---------------------------------------------------------------------------------------------------
-- V963 - the steps of a few cc30 sessions, so the family's admin page can draw their grids (chat 35, package 3).
--
-- game.admin_cc30_slot_board (V282) lists a game's last sessions, but a session's line carries no grid: the cells live in
-- game.cc30_slot_step.shown, the version's own JSON. The page never reads that JSON - C# does (ICc30Slot.ReadGrid), and sends the
-- browser numbers alone. game.slot_admin_session (V471) already returns one session whole; this returns the steps of SEVERAL, and
-- nothing else, so the page can draw thirty grids in one read.
--
-- The read is bounded, both ways: at most the first thirty ids of p_session_ids, at most sixteen steps of a session (a Witcher
-- session runs to ten: the paid spin and eight free spins). Asking for more is not an error - it reads that much and no more.
--
-- Like V471 it hides from an OPEN session what the player has not seen yet (game.slot_admin_seen cuts After, Winner, Reveals),
-- so a page cannot read ahead of a player mid-session. It is a read: it writes nothing.
--
-- backoffice_app may not read game.cc30_slot_step itself (V282), so this is one more SECURITY DEFINER function owned by
-- admin_board_reader, over the columns V281, V282 and V470 granted it.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_cc30_slot_steps(p_game_id smallint, p_session_ids bigint[], p_steps integer) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object('id', s.id, 'steps', coalesce(t.steps, '[]'::jsonb)) ORDER BY s.id DESC), '[]'::jsonb)
      FROM game.cc30_slot_session AS s
      LEFT JOIN LATERAL (
          SELECT jsonb_agg(jsonb_build_object(
                     'version', k.version, 'command', k.command, 'won', k.won,
                     'jackpotTier', k.jackpot_tier, 'jackpotWon', k.jackpot_won + k.boost,
                     'shown', CASE WHEN s.status = 1 THEN game.slot_admin_seen(k.shown) ELSE k.shown END) ORDER BY k.version) AS steps
            FROM (SELECT p.version, p.command, p.won, p.jackpot_tier, p.jackpot_won, p.boost, p.shown
                    FROM game.cc30_slot_step AS p
                   WHERE p.session_id = s.id
                   ORDER BY p.version
                   LIMIT least(greatest(coalesce(p_steps, 1), 1), 16)) AS k) AS t ON true
     WHERE s.game_id = p_game_id
       AND s.id = ANY (p_session_ids[1:30]);
$$;

REVOKE ALL ON FUNCTION game.admin_cc30_slot_steps(smallint, bigint[], integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_cc30_slot_steps(smallint, bigint[], integer) TO backoffice_app;
ALTER FUNCTION game.admin_cc30_slot_steps(smallint, bigint[], integer) OWNER TO admin_board_reader;
