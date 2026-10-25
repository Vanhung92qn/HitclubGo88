-- Xóc Đĩa's second version comes into the family's tables (docs/HOP-DONG-PHONG-NHA.md, docs/THIET-KE-XOC-DIA.md §1, the
-- lead's list of 2026-10-16): the classic game, the client's gid 9 — six fixed tables, one per bet level (owner, 2026-10-16)
-- — plays in the tables V023 made for Tứ Linh (gid 14). A version is its game_id; a room is an index WITHIN its version:
-- room 0 of game 9 is not room 0 of game 14.
--
--   1. Game 9's lease row and its switch, CLOSED: an operator opens it (game-switch 9 open). One lease drives all six tables.
--   2. A chat line names its game (game_id, NOT NULL: every line written before this is Tứ Linh's, 14), and its room is one of
--      its game's, as a round's is                                                         (CHECK, column privileges)
--   3. A round's room is one of ITS game's: 14 → 0..3 (the four plates), 9 → 0..5 (the six tables). No other game has
--      rounds here: the CHECK names the family's versions                                                        (CHECK)
--
-- Nothing else changes: a round's number (uq_xocdia_round_gn), the one live round of a room (uq_xocdia_round_live), the
-- compaction's newest kept and its horizon (V024) are per (game_id, room) since they were made; the escrow kind (22) and
-- the reference kind (6) are the family's — a round's escrow is owned by its id, which no other round has.
--
-- Backward compatible with the colour still serving while this applies (docs/VAN-HANH.md, "Migration chạy bên cạnh game
-- đang sống"): its rounds are game 14's in rooms 0..3, and its chat store names no game — its lines take the column's
-- default, 14. The default goes with a later migration of the family, once no host that writes a line without its game
-- can still be serving.
--
-- Live: the lease and switch rows are new rows; the chat's column has a constant default (no rewrite), its CHECK and its index
-- read 3 rows on production (2026-10-16); the round CHECK reads game.xocdia_round once under the table's lock — 8,360 rows on
-- production: moments. It comes last, so that lock is held for the CHECK and the commit only.

-- ---------------------------------------------------------------------------------------------------
-- 1. Game 9's lease row and its switch, CLOSED.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (9);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (9, false, now(), 'migration V027', 'Xóc Đĩa (classic) is brought in closed: it opens with game-switch 9 open');

-- ---------------------------------------------------------------------------------------------------
-- 2. A chat line names its game.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.xocdia_chat
    ADD COLUMN game_id smallint NOT NULL DEFAULT 14,
    DROP CONSTRAINT ck_xocdia_chat_room,
    ADD CONSTRAINT ck_xocdia_chat_room CHECK ((game_id = 14 AND room BETWEEN 0 AND 3) OR (game_id = 9 AND room BETWEEN 0 AND 5));

-- What every host's narrator reads four times a second: its game's newest line, and its game's lines above a number.
CREATE INDEX ix_xocdia_chat_game ON game.xocdia_chat (game_id, id);

-- A line is still written once, now with its game; nothing rewrites or deletes it (V025).
GRANT INSERT (game_id, room, player_id, body) ON game.xocdia_chat TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- 3. A round's room is one of its game's.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.xocdia_round
    DROP CONSTRAINT ck_xocdia_round_room,
    ADD CONSTRAINT ck_xocdia_round_room CHECK ((game_id = 14 AND room BETWEEN 0 AND 3) OR (game_id = 9 AND room BETWEEN 0 AND 5));
