-- Live core lane, live-core-3 (docs/THIET-KE-LIVE.md §6.6; the owner's decision of 2026-11-13, through the lead): the live tables' own
-- chat — not the upstream's. A room a game: its players' lines and its tips, kept so that every host shows one room and a page that comes
-- (back) is told its history. Seven days kept, then swept by the worker. No money: a tip's line points at its tip (game.live_tip),
-- whose transaction moved it. The lanes' bots speak from each host's memory and are not kept here.
--
-- Live: a new table.

CREATE TABLE game.live_chat (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL,
    -- 1 a player's line, 2 a tip (written in the tip's own transaction).
    kind        smallint    NOT NULL,
    player_id   bigint      NOT NULL,
    -- The sender's display name as it was: what the pages show (senderFullName, dn).
    sender_name text        NOT NULL,
    text        text,
    tip_id      bigint      REFERENCES game.live_tip (id),
    said_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_live_chat_kind CHECK ((kind = 1 AND text IS NOT NULL AND tip_id IS NULL)
                                     OR (kind = 2 AND text IS NULL AND tip_id IS NOT NULL)),
    CONSTRAINT ck_live_chat_text CHECK (char_length(text) BETWEEN 1 AND 200),
    CONSTRAINT ck_live_chat_sender CHECK (char_length(sender_name) BETWEEN 1 AND 100)
);

-- A room's newest lines (its history); every host's read of the lines after the last it told goes by the primary key.
CREATE INDEX ix_live_chat_game ON game.live_chat (game_id, id DESC);
-- The worker's sweep of the lines past the seven days.
CREATE INDEX ix_live_chat_said ON game.live_chat (said_at);

-- Inserted once, never rewritten; deleted only by the sweep.
GRANT SELECT, DELETE ON game.live_chat TO platform_app;
GRANT INSERT (game_id, kind, player_id, sender_name, text, tip_id) ON game.live_chat TO platform_app;
