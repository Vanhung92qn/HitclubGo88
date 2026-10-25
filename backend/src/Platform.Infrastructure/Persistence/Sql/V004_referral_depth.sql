-- Referral chains stop at 100 levels (IdentityRules.MaxReferralDepth; docs/HOP-DONG-DANG-NHAP.md).
--
-- The GiST index on referral_path (V003) keeps whole paths in its keys, and an index key must fit in a page: about
-- 1,000 levels of ids make every insert below the deepest player fail, and a scripted chain of sign-ups could build
-- them (review round 1, money path). At 100 levels of 14-digit ids the widest key stays near 3 KB. Sign-up gives a
-- code whose owner sits at the limit no referrer, like an unknown code; this constraint is the backstop.
-- ACCESS EXCLUSIVE while it validates the (small) table. On a large table: ADD ... NOT VALID here, VALIDATE CONSTRAINT in
-- a migration of its own (docs/VAN-HANH.md, "Migration trên bảng lớn").
ALTER TABLE identity.player
    ADD CONSTRAINT ck_player_referral_depth CHECK (nlevel(referral_path) <= 100);
