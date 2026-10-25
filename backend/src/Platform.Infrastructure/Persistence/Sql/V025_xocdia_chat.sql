-- Xóc Đĩa Tứ Linh's chat (cmd 102, docs/THIET-KE-XOC-DIA.md §10: chat per ROOM, the owner's choice of 2026-10-15).
--
--   * a line is 1 to 200 characters, of a real player, in one of the four rooms         (CHECK, foreign key)
--   * the runtime role writes a line once and never rewrites or deletes it               (column privileges)
--
-- A table of its own: Tài Xỉu's game.chat_message (V007) has no room, and is Tài Xỉu's. The client shows a line as a bubble
-- over its writer's seat for a few seconds and keeps no history of the room's chat: every host's narrator reads the lines of
-- all four rooms by id (the primary key), and nothing else reads them yet. How long lines are kept is an open question for
-- the owner (P7b Q3), Tài Xỉu's chat as much: nothing clears them yet. Moderation and word filters are P8's, as for Tài Xỉu.

CREATE TABLE game.xocdia_chat (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The room the line was written in: 0 Hoàng Kim Long, 1 Hoa Chu Tước, 2 Hải Huyền Vũ, 3 Phong Bạch Hổ (game.xocdia_round.room).
    room        smallint    NOT NULL,
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    -- As typed, at most 200 characters: the client's chat box takes as many (prefab_xdtl.prefab, its EditBox's _maxLength).
    body        text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_xocdia_chat_room CHECK (room BETWEEN 0 AND 3),
    CONSTRAINT ck_xocdia_chat_body CHECK (char_length(body) BETWEEN 1 AND 200)
);

GRANT SELECT ON game.xocdia_chat TO platform_app;
GRANT INSERT (room, player_id, body) ON game.xocdia_chat TO platform_app;
