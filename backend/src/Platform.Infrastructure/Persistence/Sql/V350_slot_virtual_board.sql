-- V350 (stamp 20261108200000): the slots' virtual boards (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1, VH3; owner 2026-11-08 "duyệt theo đề xuất"):
--   * game.slot_virtual_board: a game's switch for the virtual pops and big wins its jackpot history and its top show beside the
--     real ones. Display only: the lines are a pure function of the game's pools, the crowd's names and the business day
--     (SlotVirtualBoard), never a row. Written by the admin host only (result_setter), read by the API (platform_app) and the admin
--     board (admin_board_reader). Every slot game's switch starts ON: the owner asked to see them.
--   * game.admin_set_slot_virtual_board: the switch's setter, result_setter's, as the bots' is (V173).
--   * game.admin_slot_virtual_board: the switch as the admin page reads it beside its board, admin_board_reader's.
-- Live-safe: a new table, its rows, a function and grants; nothing a spin reads or holds is touched.

CREATE TABLE game.slot_virtual_board (
    game_id         smallint    PRIMARY KEY,
    enabled         boolean     NOT NULL,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text        NOT NULL
);

INSERT INTO game.slot_virtual_board (game_id, enabled, changed_by)
SELECT DISTINCT p.game_id, true, 'V350'
  FROM game.slot_pool AS p;

GRANT SELECT ON game.slot_virtual_board TO platform_app;
GRANT SELECT ON game.slot_virtual_board TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- A game's virtual board, on or off. Null for a game that is no slot: nothing is written.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_slot_virtual_board(p_game_id smallint, p_enabled boolean, p_by text) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.slot_virtual_board (game_id, enabled, changed_at, changed_by)
    SELECT p_game_id, p_enabled, clock_timestamp(), p_by
     WHERE EXISTS (SELECT 1 FROM game.slot_pool AS p WHERE p.game_id = p_game_id)
    ON CONFLICT (game_id) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by
    RETURNING true;
$$;

REVOKE ALL ON FUNCTION game.admin_set_slot_virtual_board(smallint, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_slot_virtual_board(smallint, boolean, text) TO backoffice_app;
GRANT SELECT, INSERT, UPDATE ON game.slot_virtual_board TO result_setter;
ALTER FUNCTION game.admin_set_slot_virtual_board(smallint, boolean, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- A game's virtual board as the admin page reads it: off for a game without a row.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_slot_virtual_board(p_game_id smallint) RETURNS boolean
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce((SELECT v.enabled FROM game.slot_virtual_board AS v WHERE v.game_id = p_game_id), false);
$$;

REVOKE ALL ON FUNCTION game.admin_slot_virtual_board(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_slot_virtual_board(smallint) TO backoffice_app;
ALTER FUNCTION game.admin_slot_virtual_board(smallint) OWNER TO admin_board_reader;
