-- V443 (stamp 20261118100300): the last lines of each bot chat room, kept across a deploy (docs/THIET-KE-QUAN-LY-BOT.md §7.2; owner
-- 2026-11-18, Q1 "giữ N dòng cuối"):
--   * game.bot_chat_tail: ONE row a room — its newest lines (the bots', and in the rooms that keep no other record the players'), a
--     JSON array of {o: the line's origin (host:sequence), t: unix ms, b: what the game shows}, at most 100. Each game host merges
--     its own lines in every 30 s while it has new ones (both colours during a switch: the merge keeps every host's, newest last); a
--     host that starts reads its rooms' lines back before its bots say their first. A row is written over, never added: the table
--     holds one row a room for good.
-- Written and read by the game hosts (platform_app); read by the admin host. Live-safe: a new table.

CREATE TABLE game.bot_chat_tail (
    game_id     smallint    NOT NULL CHECK (game_id >= 1),
    -- The room within the game ('' for a game of one room): a table, a Lô Đề room, a Xóc Đĩa room…
    room        text        NOT NULL CHECK (char_length(room) <= 64),
    lines       jsonb       NOT NULL CHECK (jsonb_typeof(lines) = 'array' AND jsonb_array_length(lines) <= 100),
    written_at  timestamptz NOT NULL,
    PRIMARY KEY (game_id, room)
);

GRANT SELECT, INSERT, UPDATE ON game.bot_chat_tail TO platform_app;
GRANT SELECT ON game.bot_chat_tail TO backoffice_app;
