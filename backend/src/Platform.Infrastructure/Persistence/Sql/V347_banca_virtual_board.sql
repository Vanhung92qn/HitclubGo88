-- V347 (stamp 20261111140000): Bắn Cá's virtual pops (docs/THIET-KE-BAN-CA.md §12.3; owner 2026-11-11: "xếp hạng ảo", about one or
-- two a day each jackpot, in the jackpot history only — no notice):
--   * game.banca_virtual_board: a jackpot room's switch for the virtual pops its jackpot history shows beside the real ones. Display
--     only: the pops are a pure function of the room's seed and levels, the crowd's names and the business day
--     (Games.BanCa.VirtualPops), never a row. Written by the admin host only (result_setter), read by the game hosts (platform_app)
--     and the admin board (admin_board_reader). Both rooms start ON: the owner asked to see them.
--   * game.admin_set_banca_virtual_board: the switch's setter, result_setter's, as the slots' is (V350).
--   * game.admin_banca_virtual_board: the switches as the admin page reads them beside its board, admin_board_reader's.
-- Live-safe: a new table, its rows, functions and grants; nothing a shot reads or holds is touched.

CREATE TABLE game.banca_virtual_board (
    room_kind       smallint    PRIMARY KEY REFERENCES game.banca_jackpot (room_kind),
    enabled         boolean     NOT NULL,
    changed_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text        NOT NULL
);

INSERT INTO game.banca_virtual_board (room_kind, enabled, changed_by)
SELECT j.room_kind, true, 'V347'
  FROM game.banca_jackpot AS j;

GRANT SELECT ON game.banca_virtual_board TO platform_app;
GRANT SELECT ON game.banca_virtual_board TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- A jackpot room's virtual pops, on or off. Null for a room without a jackpot: nothing is written.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_banca_virtual_board(p_room smallint, p_enabled boolean, p_by text) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.banca_virtual_board (room_kind, enabled, changed_at, changed_by)
    SELECT p_room, p_enabled, clock_timestamp(), p_by
     WHERE EXISTS (SELECT 1 FROM game.banca_jackpot AS j WHERE j.room_kind = p_room)
    ON CONFLICT (room_kind) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by
    RETURNING true;
$$;

REVOKE ALL ON FUNCTION game.admin_set_banca_virtual_board(smallint, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_banca_virtual_board(smallint, boolean, text) TO backoffice_app;
GRANT SELECT (room_kind) ON game.banca_jackpot TO result_setter;
GRANT SELECT, INSERT, UPDATE ON game.banca_virtual_board TO result_setter;
ALTER FUNCTION game.admin_set_banca_virtual_board(smallint, boolean, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- The rooms' virtual pops switches as the admin page reads them: [{room, enabled, changedAt, changedBy}], by room.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_banca_virtual_board() RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'room', v.room_kind,
               'enabled', v.enabled,
               'changedAt', v.changed_at,
               'changedBy', v.changed_by) ORDER BY v.room_kind), '[]'::jsonb)
      FROM game.banca_virtual_board AS v;
$$;

REVOKE ALL ON FUNCTION game.admin_banca_virtual_board() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_banca_virtual_board() TO backoffice_app;
ALTER FUNCTION game.admin_banca_virtual_board() OWNER TO admin_board_reader;
