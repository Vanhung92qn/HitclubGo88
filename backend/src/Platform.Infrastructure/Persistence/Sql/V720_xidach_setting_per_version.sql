-- Xì Dách's "chống non" setting kept by player AND version (step X1 of docs/cong/THIET-KE-XI-DACH-DOI-B.md, §8.6): beside Hoàng Gia (422,
-- Sunwin's, its client's setting 16..18) comes the gen-B version (2422, its setting up to 21). Shared by player alone, a 20 set at 2422 would
-- reach a 422 table, whose rules throw above 18 and stop the round; a CHECK widened without the version would make every read clamp, which
-- is changing the data in silence. V720 and its stamp (20261220100000) are in the lead's range for the lane (V720-V729).
--
-- On every database of this line (Hitclub, Go88): the migrations are one for the line's portals (CLAUDE.md §9).
--
-- What it brings:
--   * game_id on game.xidach_setting; every existing row is 422's (the only version until now): the column comes with DEFAULT 422.
--   * The key (player_id, game_id): a player's setting a version.
--   * CHECK 16..21 on the score: the family's ceiling (Games.XiDach.AutoDraw.CeilingTarget). Each version's own highest is checked in C#,
--     by the store (XiDachVariant.AutoDrawMost) and again by the rules (AutoDraw.Draws) — 18 for 422, as before.
--   * INSERT granted on the columns again, game_id with them (V260 grants it by column); UPDATE as V260 (the version of a row never moves).
--
-- The deploy's window: while this migrates and until every host runs X1's code, the hosts of the code before it run beside it. They write
-- (player_id, auto_draw, auto_draw_score, updated_at) ON CONFLICT (player_id) and read by player alone. For them this keeps, ONLY for the
-- window, two things that V721 (step X2) drops — in a deploy of its own, once every host runs X1's code (before it, their ON CONFLICT
-- (player_id) would fail with 42P10):
--   * DEFAULT 422 on game_id: their INSERT names no version, and is 422's;
--   * uq_xidach_setting_player, a UNIQUE on player_id alone: their ON CONFLICT (player_id) needs it as its arbiter. While it stands a player
--     has ONE row for every version: X1's code writing (p, 2422) where (p, 422) is would fail on it (23505) — so 2422 stays CLOSED until
--     V721 is deployed. X1's upsert (ON CONFLICT (player_id, game_id)) does not have it as its arbiter either: two FIRST writes of one player
--     at once may meet on it; the store writes once more (XiDachRoundStore.SetAutoDrawAsync), and V721 drops that too.
-- Their reads by player alone find the one row a player has, 422's.
--
-- Live-safe: no row is rewritten (a constant DEFAULT is kept in the catalog). The two keys are built and the CHECK scans the table under
-- its ACCESS EXCLUSIVE lock until this commits; the table holds a row a player who ever set "chống non" — a setting write or a "chống non"
-- read of a round waits for its short rest. Each lock is asked under the migrator's lock timeout (LiveMigration): held by a host, the
-- migration gives way (55P03) or is a deadlock's victim (40P01), is rolled back whole and tried again. No compaction reads this table.

ALTER TABLE game.xidach_setting ADD COLUMN game_id smallint NOT NULL DEFAULT 422;

ALTER TABLE game.xidach_setting DROP CONSTRAINT xidach_setting_pkey;
ALTER TABLE game.xidach_setting ADD CONSTRAINT xidach_setting_pkey PRIMARY KEY (player_id, game_id);

-- Only for the deploy's window (above): V721 drops it.
ALTER TABLE game.xidach_setting ADD CONSTRAINT uq_xidach_setting_player UNIQUE (player_id);

ALTER TABLE game.xidach_setting DROP CONSTRAINT ck_xidach_setting_score;
ALTER TABLE game.xidach_setting ADD CONSTRAINT ck_xidach_setting_score CHECK (auto_draw_score BETWEEN 16 AND 21);

GRANT INSERT (player_id, game_id, auto_draw, auto_draw_score, updated_at) ON game.xidach_setting TO platform_app;
