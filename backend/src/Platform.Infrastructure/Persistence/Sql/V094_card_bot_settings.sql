-- Card-game bots (P8, LAB): the admin's settings for the wallet bots (kind 2) that sit at the card tables — Tiến Lên,
-- Sâm, Mậu Binh, Liêng, Phỏm (docs/THIET-KE-BOT-GAME-BAI.md, approved by the owner 2026-10-28). One row per card game,
-- read by the game host every two seconds (no row, or a row turned off: no bot sits down at that game) and tuned by the
-- admin host.
--
-- A bot is a player without a socket: it sits, plays and leaves through the doors a socket uses (seam 3), and its money
-- moves only on the players' paths. Nothing here moves money. The daily loss cap is a TRIGGER, not a ceiling: a bot whose
-- business-day net has fallen to -loss_cap is dealt better hands (recovery_mode 1, the bias — the owner's default) or a set
-- hand (2) until its net is back at recovery_exit, through the dealer of V093 — never a write of a balance.
--
-- Live-safe (LiveMigration): a new table with one foreign key to game.card_game (a moment's lock, given way like every
-- other), a row of reference data per card game, and grants — nothing a running round holds. Numbered V094 (after V093).

CREATE TABLE game.card_bot_settings (
    game_id                  smallint    PRIMARY KEY REFERENCES game.card_game (game_id),
    -- Off: no bot sits down at the game's tables; a bot already seated plays its round out, then leaves.
    enabled                  boolean     NOT NULL DEFAULT false,
    -- The most bots at a table where a person sits: 8 fills every table (Liêng seats 9).
    bots_per_table           smallint    NOT NULL DEFAULT 8,
    -- How long after a person is seen waiting a bot sits down, drawn between the two.
    join_min_ms              integer     NOT NULL DEFAULT 2000,
    join_max_ms              integer     NOT NULL DEFAULT 8000,
    -- The stakes a bot sits at; null is no bound.
    stake_min                bigint,
    stake_max                bigint,
    -- How many rounds a bot plays at a table before it leaves, drawn between the two.
    rounds_min               smallint    NOT NULL DEFAULT 5,
    rounds_max               smallint    NOT NULL DEFAULT 30,
    -- How long a bot "thinks" before a move — never 0 ms, the plainest tell of a machine.
    think_min_ms             integer     NOT NULL DEFAULT 600,
    think_max_ms             integer     NOT NULL DEFAULT 5000,
    -- Mậu Binh's arranging of 13 cards, which a person takes far longer over.
    arrange_min_ms           integer     NOT NULL DEFAULT 15000,
    arrange_max_ms           integer     NOT NULL DEFAULT 45000,
    -- 1 novice (a random legal move) · 2 baseline (hand-written play) · 3 expert (the owner's default).
    skill                    smallint    NOT NULL DEFAULT 3,
    -- Tables of bots alone, opened as decoys.
    decoy_tables             smallint    NOT NULL DEFAULT 0,
    -- Liêng: the chips a bot buys at a table, in stakes of the table, drawn between the two (the table's own bounds win).
    buy_in_min_stakes        smallint    NOT NULL DEFAULT 20,
    buy_in_max_stakes        smallint    NOT NULL DEFAULT 60,
    -- The business-day loss of ONE bot at which recovery starts; 0 is never.
    loss_cap                 bigint      NOT NULL DEFAULT 500000,
    -- 0 off · 1 light: the bias, better hands, a slow recovery · 2 strong: a set hand at every round.
    recovery_mode            smallint    NOT NULL DEFAULT 1,
    -- Recovery ends once the bot's business-day net is back at this.
    recovery_exit            bigint      NOT NULL DEFAULT 0,
    -- Recover only at a table where a person sits: at a table of bots alone it takes from other bots, to no end.
    recover_with_people_only boolean     NOT NULL DEFAULT true,
    updated_by               text        NOT NULL,
    updated_at               timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_cbs_bots_per_table CHECK (bots_per_table BETWEEN 0 AND 8),
    CONSTRAINT ck_cbs_join           CHECK (join_min_ms BETWEEN 0 AND 60000 AND join_max_ms BETWEEN join_min_ms AND 60000),
    CONSTRAINT ck_cbs_stake          CHECK ((stake_min IS NULL OR stake_min BETWEEN 1 AND 9007199254740991)
                                            AND (stake_max IS NULL OR stake_max BETWEEN coalesce(stake_min, 1) AND 9007199254740991)),
    CONSTRAINT ck_cbs_rounds         CHECK (rounds_min BETWEEN 1 AND 500 AND rounds_max BETWEEN rounds_min AND 500),
    CONSTRAINT ck_cbs_think          CHECK (think_min_ms BETWEEN 200 AND 60000 AND think_max_ms BETWEEN think_min_ms AND 60000),
    CONSTRAINT ck_cbs_arrange        CHECK (arrange_min_ms BETWEEN 1000 AND 120000 AND arrange_max_ms BETWEEN arrange_min_ms AND 120000),
    CONSTRAINT ck_cbs_skill          CHECK (skill IN (1, 2, 3)),
    CONSTRAINT ck_cbs_decoy_tables   CHECK (decoy_tables BETWEEN 0 AND 20),
    CONSTRAINT ck_cbs_buy_in         CHECK (buy_in_min_stakes BETWEEN 1 AND 1000 AND buy_in_max_stakes BETWEEN buy_in_min_stakes AND 1000),
    CONSTRAINT ck_cbs_loss_cap       CHECK (loss_cap BETWEEN 0 AND 1000000000),
    CONSTRAINT ck_cbs_recovery_mode  CHECK (recovery_mode IN (0, 1, 2)),
    -- The exit lies above the trigger: a bot never leaves recovery the moment it enters it.
    CONSTRAINT ck_cbs_recovery_exit  CHECK (recovery_exit BETWEEN -1000000000 AND 1000000000 AND (loss_cap = 0 OR recovery_exit > -loss_cap)),
    CONSTRAINT ck_cbs_updated_by     CHECK (updated_by ~ '^(admin|worker):[a-z0-9_]{3,32}$')
);

-- Every card game known now, off, with the owner's defaults. A card game added later gets its row from the admin host.
INSERT INTO game.card_bot_settings (game_id, updated_by)
SELECT game_id, 'worker:seed' FROM game.card_game ORDER BY game_id;

-- ---------------------------------------------------------------------------------------------------
-- The admin host (backoffice_app): read every row, add the row of a card game that has none (the defaults fill it), tune
-- a row. No DELETE, no change of game_id.
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT ON game.card_bot_settings TO backoffice_app;
GRANT INSERT (game_id, updated_by) ON game.card_bot_settings TO backoffice_app;
GRANT UPDATE (enabled, bots_per_table, join_min_ms, join_max_ms, stake_min, stake_max, rounds_min, rounds_max,
              think_min_ms, think_max_ms, arrange_min_ms, arrange_max_ms, skill, decoy_tables, buy_in_min_stakes,
              buy_in_max_stakes, loss_cap, recovery_mode, recovery_exit, recover_with_people_only, updated_by, updated_at)
    ON game.card_bot_settings TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------
-- The game host (platform_app): read.
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT ON game.card_bot_settings TO platform_app;
