-- Tài Xỉu's chat (cmd 1011) and the time of a player's first bet in a round (the bet history, cmd 1009)
-- (docs/THIET-KE-P5.md §4.4, §4.9).
--
--   * a chat line is 1 to 50 characters, of a real player                                       (CHECK, foreign key)
--   * the runtime role writes a line once and never rewrites or deletes it                      (column privileges)
--   * the time of a player's first bet in a round is set by the batch that inserts the position, never written after
--                                                                                                (default, privileges)
-- Moderation and word filters are P8's; clearing old lines is P7's.

-- When the player's first bet of the round went in: the time the bet history shows for the round. The default sets it in
-- the bet batch that inserts the position (now() is that transaction's start, as for game.bet.placed_at); the batch's
-- INSERT does not name it, and no privilege lets the runtime role change it.
ALTER TABLE game.round_player ADD COLUMN placed_at timestamptz NOT NULL DEFAULT now();

CREATE TABLE game.chat_message (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid of the game whose window the line was written in (100 = Tài Xỉu).
    game_id     smallint    NOT NULL,
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    -- As typed: the client's input box takes at most 50 characters (prefab mini_game_node).
    body        text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_chat_message_body CHECK (char_length(body) BETWEEN 1 AND 50)
);

-- A game's newest lines: what every host's narrator reads 4 times a second.
CREATE INDEX ix_chat_message_game ON game.chat_message (game_id, id DESC);

GRANT SELECT ON game.chat_message TO platform_app;
GRANT INSERT (game_id, player_id, body) ON game.chat_message TO platform_app;
