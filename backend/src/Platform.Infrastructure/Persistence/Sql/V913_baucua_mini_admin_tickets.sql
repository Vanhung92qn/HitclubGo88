-- Bầu Cua Mini's lucky numbers on the chỉnh-cầu page (4012, docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6, §9; ticket 22).
--
-- The board the page reads is V982's, one document for every version of the family (game.baucua_admin_table,
-- game.baucua_admin_round). Mini alone draws a six-digit lucky number with each round (game.baucua_round.jp_ticket, V910) and
-- the players' "kết quả gần đây" popup prints it, so the operator must see the same number — above all before asking a pop,
-- whose paid block is the one ending at it. Rather than replace two long functions to add one column to each, this is a
-- function of its own: the page's reader asks it for the rounds the board named, and the host merges the numbers in
-- (BauCuaResultAdmin). A version that draws no number answers {} and the page shows none.
--
-- Live: one new function. No table, no column, no lock on anything the games write.

CREATE FUNCTION game.baucua_admin_tickets(p_game_id smallint, p_gns bigint[])
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_object_agg(r.gn::text, r.jp_ticket), '{}'::jsonb)
      FROM game.baucua_round AS r
     WHERE r.game_id = p_game_id AND r.gn = ANY (p_gns) AND r.jp_ticket IS NOT NULL;
$$;

REVOKE ALL ON FUNCTION game.baucua_admin_tickets(smallint, bigint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.baucua_admin_tickets(smallint, bigint[]) TO backoffice_app;
ALTER FUNCTION game.baucua_admin_tickets(smallint, bigint[]) OWNER TO admin_board_reader;
