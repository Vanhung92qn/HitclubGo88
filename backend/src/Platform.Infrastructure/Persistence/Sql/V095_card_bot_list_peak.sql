-- Card-game bots (docs/THIET-KE-BOT-GAME-BAI.md §4.6, the owner 2026-10-28: "không có người thì bot không chơi nhưng chọn bàn
-- phải thấy bot"): how many players a game's table list (cmd 300) shows besides those seated — at the evening peak, at its
-- busiest stake; fewer at the other stakes and hours. A number in the lobby's answer and nothing else: no table opens, no
-- bot sits, nothing is written. 0 shows none; shown only for a game whose bots are on and play.
--
-- Live-safe (LiveMigration): one column with a constant default and its CHECK (no rewrite; a table of a row per card game),
-- and a grant. Numbered V095 (after V094).

ALTER TABLE game.card_bot_settings
    ADD COLUMN list_peak smallint NOT NULL DEFAULT 40 CONSTRAINT ck_cbs_list_peak CHECK (list_peak BETWEEN 0 AND 500);

GRANT UPDATE (list_peak) ON game.card_bot_settings TO backoffice_app;
