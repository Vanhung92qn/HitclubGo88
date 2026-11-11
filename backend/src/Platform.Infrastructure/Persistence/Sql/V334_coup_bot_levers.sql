-- Cờ Úp's bots under the admin's levers (gid 402, docs/THIET-KE-CO-UP.md section 11.1, step D2; owner approved 2026-11-10, Q21): skill 4,
-- Siêu cao thủ (the one brain handed what the face-down pieces really are — only while the lab is closed; Cao thủ otherwise), and the give
-- percent: in this percent of the rounds a bot plays against a person, the bot plays the round to lose. The give is decided when the round
-- starts, in its transaction, and logged with it (game.coup_rigging, lever 5): the director only reads it. Both default to what C2 did.
--
-- Live: a CHECK widened and a column with a constant default on a one-row table; no lock a running round holds.

ALTER TABLE game.coup_bot_settings DROP CONSTRAINT ck_coup_bot_settings_skill;
ALTER TABLE game.coup_bot_settings ADD CONSTRAINT ck_coup_bot_settings_skill CHECK (skill BETWEEN 1 AND 4);

ALTER TABLE game.coup_bot_settings ADD COLUMN give_percent smallint NOT NULL DEFAULT 0;
ALTER TABLE game.coup_bot_settings ADD CONSTRAINT ck_coup_bot_settings_give CHECK (give_percent BETWEEN 0 AND 100);
