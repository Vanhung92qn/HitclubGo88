-- Cờ Úp's bots (docs/THIET-KE-CO-UP.md §10, step C2): one row of settings for the game, read by the host that drives the tables. Off until
-- an operator turns it on; turned off, no bot sits down, and a seated bot plays its round out, then goes back to the lobby. A bot is a
-- kind 2 player of the reserve with its own main wallet: it holds ten stakes and is paid like anybody (CLAUDE.md rule 5).
--
-- Live: a new table and its one row; no lock a running round holds.

CREATE TABLE game.coup_bot_settings (
    game_id          smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    enabled          boolean     NOT NULL DEFAULT false,
    -- 1 Mới tập, 2 Mốc, 3 Cao thủ (Games.CoUp.Bots.BrainSkill).
    skill            smallint    NOT NULL DEFAULT 2,
    -- How long after a person sits down alone at a public table a bot joins, drawn between the two.
    join_min_ms      integer     NOT NULL DEFAULT 3000,
    join_max_ms      integer     NOT NULL DEFAULT 10000,
    -- How many rounds a bot plays at a table before it says no to the next, drawn between the two.
    rounds_min       smallint    NOT NULL DEFAULT 1,
    rounds_max       smallint    NOT NULL DEFAULT 5,
    -- How often it says yes to the next round while it has rounds left.
    rematch_percent  smallint    NOT NULL DEFAULT 70,
    -- The biggest stake a bot sits at; null is no bound.
    stake_max        bigint,
    changed_at       timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_coup_bot_settings_skill CHECK (skill BETWEEN 1 AND 3),
    CONSTRAINT ck_coup_bot_settings_join CHECK (join_min_ms >= 0 AND join_max_ms >= join_min_ms AND join_max_ms <= 600000),
    CONSTRAINT ck_coup_bot_settings_rounds CHECK (rounds_min >= 1 AND rounds_max >= rounds_min AND rounds_max <= 100),
    CONSTRAINT ck_coup_bot_settings_rematch CHECK (rematch_percent BETWEEN 0 AND 100),
    CONSTRAINT ck_coup_bot_settings_stake CHECK (stake_max IS NULL OR stake_max >= 1000)
);

INSERT INTO game.coup_bot_settings (game_id) VALUES (402);

GRANT SELECT ON game.coup_bot_settings TO platform_app;
