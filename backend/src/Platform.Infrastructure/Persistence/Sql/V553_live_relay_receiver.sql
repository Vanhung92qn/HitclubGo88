-- Live core lane, the relay's step 4 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11): what a RECEIVING server keeps of its relay. V553 (stamp
-- 20261128103000). No money here: the round mirror's bookkeeping; the money layer reads the mirror unchanged.
--
--   * relay_xid on each of the four relayed tables: the source's written_xid of what the row holds now. The receiver applies a source row
--     only when its written_xid is newer (each row in one transaction with the row's FOR UPDATE), so a row handed again after a restart, or
--     an old version behind a newer one, never takes a row back. Null on a source, and on a row written before the receiver's first read.
--     A column, not a table beside: a row the receiver sweeps (V504, the Volta sweep) takes its mark with it.
--   * game.live_relay_cursor: one row, the cursor the receiver goes on from and the source cluster it is of (its system_identifier), saved
--     after the rows of a read are applied — a read applied but not saved is read again, and the marks above make that harmless.
-- Live-safe: four columns added without a default (no table rewrite), a new table and its grants.

ALTER TABLE game.live_round ADD COLUMN relay_xid xid8;
ALTER TABLE game.live_video_token ADD COLUMN relay_xid xid8;
ALTER TABLE game.volta_match ADD COLUMN relay_xid xid8;
ALTER TABLE game.volta_feed ADD COLUMN relay_xid xid8;

CREATE TABLE game.live_relay_cursor (
    id                smallint    NOT NULL PRIMARY KEY,
    system_identifier text        NOT NULL,
    cursor            text        NOT NULL,
    saved_at          timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_live_relay_cursor_one CHECK (id = 1),
    CONSTRAINT ck_live_relay_cursor_system CHECK (system_identifier ~ '^[0-9]{1,20}$'),
    CONSTRAINT ck_live_relay_cursor_cursor CHECK (char_length(cursor) BETWEEN 1 AND 16384)
);

GRANT SELECT, INSERT, UPDATE ON game.live_relay_cursor TO platform_app;

-- Privileges of the four tables: unchanged (their grants to platform_app cover the new column).
