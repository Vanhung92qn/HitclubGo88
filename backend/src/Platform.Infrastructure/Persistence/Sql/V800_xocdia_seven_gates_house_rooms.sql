-- Xóc Đĩa 2009 lane, ticket of 2026-12-18 (the lead approved the plan the same day; docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1): the
-- Hitclub and Go88 Xóc Đĩa lists four house rooms on top, as the real list does — Long, Hổ, Sư, Phụng — and its six stake tables
-- become tables of nine seats. The tables keep rooms 0..5, so their rounds, their roads and their set-cầu stay where they are; the
-- house rooms are rooms 6..9 (XocDiaSevenGatesWire.FirstHouseRoom). V800: the lane's number from the lead; its stamp
-- (20261225100000, the lane's block 100000–109999) sorts after every stamp main had when it was written (20261224100000, V774's).
--
--   1. A round's room and a chat line's room: 2009 → 0..9. 14 and 9 as they were (their rows stay until the clean-up drops them, V735).
--   2. A set-cầu's room (game.xocdia_result_override): 0..5 as before, and 6..9 for 2009 — the admin's page steers each room.
--
-- No backfill: no row is updated, so no trigger of these tables runs. Each CHECK is dropped and added back NOT VALID, which reads no
-- row: the lock is held for a moment, not for a scan of game.xocdia_round. V801 validates the three in a migration, and so a
-- transaction, of its own, under SHARE UPDATE EXCLUSIVE (writes go on), as V609 does for V585. Meanwhile a NOT VALID CHECK holds every
-- row written: only the rows already there wait for V801's scan, and every one of them is within the lists widened here.
--
-- Backward compatible with the colour still serving while this applies (docs/VAN-HANH.md): its rounds, lines and set-cầu are of rooms
-- 0..5, which every CHECK still admits.

-- ---------------------------------------------------------------------------------------------------
-- 1. A round's room and a chat line's room are one of their game's: 2009's ten.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.xocdia_chat DROP CONSTRAINT ck_xocdia_chat_room;
ALTER TABLE game.xocdia_chat
    ADD CONSTRAINT ck_xocdia_chat_room
    CHECK ((game_id = 14 AND room BETWEEN 0 AND 3) OR (game_id = 9 AND room BETWEEN 0 AND 5) OR (game_id = 2009 AND room BETWEEN 0 AND 9)) NOT VALID;

ALTER TABLE game.xocdia_round DROP CONSTRAINT ck_xocdia_round_room;
ALTER TABLE game.xocdia_round
    ADD CONSTRAINT ck_xocdia_round_room
    CHECK ((game_id = 14 AND room BETWEEN 0 AND 3) OR (game_id = 9 AND room BETWEEN 0 AND 5) OR (game_id = 2009 AND room BETWEEN 0 AND 9)) NOT VALID;

-- ---------------------------------------------------------------------------------------------------
-- 2. A set-cầu's room: any game's 0..5 as V091 had it, and 2009's house rooms 6..9.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.xocdia_result_override DROP CONSTRAINT ck_xro_room;
ALTER TABLE game.xocdia_result_override
    ADD CONSTRAINT ck_xro_room
    CHECK (room BETWEEN 0 AND 5 OR (game_id = 2009 AND room BETWEEN 6 AND 9)) NOT VALID;

-- Privileges: unchanged.
