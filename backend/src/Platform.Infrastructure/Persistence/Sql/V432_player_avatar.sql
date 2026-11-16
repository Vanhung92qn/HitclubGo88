-- The player's chosen avatar (the owner, 2026-11-16): the client ships 20 avatars but never picked one itself (ChangeAvatarPopup.ts); now
-- updateAvatar stores the pick, and cmd 100 (a) carries it (AvatarUrls). NULL means the default derived from the player's id — existing rows
-- need no backfill. Live-safe (LiveMigration): one nullable column with no default (no table rewrite) plus a CHECK and a column grant.
ALTER TABLE identity.player ADD COLUMN avatar_id smallint;

ALTER TABLE identity.player
    ADD CONSTRAINT ck_player_avatar CHECK (avatar_id IS NULL OR avatar_id BETWEEN 1 AND 20);

-- The runtime role reads it (the table-level SELECT grant already covers it) and sets it (updateAvatar).
GRANT UPDATE (avatar_id) ON identity.player TO platform_app;
