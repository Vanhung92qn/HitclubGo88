-- V843 (stamp 20261228020300): the player's own bet-history window (ticket 06 item 5, the lead's way C) — what the generation-B client's
-- "tự xoá lịch sử cược" button and its settings popup ask for ([H] T628/AutoDeleteHistory.ts, T628/PopupUserInfoSetting.ts; the profile's
-- deleteLSCConfig.url). One row a player, written only when the player asks for something:
--
--   * bet_retention_seconds / inv_retention_seconds: the window the player picked, one of the client's ten (T607/RMCDeleteLSCConfig.ts:7
--     lsTimeSec, in SECONDS; 0 is its "Không lưu lịch sử"). NULL: they never picked one — the client is told the longest it can show and
--     nothing of theirs is hidden by a window (a row written by the "XOÁ" button alone holds the mark and no window). Only the bet history is
--     served on this wire, so inv_retention_seconds is kept and given back for the popup's second dropdown and hides nothing yet (there is no
--     transaction history on it to hide).
--   * bet_cleared_at: when the player last pressed "XOÁ" (clear_bet_history). The history then hides every line of theirs placed at or before
--     it. It only ever moves forward.
--
-- 🔴 Nothing here deletes anything. The rows themselves (game.round_player, the slots' spins, the C5 tickets, the ledger, every admin page)
-- stay as they are: the API leaves out lines of THIS player's own history pages and nothing else (SimmsJsonRest.HistorySetting.cs). A player
-- with no row here has asked for nothing, so nothing of theirs is hidden.
--
-- Live: one new table, its assert trigger and its grants; the foreign key to identity.player takes its SHARE ROW EXCLUSIVE lock for a moment,
-- as every table referencing players did.

CREATE TABLE lobby.history_setting (
    player_id             bigint      PRIMARY KEY REFERENCES identity.player (id),
    -- The client's list, exactly: a window it cannot show is refused, never stored (CLAUDE.md rule 16). NULL: none picked.
    bet_retention_seconds integer,
    inv_retention_seconds integer,
    bet_cleared_at        timestamptz,
    -- The database's clock, never the writer's.
    changed_at            timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_history_setting_bet CHECK (bet_retention_seconds IS NULL OR bet_retention_seconds IN (86400, 43200, 21600, 10800, 3600, 1800, 900, 300, 60, 0)),
    CONSTRAINT ck_history_setting_inv CHECK (inv_retention_seconds IS NULL OR inv_retention_seconds IN (86400, 43200, 21600, 10800, 3600, 1800, 900, 300, 60, 0)),
    -- A row exists because the player asked for something: a window, a clear, or both.
    CONSTRAINT ck_history_setting_asked CHECK (bet_retention_seconds IS NOT NULL OR inv_retention_seconds IS NOT NULL OR bet_cleared_at IS NOT NULL)
);

COMMENT ON TABLE lobby.history_setting IS
    'A player''s own bet-history window: the retention they picked and when they last cleared. Leaves lines out of their history pages; deletes nothing.';

-- ---------------------------------------------------------------------------------------------------
-- What never changes (assert only: RAISE, never a write — CLAUDE.md §3.3)
-- ---------------------------------------------------------------------------------------------------

-- The row is the player's, and a clear mark never goes back: pressing "XOÁ" again can only hide more.
CREATE FUNCTION lobby.history_setting_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.player_id <> OLD.player_id THEN
        RAISE EXCEPTION 'a history setting stays its player''s (%)', OLD.player_id USING ERRCODE = 'HST01';
    END IF;

    IF OLD.bet_cleared_at IS NOT NULL AND (NEW.bet_cleared_at IS NULL OR NEW.bet_cleared_at < OLD.bet_cleared_at) THEN
        RAISE EXCEPTION 'the cleared mark of player % never goes back', OLD.player_id USING ERRCODE = 'HST01';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_history_setting_assert_update
    BEFORE UPDATE ON lobby.history_setting
    FOR EACH ROW EXECUTE FUNCTION lobby.history_setting_assert_update();

CREATE FUNCTION lobby.history_setting_refuse_delete()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION '% is never deleted', TG_TABLE_NAME USING ERRCODE = 'HST01';
END;
$$;

CREATE TRIGGER trg_history_setting_refuse_delete
    BEFORE DELETE ON lobby.history_setting
    FOR EACH ROW EXECUTE FUNCTION lobby.history_setting_refuse_delete();

-- ---------------------------------------------------------------------------------------------------
-- Who may do what: the runtime alone, column by column; never a DELETE
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON lobby.history_setting TO platform_app;
GRANT INSERT (player_id, bet_retention_seconds, inv_retention_seconds, bet_cleared_at) ON lobby.history_setting TO platform_app;
GRANT UPDATE (bet_retention_seconds, inv_retention_seconds, bet_cleared_at, changed_at) ON lobby.history_setting TO platform_app;
