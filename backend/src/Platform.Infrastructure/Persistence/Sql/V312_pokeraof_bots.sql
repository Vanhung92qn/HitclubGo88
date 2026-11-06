-- Poker AOF's bots (gid 426, docs/THIET-KE-POKER-AOF.md section 10, step G; owner approved 2026-11-07, Q11): one row of settings per
-- game of the family's cc30 tables, read by the host that drives the game every few seconds. A bot is a player of the card-game
-- reserve (identity.player kind 2, its own main wallet in the same ledger, CLAUDE.md rule 5) that sits with the same buy-in as a
-- person (game.poker_seat.machine = true) and plays from what its own seat sees (rule 17). Inserted OFF: the owner turns it on.
--
-- Nothing here decides who sits or what a bot plays (C#: Games.Poker.Aof.AofBrain, Platform.GameHost.Games.Poker.Aof.PokerAofBots);
-- the bounds below keep any value the host reads playable.

CREATE TABLE game.poker_bot_settings (
    game_id            smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    -- Off: no bot sits down; a bot already seated plays its hand out, then leaves.
    enabled            boolean     NOT NULL DEFAULT false,
    -- The admin's "Sức chơi": 1 novice, 2 baseline (the push/fold chart), 3 expert (the chart, and the price of a call).
    skill              smallint    NOT NULL DEFAULT 2,
    -- Bots kept sitting at each group (level and size of table) where nobody plays, so a person who comes finds one: 0 to 2.
    waiting_per_group  smallint    NOT NULL DEFAULT 1,
    -- How long after a table needs a bot one sits down, drawn between the two.
    join_min_ms        integer     NOT NULL DEFAULT 2000,
    join_max_ms        integer     NOT NULL DEFAULT 6000,
    -- How long a bot "thinks" over a move — never 0 ms, the plainest tell of a machine; always inside the turn's 15 s.
    think_min_ms       integer     NOT NULL DEFAULT 1000,
    think_max_ms       integer     NOT NULL DEFAULT 4500,
    -- How many hands a bot plays at a table before it leaves, drawn between the two.
    hands_min          smallint    NOT NULL DEFAULT 8,
    hands_max          smallint    NOT NULL DEFAULT 40,
    changed_at         timestamptz NOT NULL DEFAULT now(),
    changed_by         text        NOT NULL,
    CONSTRAINT ck_poker_bot_settings_skill CHECK (skill BETWEEN 1 AND 3),
    CONSTRAINT ck_poker_bot_settings_waiting CHECK (waiting_per_group BETWEEN 0 AND 2),
    CONSTRAINT ck_poker_bot_settings_join CHECK (join_min_ms BETWEEN 0 AND 60000 AND join_max_ms BETWEEN join_min_ms AND 120000),
    CONSTRAINT ck_poker_bot_settings_think CHECK (think_min_ms BETWEEN 300 AND 10000 AND think_max_ms BETWEEN think_min_ms AND 12000),
    CONSTRAINT ck_poker_bot_settings_hands CHECK (hands_min BETWEEN 1 AND 500 AND hands_max BETWEEN hands_min AND 1000)
);

INSERT INTO game.poker_bot_settings (game_id, changed_by) VALUES (426, 'migration V312');

GRANT SELECT ON game.poker_bot_settings TO platform_app;
