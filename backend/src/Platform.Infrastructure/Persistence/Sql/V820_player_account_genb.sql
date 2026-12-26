-- V820 (stamp 20261228030000): the generation-B profile popup's own account work — the avatar it offers, and the password a player
-- changes itself (chat 03 of the fourth round, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.8).
--
--   * ck_player_avatar widens to 1..60: the generation-B clients' avatar atlas holds SIXTY frames, "Avatar0".."Avatar59"
--     (T627/PopupUserAvarta.ts:16-23 instantiates one cell per frame; the frames the round's games already name, e.g.
--     BatMonFrames.AtlasAvatars = 60). V432's 20 was Sunwin's catalogue (AvatarUrls, which keeps its own 20 for that wire):
--     a pick of 21..60 had no row to live in. Widening a CHECK cannot fail on a row already there.
--   * ck_login_revoke_reason gains 10, A NEW PASSWORD THE PLAYER SET (LoginEnd.PasswordChanged): changing the password ends every
--     OTHER login of that person — the page that changed it plays on, as its popup does (T615/PopupChangePassword.ts:181-193) — so a
--     session anyone else holds with the old password stops working. 8 stays the admin's ending (V541): who ended a login is told apart
--     in the player detail page and in the hosts' metrics. A build that does not know 10 reads it as ended (LoginStateSql.StoredRevocations).
--
-- Live-safe (LiveMigration): two CHECKs replaced, no backfill and no new column. Each replacement takes ACCESS EXCLUSIVE on its table
-- until this migration's single transaction commits, and scans it: identity.player holds people, bots and crowd names, identity.login
-- the logins of the retention window — both small, the scans take milliseconds, and the sign-ins and money transactions that wait for
-- the lock wait that long.

ALTER TABLE identity.player
    DROP CONSTRAINT ck_player_avatar,
    ADD CONSTRAINT ck_player_avatar CHECK (avatar_id IS NULL OR avatar_id BETWEEN 1 AND 60);

ALTER TABLE identity.login
    DROP CONSTRAINT ck_login_revoke_reason,
    ADD CONSTRAINT ck_login_revoke_reason CHECK (revoke_reason IN (1, 2, 3, 8, 9, 10));
