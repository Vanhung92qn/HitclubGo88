-- Tài Xỉu MD5's chỉnh cầu page (ticket 07, package 4; the owner, 2026-12-26): the round's md5 is what the page shows, and once the round
-- has closed the string it was made from, as the players see it on their result (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3). V971.
-- The page's board, day and rounds are V970's, which take the game's id; game.taixiu_md5_admin (V770) is unchanged.
--
--   * game.taixiu_md5_closed — the key of the rounds that have CLOSED (status 2 or 3, as TaiXiuMd5RoundStore.ReadRevealAsync), and of no
--     other. admin_board_reader is granted this view and not the key's column: no function of its can read the key of a round still taking
--     bets, whatever it asks.
--   * game.taixiu_md5_admin_strings(game, sids) — for each of those sessions its md5, and its key once closed; an object by session.
--   * game.taixiu_md5_admin_guests(game) — what the virtual table shows, as a game host last told it (V975's game.virtual_table_shown), and
--     of which session: the game's crowd is that table alone, with no bet and no row (§13), so V970's split of the sides has none of it.
--     Null without a row. Shown, never money.
--
-- Never the dice drawn at the open: game.round has the ones shown, from the close on, and the string is built from those (Md5Reveal).
--
-- Live-safe: a view, a function and grants; no table altered, no lock a running round waits on.

CREATE VIEW game.taixiu_md5_closed
    WITH (security_barrier = true)
AS
    SELECT c.round_id, c.key
      FROM game.taixiu_md5_round AS c
      JOIN game.round AS r ON r.id = c.round_id
     WHERE r.status IN (2, 3);

CREATE FUNCTION game.taixiu_md5_admin_strings(p_game_id smallint, p_sids bigint[])
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_object_agg(c.sid::text, jsonb_build_object('md5', c.md5, 'key', k.key)), '{}'::jsonb)
      FROM game.taixiu_md5_round AS c
      LEFT JOIN game.taixiu_md5_closed AS k ON k.round_id = c.round_id
     WHERE c.game_id = p_game_id AND c.sid = ANY (p_sids)
$$;

CREATE FUNCTION game.taixiu_md5_admin_guests(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object('sid', r.sid, 'gates', v.gates)
      FROM game.virtual_table_shown AS v
      JOIN game.round AS r ON r.id = v.round_id AND r.game_id = v.game_id
     WHERE v.game_id = p_game_id AND v.room = ''
$$;

REVOKE ALL ON game.taixiu_md5_closed FROM PUBLIC;
REVOKE ALL ON FUNCTION game.taixiu_md5_admin_strings(smallint, bigint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.taixiu_md5_admin_strings(smallint, bigint[]) TO backoffice_app;
REVOKE ALL ON FUNCTION game.taixiu_md5_admin_guests(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.taixiu_md5_admin_guests(smallint) TO backoffice_app;

-- V582 and V770 grant the commitment's columns to the same role; repeated so that this file stands alone.
GRANT SELECT (round_id, game_id, sid, md5) ON game.taixiu_md5_round TO admin_board_reader;
GRANT SELECT ON game.taixiu_md5_closed TO admin_board_reader;
ALTER FUNCTION game.taixiu_md5_admin_strings(smallint, bigint[]) OWNER TO admin_board_reader;
ALTER FUNCTION game.taixiu_md5_admin_guests(smallint) OWNER TO admin_board_reader;
