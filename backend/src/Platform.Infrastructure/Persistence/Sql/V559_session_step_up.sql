-- B6 of the operations upgrade (docs/THIET-KE-VONG-DOI-DU-LIEU.md §19): a session's step-up. A dangerous write of the admin panel — a
-- game's switch, a bot's token, the operations alerts' settings, a large money adjustment or a request's large approval, the deposit and
-- withdrawal settings and banks — needs a TOTP code given at most StepUp.Lifetime (5 minutes) before. The code consumes the admin's TOTP
-- step, the login's own counter (backoffice.admin_user.totp_last_step, V030): a code works once, at a login or at a step-up.
--
--   * elevated_until on backoffice.session: until when the session's step-up holds; NULL, never stepped up. Written only by the step-up's
--     transaction, with the step it consumes and its audit row. A login is a new row, so a new session starts without one.
--
-- Live-safe: one nullable column without a default (no table rewrite) on a table the admin host alone uses, and its column grant.

ALTER TABLE backoffice.session ADD COLUMN elevated_until timestamptz;

-- The admin host writes it; SELECT on the table is its already (V030).
GRANT UPDATE (elevated_until) ON backoffice.session TO backoffice_app;
