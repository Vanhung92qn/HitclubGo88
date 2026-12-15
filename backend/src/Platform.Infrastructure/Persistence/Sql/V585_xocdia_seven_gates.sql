-- Game bài 2 lane, Xóc Đĩa step XA H2 (docs/cong/go88/HOP-DONG-XOC-DIA.md §18; the portal lead approved the plan 2026-12-15).
-- Xóc Đĩa's third version at the family's tables: SevenGates, canonical id 2009 — the Hitclub and Go88 Xóc Đĩa, the client's gid 9 on
-- their wire. The classic game's six fixed tables, one per bet level, with all seven gates (Sấp Đôi among them); no MD5, no jackpot. A
-- fixed-table version, not a live one: unlike LiveSevenGates (2306, Live Xóc Đĩa of the same clients) its money is the family's, in the
-- tables V023 made for Tứ Linh (14) and V027 opened to the classic game (9). 2000 + 9, as docs/cong/README.md §5 lays down.
-- V585: the lane's number from the portal lead; its stamp (20261215110000, the lane's block 110000–110959) sorts after every stamp
-- main had when it was written (20261215108000, V607's).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals (CLAUDE.md §9). Nothing writes a 2009 row yet: no host
-- registers the version (its generation-B wire is step XB), and its switch comes in CLOSED.
--
--   1. 2009's lease row and its switch, CLOSED: an operator opens it (game-switch 2009 open), and not before the owner says so.
--      One lease drives all six tables, as game 9's.
--   2. A round's room and a chat line's room are one of their game's: 2009 → 0..5 (the six tables), as 9.
--
-- No row of game.bot_game_settings: its virtual table and its guests' chat are off (switches of its own, XocDia:SevenGates:Virtual:*,
-- step XB), and a game with no row in the settings in force runs on the code's numbers (BotSettingsCache.Now: null). Nothing of
-- game.xocdia_result_override either: its rows take any game's (ck_xro_room 0..5); the admin's page is step XB.
--
-- No backfill: no row is updated, so no trigger of these tables runs. Each CHECK is dropped and added back NOT VALID, which reads no
-- row: the lock is held for a moment, not for a scan of game.xocdia_round (every round of 14 and 9 since they opened; compaction
-- keeps a horizon). V609 validates the two in a migration, and so a transaction, of its own, under SHARE UPDATE EXCLUSIVE (writes go
-- on), as V588 does for V587. Meanwhile a NOT VALID CHECK holds every row written: only the rows already there wait for V609's scan.
-- The migrator waits for each lock no longer than its lock timeout before it gives way and tries again (LiveMigration).
--
-- Backward compatible with the colour still serving while this applies (docs/VAN-HANH.md): its rounds and lines are 14's and 9's,
-- which both CHECKs still admit as they were.

-- ---------------------------------------------------------------------------------------------------
-- 1. 2009's lease row and its switch, CLOSED.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (2009);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2009, false, now(), 'migration V585', 'Xóc Đĩa SevenGates (Hitclub, Go88) is brought in closed: it opens with game-switch 2009 open');

-- ---------------------------------------------------------------------------------------------------
-- 2. A round's room and a chat line's room are one of their game's.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.xocdia_chat DROP CONSTRAINT ck_xocdia_chat_room;
ALTER TABLE game.xocdia_chat
    ADD CONSTRAINT ck_xocdia_chat_room
    CHECK ((game_id = 14 AND room BETWEEN 0 AND 3) OR (game_id = 9 AND room BETWEEN 0 AND 5) OR (game_id = 2009 AND room BETWEEN 0 AND 5)) NOT VALID;

ALTER TABLE game.xocdia_round DROP CONSTRAINT ck_xocdia_round_room;
ALTER TABLE game.xocdia_round
    ADD CONSTRAINT ck_xocdia_round_room
    CHECK ((game_id = 14 AND room BETWEEN 0 AND 3) OR (game_id = 9 AND room BETWEEN 0 AND 5) OR (game_id = 2009 AND room BETWEEN 0 AND 5)) NOT VALID;

-- Privileges: unchanged. The tables' grants are V023's, V025's and V027's, whatever the game.
