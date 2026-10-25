-- One live login per player (docs/THIET-KE-P4.md §4.5.1, owner decision D1): a password sign-in or sign-up revokes every
-- other login of the player with reason 3 (replaced), in the same transaction that creates the new one. Tabs of one
-- browser share a login (one localStorage), so they still play side by side; a page load or tab return (loginToken)
-- creates no login and replaces nobody.

-- 3 = replaced by a newer password sign-in of the same player.
ALTER TABLE identity.login DROP CONSTRAINT ck_login_revoke_reason;
ALTER TABLE identity.login ADD CONSTRAINT ck_login_revoke_reason CHECK (revoke_reason IN (1, 2, 3));

-- Before the index: each player keeps its newest unrevoked login (ids grow with time); the others are revoked as
-- replaced. Only test accounts of the lab phase exist (docs/NHAT-KY.md records the count). A one-off data fix: the
-- database's clock stamps it, there being no application clock in a migration.
UPDATE identity.login AS l
   SET revoked_at = now(), revoke_reason = 3
 WHERE l.revoked_at IS NULL
   AND EXISTS (SELECT 1
                 FROM identity.login AS newer
                WHERE newer.player_id = l.player_id
                  AND newer.revoked_at IS NULL
                  AND newer.id > l.id);

-- The invariant, kept by the database: sign-in locks the player row (FOR UPDATE) so two sign-ins of one player run one
-- after the other; this index is the last net. A login past its time but never revoked still counts here — the next
-- sign-in revokes it too. ACCESS EXCLUSIVE while it builds on the (small) table; on a large one: CONCURRENTLY, in a
-- migration of its own (docs/VAN-HANH.md, "Migration trên bảng lớn").
CREATE UNIQUE INDEX uq_login_one_live ON identity.login (player_id) WHERE revoked_at IS NULL;
