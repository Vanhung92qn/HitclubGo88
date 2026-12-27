-- V822 (stamp 20261228032000): the image captcha gains a second kind — six symbols in two named colours, of which the player types the
-- two or three of the colour the label names (chat 03 of the fourth round, package 3a; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7, the
-- owner's shots of the real site, 18/12). The row keeps what is TYPED, so an answer may now be shorter than four symbols.
--
-- The table of symbols does not change (CaptchaAlphabet.Symbols, 31 of them): only the length. The new CHECK is strictly wider than
-- V575's, so every row that stood passes it — and the generator and the constraint still share one table, which CaptchaStoreTests
-- proves by offering all 94 printable characters.
--
-- Live-safe (LiveMigration): one CHECK swapped on identity.captcha. The lock is ACCESS EXCLUSIVE while the new constraint is validated,
-- but the table holds only the captchas of the last few minutes (a row lives 240 s and IdentityHousekeeping deletes it an hour after it
-- expired), so there is nothing to scan; a login that lands in that instant waits for it and goes on. Nothing is backfilled.

ALTER TABLE identity.captcha DROP CONSTRAINT ck_captcha_answer;

ALTER TABLE identity.captcha
    ADD CONSTRAINT ck_captcha_answer CHECK (answer ~ '^[2-9a-hjkmnp-z]{2,4}$');
