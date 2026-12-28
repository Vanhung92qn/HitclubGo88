-- V1129: the virtual jackpot history of the cc30 slots that have a jackpot, on (the owner, 2026-12-26: a game's jackpot history shows pops of
-- virtual people beside the real ones; docs/HOP-DONG-SLOT-CC30.md §13, docs/THIET-KE-SLOT-LON.md §19). Their popup showed real pops alone, and
-- there had been none: an empty page. 633 and 635 have no jackpot and no such popup, so no row.
--   * game.slot_virtual_board: the thirteen games' switches, on. A row set before this migration stays as it was set.
--   * game.admin_set_slot_virtual_board (V350): takes a game of the family too - one with a pool in game.cc30_slot_pool -, which result_setter
--     may now look for. Its owner, its grants and what it writes are V350's.
-- Display only: the pops are in the answer of the popup and nowhere else; no row, no jackpot, no money.
-- Live-safe: thirteen rows at most, a function replaced, a grant.
INSERT INTO game.slot_virtual_board (game_id, enabled, changed_by)
VALUES (620, true, 'V1129'), (621, true, 'V1129'), (622, true, 'V1129'), (623, true, 'V1129'), (624, true, 'V1129'), (625, true, 'V1129'),
       (627, true, 'V1129'), (628, true, 'V1129'), (629, true, 'V1129'), (630, true, 'V1129'), (631, true, 'V1129'), (632, true, 'V1129'),
       (634, true, 'V1129')
ON CONFLICT (game_id) DO NOTHING;

GRANT SELECT (game_id) ON game.cc30_slot_pool TO result_setter;

CREATE OR REPLACE FUNCTION game.admin_set_slot_virtual_board(p_game_id smallint, p_enabled boolean, p_by text) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.slot_virtual_board (game_id, enabled, changed_at, changed_by)
    SELECT p_game_id, p_enabled, clock_timestamp(), p_by
     WHERE EXISTS (SELECT 1 FROM game.slot_pool AS p WHERE p.game_id = p_game_id)
        OR EXISTS (SELECT 1 FROM game.cc30_slot_pool AS c WHERE c.game_id = p_game_id)
    ON CONFLICT (game_id) DO UPDATE SET enabled = EXCLUDED.enabled, changed_at = EXCLUDED.changed_at, changed_by = EXCLUDED.changed_by
    RETURNING true;
$$;
