-- V444 (stamp 20261118100400): the admin page "Bot & bàn ảo" sets Tài Xỉu's crowd's numbers (docs/THIET-KE-QUAN-LY-BOT.md §8; owner
-- 2026-11-18, Q4 "chỉnh số người + giờ"):
--   * game.admin_set_crowd_settings(peak_bettors, hourly_percent, big_entries_peak, by): result_setter's, as every admin setter (V104);
--     it writes those three columns of game 100's row and who/when — never the money knobs (stakes, counter, chunk), which stay the
--     worker command crowd-settings'. The table's own checks bound every value. Read by the game host every round (CrowdPlan).
-- Live-safe: a function and column grants; the row's other columns are untouched.

GRANT SELECT ON game.crowd_settings TO result_setter;
GRANT UPDATE (peak_bettors, hourly_percent, big_entries_peak, changed_at, changed_by) ON game.crowd_settings TO result_setter;

CREATE FUNCTION game.admin_set_crowd_settings(
    p_peak_bettors integer, p_hourly_percent smallint[], p_big_entries_peak smallint, p_by text) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.crowd_settings
       SET peak_bettors = p_peak_bettors,
           hourly_percent = p_hourly_percent,
           big_entries_peak = p_big_entries_peak,
           changed_at = clock_timestamp(),
           changed_by = p_by
     WHERE game_id = 100
    RETURNING true;
$$;

REVOKE ALL ON FUNCTION game.admin_set_crowd_settings(integer, smallint[], smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_crowd_settings(integer, smallint[], smallint, text) TO backoffice_app;
ALTER FUNCTION game.admin_set_crowd_settings(integer, smallint[], smallint, text) OWNER TO result_setter;
