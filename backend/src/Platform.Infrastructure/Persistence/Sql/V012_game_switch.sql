-- The operator's switch: one row per game, and a game opens a new round only while its row says "open"
-- (the owner's decision C-2, docs/THIET-KE-P5.md §4.14; docs/VAN-HANH.md "Tạm dừng một game").
--
-- Built once, for every game: Tài Xỉu (game 100) reads it from now on, and the card tables of P6 will read the same
-- table. What it is for: an operator stops a game from STARTING rounds — before a maintenance, when the game misbehaves —
-- without stopping its hosts and without touching a round in progress.
--
--   * The rule is in the database: the statement that opens a round carries the condition itself
--     (TaiXiuRoundStore.OpenAsync), so no host — whatever its version, whatever it believes — opens a round of a game
--     whose switch is closed.
--   * Closing never voids and never touches money: a round already open is played to its end by its driver, closed and
--     settled as any round. The game then stands between two rounds until the switch is opened again.
--   * One row per game, made by the migration that brings the game: a game without a row opens no round. A NEW game
--     gets its row CLOSED, and is opened by an operator; Tài Xỉu, which is live, gets its row open here.
--   * Who changes it: the worker's command (`Platform.Worker game-switch <game id> open|close --by <name>`), which
--     writes who and when. The runtime role may read the row and update those four columns; it can neither add a game
--     nor remove one. The game hosts only read.
CREATE TABLE game.game_switch (
    game_id     smallint    PRIMARY KEY,
    open        boolean     NOT NULL,
    -- When the row last CHANGED (a command that leaves it as it is does not move this), on the database's clock.
    changed_at  timestamptz NOT NULL,
    -- Who changed it: a person's name, as the command was given it.
    changed_by  text        NOT NULL,
    note        text,
    CONSTRAINT ck_game_switch_changed_by CHECK (length(btrim(changed_by)) BETWEEN 1 AND 100),
    CONSTRAINT ck_game_switch_note CHECK (note IS NULL OR length(note) <= 500)
);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (100, true, now(), 'migration V012', 'Tài Xỉu was live when the switch was added');

GRANT SELECT ON game.game_switch TO platform_app;

-- Not game_id: a game is added by a migration, never renamed. No INSERT, no DELETE.
GRANT UPDATE (open, changed_at, changed_by, note) ON game.game_switch TO platform_app;
