-- Card-game bots: how much of a game's rounds they give away (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F; the owner 2026-10-31:
-- "vẫn có thể nhả cho user … tự động hoặc chỉnh tỉ lệ"). A share of the deals where a person sits and bots are dealt in is
-- drawn, by the table's cryptographic source, as one the bots let a person win:
--
--   give_percent  the share of those deals, 0 to 100; 0 never.
--   give_auto     the share follows the person's business day: more while the person is behind, or has lost several rounds
--                 running; none once the person is well ahead. Off: the share as it is set.
--   win_deals     in the rounds not given away, the strongest cards of the table are a bot's: at a game the cards decide (Liêng,
--                 Mậu Binh) nothing else makes a bot hard to beat, and the share above is then about what the person wins.
--
-- The game host reads them with the other settings, every two seconds. The deal levers' journal names two more levers:
--
--   lever 4   a round given away: no set hand, the goal 'give' — the people's cards the strongest of the table;
--   lever 5   a round the bots play to win: no set hand, the goal 'win' — the strongest cards of the table a bot's.
--
-- And every game's bots are the one brain now: the skill no longer shown names only what decides when a table shows a bot no truth
-- that fits (a truth dropped from a full queue) — the strongest.
--
-- Money never moves here: the round dealt holds and settles as any round does. Live-safe (LiveMigration): three columns with
-- constant defaults and a CHECK on a table of one row a game; the journal's CHECKs replaced, each validated at once over its
-- rows — a small table, written behind the deals by the game host alone, which writes a line that gave way again.

ALTER TABLE game.card_bot_settings
    ADD COLUMN give_percent smallint NOT NULL DEFAULT 25,
    ADD COLUMN give_auto    boolean  NOT NULL DEFAULT true,
    ADD COLUMN win_deals    boolean  NOT NULL DEFAULT true,
    ADD CONSTRAINT ck_card_bot_settings_give CHECK (give_percent BETWEEN 0 AND 100);

GRANT UPDATE (give_percent, give_auto, win_deals) ON game.card_bot_settings TO backoffice_app;

UPDATE game.card_bot_settings SET skill = 3 WHERE skill <> 3;

ALTER TABLE game.card_deal_rigging
    DROP CONSTRAINT ck_cdr_lever,
    DROP CONSTRAINT ck_cdr_goal,
    ADD CONSTRAINT ck_cdr_lever CHECK (lever IN (1, 2, 3, 4, 5) AND (lever = 2) = (set_hand_id IS NOT NULL)),
    ADD CONSTRAINT ck_cdr_goal  CHECK (goal ~ '^(bias|strongest|weakest|named:[a-z_]{2,32}|recover:(light|strong)|give|win)$'),
    -- Each of the two has its goal, and only it has.
    ADD CONSTRAINT ck_cdr_give  CHECK ((lever = 4) = (goal = 'give')),
    ADD CONSTRAINT ck_cdr_win   CHECK ((lever = 5) = (goal = 'win'));
